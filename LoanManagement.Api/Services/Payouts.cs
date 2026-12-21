using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

// ---- 10.8 Disbursement ----

public record PayoutGatewayRequest(string Reference, decimal Amount, string BankName, string BranchCode, string AccountToken, string AccountMasked, string HolderName, bool IsTest);

public record PayoutGatewayResult(bool Success, string Reference, string? FailureReason);

// Pays the loan to the consumer's bank account. The reference is the same for every attempt on a loan, so a provider
// can recognise a repeat and never pay twice. A mock only ever simulates, and only in test mode.
public interface IPayoutGateway
{
    bool IsMock { get; }
    string Name { get; }
    Task<PayoutGatewayResult> PayAsync(PayoutGatewayRequest request, CancellationToken ct);
}

public class MockPayoutGateway : IPayoutGateway
{
    public bool IsMock => true;
    public string Name => "Simulated payout (mock, no money moves)";

    public Task<PayoutGatewayResult> PayAsync(PayoutGatewayRequest request, CancellationToken ct) =>
        Task.FromResult(new PayoutGatewayResult(true, $"MOCK-PAYOUT-{request.Reference} (TEST: no money moved)", null));
}

public record PayoutView(
    int Id, int LoanId, string LoanNumber, string Customer, decimal Amount, PayoutStatus Status, int Attempts, int MaxAttempts, string Reference,
    string? GatewayReference, string? FailureReason, bool IsTest, string AccountMasked, DateTime CreatedAt, DateTime? LastAttemptAt, DateTime? NextAttemptAt, DateTime? PaidAt);

public record PayoutReadiness(IReadOnlyList<PayoutCondition> Conditions, BankAccount? Account, PayoutModeDecision Mode)
{
    public bool Ready => Conditions.All(c => c.Met);
}

// What the consumer sees: the steps still to do, and the payout when there is one. Internal reasons stay with staff.
public record ConsumerPayoutView(
    int LoanId, string LoanNumber, decimal Amount, bool IsTest, string Headline, IReadOnlyList<PayoutCondition> Steps, PayoutStatus? Status,
    string? AccountMasked, DateTime? PaidAt, DateTime? NextAttemptAt, string? Reference);

public class PayoutService(
    AppDbContext db, IPayoutGateway gateway, ILendingGate gate, IRegulatoryParameters parameters, IDelivery delivery, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<(int Max, int DelayMinutes)> PolicyAsync(CancellationToken ct)
    {
        var max = await ReadIntAsync(ParameterKeys.PayoutMaxAttempts, 3, ct);
        var delay = await ReadIntAsync(ParameterKeys.PayoutRetryDelayMinutes, 30, ct);
        return (max, delay);
    }

    // A payout policy that is not set must not stop a payout from being tried, so an unset value falls back to a default.
    private async Task<int> ReadIntAsync(string key, int fallback, CancellationToken ct) =>
        int.TryParse((await parameters.GetAsync(key, Today, ct))?.Value, out var v) && v > 0 ? v : fallback;

    // ---- The conditions that must all be true before any money is paid out ----

    public async Task<PayoutReadiness> EvaluateAsync(Loan loan, CancellationToken ct)
    {
        var conditions = new List<PayoutCondition>();

        var agreement = loan.AgreementId is null ? null : await db.CreditAgreements.AsNoTracking().FirstOrDefaultAsync(a => a.Id == loan.AgreementId, ct);
        if (agreement is null) conditions.Add(new("signed", false, "There is no signed agreement for this loan."));
        else
        {
            var delivered = await db.DeliveryRecords.AsNoTracking().AnyAsync(d => d.DocumentType == Delivery.AgreementCopy && d.DocumentId == agreement.Id, ct);
            var missing = PayoutRules.EvidencePackMissing(agreement, delivered);
            conditions.Add(new("signed", missing.Count == 0, missing.Count == 0 ? "Your agreement is signed and kept safely." : $"Signing is not complete: {string.Join(" ", missing)}"));
        }

        var identityChecked = await db.IdentityVerifications.AsNoTracking().AnyAsync(v => v.CustomerId == loan.CustomerId && v.Result == VerificationResult.Passed, ct);
        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == loan.CustomerId, ct);
        var account = await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.CustomerId == loan.CustomerId && a.IsCurrent, ct);
        var bankMessage = account is null ? "Add your bank account."
            : account.Status != BankVerificationStatus.Verified ? "Your bank account is waiting to be verified."
            : !identityChecked ? "Your identity has not been verified."
            : !AccountHolderName.Matches(account.HolderName, customer.FirstName, customer.LastName).Matches ? "The account is not in your name."
            : null;
        conditions.Add(new("bank", bankMessage is null, bankMessage ?? $"Your own bank account {account!.AccountMasked} is verified."));

        var duplicate = await db.DuplicateCandidates.AsNoTracking().AnyAsync(d => d.Reason == DuplicateReason.BankAccount && d.Status == DuplicateStatus.Open
            && (d.CustomerId == loan.CustomerId || d.OtherCustomerId == loan.CustomerId), ct);
        conditions.Add(new("review", !duplicate, duplicate ? "A staff member is checking your bank account details before we pay out." : "No check by staff is waiting."));

        var mandatory = await PayoutPolicy.DebitOrderMandatoryAsync(parameters, ct);
        if (mandatory)
        {
            var authority = await db.PaymentAuthorisations.AsNoTracking().Where(a => a.LoanId == loan.Id && a.Status == AuthorisationStatus.Active)
                .OrderByDescending(a => a.Id).FirstOrDefaultAsync(ct);
            var stored = authority is not null && authority.Form27SentAt is not null && authority.ReducedToWritingOn is not null
                && account is not null && authority.AccountToken == account.AccountToken;
            conditions.Add(new("authority", stored, stored ? "Your debit order is set up." : "Set up your debit order on your verified account."));
        }
        else conditions.Add(new("authority", true, "A debit order is optional. You can pay by instant EFT or card."));

        var result = await gate.EvaluateAsync(ct);
        var mode = PayoutRules.Decide(result.Mode, gateway.IsMock, loan.IsTest);
        conditions.Add(new("lending", mode.Mode != PayoutMode.Refuse, mode.Reason ?? (mode.Mode == PayoutMode.Simulate ? "Test mode: the payout is simulated and no money moves." : "Payouts are allowed.")));

        if (!LoanStates.AcceptsPayments(loan.Status)) conditions.Add(new("loan", false, $"The loan is {loan.Status}."));
        return new(conditions, account, mode);
    }

    // ---- Creating and trying a payout ----

    public async Task<ServiceResult<Payout>> CreateAsync(int loanId, CancellationToken ct)
    {
        var loan = await db.Loans.FirstOrDefaultAsync(l => l.Id == loanId, ct);
        if (loan is null) return ServiceResult<Payout>.Fail("Loan not found.", 404);

        // A loan has one payout. Asking again returns it and never pays a second time.
        var existing = await db.Payouts.FirstOrDefaultAsync(p => p.LoanId == loanId, ct);
        if (existing is not null)
        {
            if (existing.Status == PayoutStatus.Pending) await AttemptAsync(existing, loan, ct);
            return ServiceResult<Payout>.Success(existing);
        }

        var readiness = await EvaluateAsync(loan, ct);
        if (!readiness.Ready)
            return ServiceResult<Payout>.Fail($"The loan cannot be paid out yet. {string.Join(" ", readiness.Conditions.Where(c => !c.Met).Select(c => c.Message))}", 409);

        var payout = new Payout
        {
            LoanId = loan.Id, CustomerId = loan.CustomerId, BankAccountId = readiness.Account!.Id, AccountMasked = readiness.Account.AccountMasked,
            Amount = loan.PrincipalAmount, Reference = $"PAYOUT-{loan.LoanNumber}", IsTest = readiness.Mode.Mode == PayoutMode.Simulate || loan.IsTest, CreatedBy = user.Username
        };
        db.Payouts.Add(payout);
        db.Audit("Payout.Created", payout, $"Loan {loan.LoanNumber}: R{Money.Rand(payout.Amount)} to {payout.AccountMasked}{(payout.IsTest ? " (TEST)" : "")}");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // Another request created the payout at the same moment. The unique index on the loan let only one through.
            db.Entry(payout).State = EntityState.Detached;
            var winner = await db.Payouts.FirstOrDefaultAsync(p => p.LoanId == loanId, ct);
            if (winner is not null) return ServiceResult<Payout>.Success(winner);
            throw;
        }

        await AttemptAsync(payout, loan, ct);
        return ServiceResult<Payout>.Success(payout);
    }

    // One attempt. The attempt counter, the outcome, the retry time and any alert are all recorded.
    private async Task AttemptAsync(Payout payout, Loan loan, CancellationToken ct)
    {
        if (payout.Status == PayoutStatus.Paid) return;

        var (max, delay) = await PolicyAsync(ct);
        var readiness = await EvaluateAsync(loan, ct);
        payout.AttemptCount++;
        payout.LastAttemptAt = DateTime.UtcNow;

        PayoutGatewayResult outcome;
        if (!readiness.Ready)
        {
            outcome = new(false, payout.Reference, string.Join(" ", readiness.Conditions.Where(c => !c.Met).Select(c => c.Message)));
        }
        else
        {
            // The account may have been changed and verified again since the payout was created: the payout follows it.
            var account = readiness.Account!;
            payout.BankAccountId = account.Id;
            payout.AccountMasked = account.AccountMasked;
            payout.IsTest = readiness.Mode.Mode == PayoutMode.Simulate || loan.IsTest;
            try
            {
                outcome = await gateway.PayAsync(new PayoutGatewayRequest(
                    payout.Reference, payout.Amount, account.BankName, account.BranchCode, account.AccountToken, account.AccountMasked, account.HolderName, payout.IsTest), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                outcome = new(false, payout.Reference, $"The payout provider could not be reached: {ex.Message}");
            }
        }

        if (outcome.Success)
        {
            payout.Status = PayoutStatus.Paid;
            payout.PaidAt = DateTime.UtcNow;
            payout.GatewayReference = outcome.Reference;
            payout.FailureReason = null;
            payout.NextAttemptAt = null;
            db.Audit("Payout.Paid", payout, $"Loan {loan.LoanNumber}: R{Money.Rand(payout.Amount)} to {payout.AccountMasked}, reference {outcome.Reference}{(payout.IsTest ? " (TEST)" : "")}");
            await db.SaveChangesAsync(ct);
            await SendConfirmationAsync(payout, loan, ct);
            return;
        }

        payout.FailureReason = outcome.FailureReason ?? "The payout failed.";
        if (payout.AttemptCount >= max)
        {
            payout.Status = PayoutStatus.Failed;
            payout.NextAttemptAt = null;
            db.Audit("Payout.Failed", payout, $"Loan {loan.LoanNumber}, attempt {payout.AttemptCount}: {payout.FailureReason}");
            AddAlert(loan, $"Payout to the consumer failed after {payout.AttemptCount} attempts on {loan.LoanNumber}", payout.FailureReason);
        }
        else
        {
            payout.Status = PayoutStatus.Retrying;
            payout.NextAttemptAt = PayoutRules.NextAttempt(DateTime.UtcNow, payout.AttemptCount, delay);
            db.Audit("Payout.Retrying", payout, $"Loan {loan.LoanNumber}, attempt {payout.AttemptCount}: {payout.FailureReason}; next try {payout.NextAttemptAt:yyyy-MM-dd HH:mm} UTC");
            if (payout.AttemptCount == 1) AddAlert(loan, $"Payout to the consumer failed on {loan.LoanNumber}; it will be tried again", payout.FailureReason);
        }
        await db.SaveChangesAsync(ct);
    }

    private void AddAlert(Loan loan, string title, string details) =>
        db.StaffTasks.Add(new StaffTask { Kind = TaskKind.PayoutFailed, LoanId = loan.Id, Title = title, Details = details, Amount = loan.PrincipalAmount, DueOn = Today });

    private async Task SendConfirmationAsync(Payout payout, Loan loan, CancellationToken ct)
    {
        var customer = await db.Customers.FirstAsync(c => c.Id == loan.CustomerId, ct);
        var text = $"{(payout.IsTest ? "TEST: no money was really paid.\n" : "")}We have paid your loan {loan.LoanNumber}. R{Money.Rand(payout.Amount)} was sent to your bank account {payout.AccountMasked} on " +
                   $"{DateTime.UtcNow:d MMMM yyyy}. Reference: {payout.Reference}. Your first instalment is due on {loan.FirstDueDate:d MMMM yyyy}. " +
                   "You can pay any amount at any time, and settle early, at no extra cost.";
        var record = await delivery.SendAsync(customer, null, "PayoutConfirmation", payout.Id, Hashing.Sha(text), "Your loan has been paid out", text, false, ct);
        payout.ConfirmationSentAt = DateTime.UtcNow;
        db.Audit("Payout.ConfirmationSent", payout, record.Proof);
        await db.SaveChangesAsync(ct);
    }

    // Staff try again after a failure. Only a payout that has not been paid can be tried.
    public async Task<ServiceResult<Payout>> RetryAsync(int payoutId, CancellationToken ct)
    {
        var payout = await db.Payouts.FirstOrDefaultAsync(p => p.Id == payoutId, ct);
        if (payout is null) return ServiceResult<Payout>.Fail("Payout not found.", 404);
        if (payout.Status == PayoutStatus.Paid) return ServiceResult<Payout>.Fail("This payout has already been paid.", 409);

        var loan = await db.Loans.FirstAsync(l => l.Id == payout.LoanId, ct);
        db.Audit("Payout.RetryRequested", payout, $"Loan {loan.LoanNumber}", $"Staff retry by {user.Username}");
        await AttemptAsync(payout, loan, ct);
        return ServiceResult<Payout>.Success(payout);
    }

    // The retry sweep: every payout that is waiting and whose time has come.
    public async Task<int> RunDueAsync(DateTime now, CancellationToken ct)
    {
        var due = await db.Payouts.Where(p => p.Status == PayoutStatus.Retrying && p.NextAttemptAt != null && p.NextAttemptAt <= now).ToListAsync(ct);
        foreach (var payout in due) await AttemptAsync(payout, await db.Loans.FirstAsync(l => l.Id == payout.LoanId, ct), ct);
        return due.Count;
    }

    // Called when the consumer finishes a step (a verified account, a debit order). Pays out any website loan that is now
    // ready. A loan made another way is never paid out automatically. A loan that is not ready is left alone.
    public async Task<int> TryReleaseForCustomerAsync(int customerId, CancellationToken ct)
    {
        var released = 0;
        var loans = await db.Loans.Where(l => l.CustomerId == customerId && ChannelPolicy.SelfService.Contains(l.LoanApplication.Channel)
            && !db.Payouts.Any(p => p.LoanId == l.Id)).Select(l => l.Id).ToListAsync(ct);
        foreach (var id in loans)
        {
            var result = await CreateAsync(id, ct);
            if (result.Ok && result.Value!.Status == PayoutStatus.Paid) released++;
        }
        return released;
    }

    // ---- Views ----

    public async Task<List<PayoutView>> ListAsync(PayoutStatus? status, CancellationToken ct)
    {
        var (max, _) = await PolicyAsync(ct);
        var query = db.Payouts.AsNoTracking().Include(p => p.Loan).ThenInclude(l => l.Customer).AsQueryable();
        if (status is not null) query = query.Where(p => p.Status == status);
        var rows = await query.OrderByDescending(p => p.CreatedAt).Take(200).ToListAsync(ct);
        return rows.Select(p => ToView(p, max)).ToList();
    }

    public async Task<ServiceResult<PayoutView>> GetAsync(int id, CancellationToken ct)
    {
        var (max, _) = await PolicyAsync(ct);
        var payout = await db.Payouts.AsNoTracking().Include(p => p.Loan).ThenInclude(l => l.Customer).FirstOrDefaultAsync(p => p.Id == id, ct);
        return payout is null ? ServiceResult<PayoutView>.Fail("Payout not found.", 404) : ServiceResult<PayoutView>.Success(ToView(payout, max));
    }

    private static PayoutView ToView(Payout p, int max) => new(
        p.Id, p.LoanId, p.Loan.LoanNumber, $"{p.Loan.Customer.FirstName} {p.Loan.Customer.LastName}", p.Amount, p.Status, p.AttemptCount, max, p.Reference,
        p.GatewayReference, p.FailureReason, p.IsTest, p.AccountMasked, p.CreatedAt, p.LastAttemptAt, p.NextAttemptAt, p.PaidAt);

    public async Task<ServiceResult<ConsumerPayoutView>> ConsumerStatusAsync(int customerId, int loanId, CancellationToken ct)
    {
        var loan = await db.Loans.AsNoTracking().FirstOrDefaultAsync(l => l.Id == loanId && l.CustomerId == customerId, ct);
        if (loan is null) return ServiceResult<ConsumerPayoutView>.Fail("Loan not found.", 404);

        var payout = await db.Payouts.AsNoTracking().FirstOrDefaultAsync(p => p.LoanId == loanId, ct);
        var readiness = await EvaluateAsync(loan, ct);
        var headline = payout?.Status switch
        {
            PayoutStatus.Paid => $"Your loan was paid into your account {payout.AccountMasked}.",
            PayoutStatus.Retrying => "The payment to your account did not go through the first time. We will try again soon.",
            PayoutStatus.Failed => "We could not pay your loan into your account. Our staff have been told and will contact you.",
            PayoutStatus.Pending => "We are paying your loan into your account.",
            _ => readiness.Ready ? "Everything is ready. Your loan will be paid shortly." : "Your loan will be paid as soon as the steps below are done."
        };
        return ServiceResult<ConsumerPayoutView>.Success(new ConsumerPayoutView(
            loan.Id, loan.LoanNumber, loan.PrincipalAmount, payout?.IsTest ?? loan.IsTest, headline, readiness.Conditions, payout?.Status,
            payout?.AccountMasked ?? readiness.Account?.AccountMasked, payout?.PaidAt, payout?.NextAttemptAt, payout?.Reference));
    }
}

// Tries the payouts that are due for another attempt. Runs only when the background jobs are switched on.
public class PayoutRetryWorker(IServiceScopeFactory scopes, Microsoft.Extensions.Options.IOptions<JobOptions> options, ILogger<PayoutRetryWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken); }
            catch (OperationCanceledException) { return; }

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var tried = await scope.ServiceProvider.GetRequiredService<PayoutService>().RunDueAsync(DateTime.UtcNow, stoppingToken);
                if (tried > 0) log.LogInformation("Payout retries: {Count} tried.", tried);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogError(ex, "The payout retry sweep failed."); }
        }
    }
}
