using System.Globalization;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

// ---- 10.10 Online payments ----

public enum GatewayStatus
{
    Succeeded = 1,
    Pending = 2,
    Failed = 3
}

public record GatewayPaymentRequest(string ClientReference, decimal Amount, OnlinePaymentMethod Method, string LoanNumber, string? SimulatedOutcome);

public record GatewayPaymentResult(string GatewayReference, GatewayStatus Status, decimal AmountCharged, string? FailureReason);

// Takes an instant EFT or card payment and returns a reference. The amount charged is the amount the consumer chose and
// nothing more: any cost of the gateway is the company's. A mock stands in until a provider is connected.
public interface IPaymentGateway
{
    bool IsMock { get; }
    string Name { get; }
    Task<GatewayPaymentResult> InitiateAsync(GatewayPaymentRequest request, CancellationToken ct);
}

public class MockPaymentGateway : IPaymentGateway
{
    public bool IsMock => true;
    public string Name => "Simulated payment gateway (mock, no money moves)";

    // In test mode the screen can ask for a "Pending" or "Failed" result to try the other paths.
    public Task<GatewayPaymentResult> InitiateAsync(GatewayPaymentRequest request, CancellationToken ct)
    {
        var reference = $"MOCK-PAY-{Guid.NewGuid():N}"[..21];
        return Task.FromResult(request.SimulatedOutcome?.Trim().ToLowerInvariant() switch
        {
            "pending" => new GatewayPaymentResult(reference, GatewayStatus.Pending, request.Amount, null),
            "failed" => new GatewayPaymentResult(reference, GatewayStatus.Failed, 0m, "Simulated: the payment was declined."),
            _ => new GatewayPaymentResult(reference, GatewayStatus.Succeeded, request.Amount, null)
        });
    }
}

public class PaymentGatewayOptions
{
    public const string Section = "Payments";

    // The secret shared with the payment provider, used to check that a result message really came from it.
    // Set it with a user secret or an environment variable (Payments__GatewayCallbackSecret), never in a file that is committed.
    public string GatewayCallbackSecret { get; set; } = string.Empty;
}

public record GatewayCallback(string Reference, string Status, string? Reason, decimal? AmountCharged);

public record PayOptionsView(
    int LoanId, string LoanNumber, LoanStatus Status, bool CanPay, string? CannotPayReason, decimal Outstanding, decimal SettlementToday,
    decimal Arrears, decimal? NextInstalment, DateOnly? NextDueDate, string AllocationOrder, string NoFeeStatement, bool TestMode, IReadOnlyList<string> Methods);

public record BalanceSnapshot(decimal Interest, decimal Fees, decimal Principal, decimal Total);

public record AllocationLine(int Instalment, DateOnly DueDate, decimal Interest, decimal Fees, decimal Principal);

public record AllocationPreview(
    decimal Amount, DateOnly Date, decimal Interest, decimal Fees, decimal Principal, bool Settles, BalanceSnapshot Before, BalanceSnapshot After,
    IReadOnlyList<AllocationLine> Lines, string OrderText, string NoFeeStatement);

public record OnlinePaymentView(
    int Id, int LoanId, decimal Amount, OnlinePaymentMethod Method, OnlinePaymentStatus Status, string Reference, bool IsSettlement, string Message,
    decimal Interest, decimal Fees, decimal Principal, bool LoanSettled, bool IsTest, DateTime CreatedAt, DateTime? CompletedAt);

public record SettlementStatementView(int Id, string Number, DateOnly SettlementDate, decimal Total, DateOnly? ValidUntil, QuoteStatus Status, bool Payable, string Text);

public record SettlementPreview(
    DateOnly Date, decimal Principal, decimal Interest, decimal Fees, decimal Total, decimal UnearnedWaived, string Explanation, IReadOnlyList<SettlementStatementView> Statements);

public record PaymentHistoryRow(
    string Kind, DateOnly Date, decimal Amount, string Method, string Status, string? Reference, decimal? Interest, decimal? Fees, decimal? Principal, int? OnlinePaymentId);

// Closes a loan that has been paid in full (section 125): the paid-up confirmation goes to the consumer and into their
// documents, the bureau update is queued, the insurance is released and any debit order is ended.
public class LoanClosureService(AppDbContext db, StatementService statements, BureauService bureau, IDelivery delivery)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public async Task CompleteAsync(Loan loan, CancellationToken ct)
    {
        if (loan.Status != LoanStatus.Settled) return;
        var closedOn = loan.ClosedOn ?? Today;
        if (await db.BureauEvents.AnyAsync(e => e.LoanId == loan.Id && e.Type == BureauEventType.Settled && e.OccurredOn == closedOn, ct)) return;

        var customer = await db.Customers.FirstAsync(c => c.Id == loan.CustomerId, ct);
        var letter = await statements.PaidUpLetterAsync(loan.Id, ct);
        if (letter.Ok)
        {
            var text = letter.Value!;
            var record = await delivery.SendAsync(customer, loan.LoanApplicationId, "PaidUpLetter", loan.Id, Hashing.Sha(text), "Your loan is paid up", text, false, ct);
            await AddToLibraryAsync(loan, customer, text, ct);
            db.Audit("Loan.PaidUpLetterSent", loan, record.Proof);
        }

        await bureau.QueueAsync(loan, BureauEventType.Settled, closedOn, ct);

        if (loan.InsurancePremium > 0m && loan.InsuranceReleasedOn is null)
        {
            loan.InsuranceReleasedOn = closedOn;
            db.Audit("Loan.InsuranceReleased", loan, $"Credit life cover on {loan.LoanNumber} released on {closedOn:yyyy-MM-dd}");
        }

        foreach (var quote in await db.SettlementQuotes.Where(q => q.LoanId == loan.Id && q.Status == QuoteStatus.Open).ToListAsync(ct))
            quote.Status = QuoteStatus.Superseded;
        foreach (var authority in await db.PaymentAuthorisations.Where(a => a.LoanId == loan.Id && a.Status == AuthorisationStatus.Active).ToListAsync(ct))
        {
            authority.Status = AuthorisationStatus.StoppedByStaff;
            authority.EndedAt = DateTime.UtcNow;
            authority.EndedReason = "The loan was paid up";
            db.Audit("DebitOrder.Ended", authority, "The loan was paid up");
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task AddToLibraryAsync(Loan loan, Customer customer, string text, CancellationToken ct)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        var document = new CustomerDocument
        {
            CustomerId = customer.Id, Type = DocumentType.PaidUpLetter, FileName = $"paid-up-{loan.LoanNumber}.txt", ContentType = "text/plain",
            StorageReference = $"paid-up:{loan.Id}", Status = DocumentStatus.Verified, HasContent = true, SizeBytes = bytes.Length,
            ContentHash = Hashing.Sha(text), ReviewedBy = "system", ReviewedAt = DateTime.UtcNow, LoanApplicationId = loan.LoanApplicationId
        };
        db.CustomerDocuments.Add(document);
        await db.SaveChangesAsync(ct);
        db.CustomerDocumentContents.Add(new CustomerDocumentContent { CustomerDocumentId = document.Id, Content = bytes });
        db.Audit("CustomerDocument.PaidUpLetterFiled", document, $"{loan.LoanNumber} paid-up letter added to the document library");
        await db.SaveChangesAsync(ct);
    }
}

public class OnlinePaymentService(
    AppDbContext db, IPaymentGateway gateway, IPaymentService payments, StatementService statements, LoanClosureService closure, ILendingGate gate,
    IRegulatoryParameters parameters, IDelivery delivery, ICurrentUser user)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static string R(decimal value) => "R" + value.ToString("0.00", CultureInfo.InvariantCulture);

    private Task<Loan?> LoadOwnAsync(int customerId, int loanId, CancellationToken ct) =>
        db.Loans.Include(l => l.Schedule).Include(l => l.Customer).FirstOrDefaultAsync(l => l.Id == loanId && l.CustomerId == customerId, ct);

    private async Task<OverpaymentRule> RuleAsync(CancellationToken ct) =>
        Enum.TryParse<OverpaymentRule>((await parameters.GetAsync(ParameterKeys.OverpaymentRule, Today, ct))?.Value, true, out var rule) ? rule : OverpaymentRule.ReduceTerm;

    // ---- What the pay screen shows ----

    public async Task<ServiceResult<PayOptionsView>> OptionsAsync(int customerId, int loanId, CancellationToken ct)
    {
        var loan = await LoadOwnAsync(customerId, loanId, ct);
        if (loan is null) return ServiceResult<PayOptionsView>.Fail("Loan not found.", 404);

        var today = Today;
        var mode = (await gate.EvaluateAsync(ct)).Mode;
        var settlement = SettlementCalculator.Calculate(loan.Schedule, today, loan.DisbursementDate);
        var next = loan.Schedule.Where(r => r.Outstanding > 0m && r.DueDate >= today).OrderBy(r => r.DueDate).FirstOrDefault();
        var reason = !LoanStates.AcceptsPayments(loan.Status) ? $"Payments cannot be made on a {loan.Status} loan."
            : ConsumerPaymentRules.GatewayRefusal(mode, gateway.IsMock, loan.IsTest);
        return ServiceResult<PayOptionsView>.Success(new PayOptionsView(
            loan.Id, loan.LoanNumber, loan.Status, reason is null, reason, loan.TotalOutstanding, settlement.Value, StatementService.Arrears(loan, today),
            next is null ? null : next.Outstanding, next?.DueDate,
            "We apply what you pay to interest first, then fees, then the amount you borrowed. You can pay any amount, at any time, including before the due date.",
            ConsumerPaymentRules.NoChargeStatement, gateway.IsMock && mode == LendingMode.Sandbox, ["InstantEft", "Card"]));
    }

    // What a payment would do, worked out on a copy of the schedule. Nothing is saved.
    public async Task<ServiceResult<AllocationPreview>> PreviewAsync(int customerId, int loanId, decimal amount, CancellationToken ct)
    {
        var loan = await db.Loans.AsNoTracking().Include(l => l.Schedule).FirstOrDefaultAsync(l => l.Id == loanId && l.CustomerId == customerId, ct);
        if (loan is null) return ServiceResult<AllocationPreview>.Fail("Loan not found.", 404);
        if (!LoanStates.AcceptsPayments(loan.Status)) return ServiceResult<AllocationPreview>.Fail($"Payments cannot be made on a {loan.Status} loan.", 409);
        var invalid = ValidateAmount(amount);
        if (invalid is not null) return ServiceResult<AllocationPreview>.Fail(invalid, 422);

        var today = Today;
        var settlement = SettlementCalculator.Calculate(loan.Schedule, today, loan.DisbursementDate);
        if (amount > settlement.Value)
            return ServiceResult<AllocationPreview>.Fail($"That is more than you owe today. The most you can pay is {R(settlement.Value)}.", 422);

        var rows = loan.Schedule.Select(r => new RepaymentSchedule
        {
            Id = r.Id, InstallmentNumber = r.InstallmentNumber, DueDate = r.DueDate, PrincipalDue = r.PrincipalDue, InterestDue = r.InterestDue, FeesDue = r.FeesDue,
            InitiationFeeShare = r.InitiationFeeShare, PrincipalPaid = r.PrincipalPaid, InterestPaid = r.InterestPaid, FeesPaid = r.FeesPaid
        }).ToList();

        var settles = amount == settlement.Value;
        List<PaymentAllocation> allocations;
        if (settles)
        {
            SettlementCalculator.Prepare(rows, today, loan.DisbursementDate);
            allocations = AllocationEngine.Settle(rows, today);
        }
        else allocations = AllocationEngine.Allocate(rows, amount, today, loan.MonthlyInterestRatePercent, await RuleAsync(ct));

        var lines = allocations.OrderBy(a => a.RepaymentSchedule.InstallmentNumber)
            .Select(a => new AllocationLine(a.RepaymentSchedule.InstallmentNumber, a.RepaymentSchedule.DueDate, a.InterestAmount, a.FeesAmount, a.PrincipalAmount)).ToList();
        return ServiceResult<AllocationPreview>.Success(new AllocationPreview(
            amount, today, lines.Sum(l => l.Interest), lines.Sum(l => l.Fees), lines.Sum(l => l.Principal), settles, Snapshot(loan.Schedule), Snapshot(rows), lines,
            "Interest first, then fees, then the amount you borrowed.", ConsumerPaymentRules.NoChargeStatement));
    }

    private static BalanceSnapshot Snapshot(IEnumerable<RepaymentSchedule> rows)
    {
        var list = rows.ToList();
        var interest = list.Sum(r => r.InterestDue - r.InterestPaid);
        var fees = list.Sum(r => r.FeesDue - r.FeesPaid);
        var principal = list.Sum(r => r.PrincipalDue - r.PrincipalPaid);
        return new(interest, fees, principal, interest + fees + principal);
    }

    private static string? ValidateAmount(decimal amount) =>
        amount <= 0m || decimal.Round(amount, 2) != amount ? "Enter an amount above zero, with at most two decimal places." : null;

    // ---- Starting a payment ----

    // Any amount, at any time. The gateway result is posted through the same payment service staff use, on the date it was received.
    public async Task<ServiceResult<OnlinePaymentView>> StartAsync(
        int customerId, int loanId, decimal amount, OnlinePaymentMethod method, string? idempotencyKey, string? testOutcome, CancellationToken ct,
        IReadOnlyList<ChargeRequest>? extraCharges = null)
    {
        var loan = await LoadOwnAsync(customerId, loanId, ct);
        if (loan is null) return ServiceResult<OnlinePaymentView>.Fail("Loan not found.", 404);
        if (await FindByKeyAsync(customerId, loanId, idempotencyKey, ct) is { } repeat) return ServiceResult<OnlinePaymentView>.Success(await ViewAsync(repeat, ct));

        if (!Enum.IsDefined(method)) return ServiceResult<OnlinePaymentView>.Fail("Choose instant EFT or card.", 422);
        if (!LoanStates.AcceptsPayments(loan.Status)) return ServiceResult<OnlinePaymentView>.Fail($"Payments cannot be made on a {loan.Status} loan.", 409);
        var invalid = ValidateAmount(amount);
        if (invalid is not null) return ServiceResult<OnlinePaymentView>.Fail(invalid, 422);

        var guard = ConsumerPaymentRules.Check(amount, amount, extraCharges);
        if (!guard.Allowed) return ServiceResult<OnlinePaymentView>.Fail(guard.Message!, 422);

        var settlement = SettlementCalculator.Calculate(loan.Schedule, Today, loan.DisbursementDate);
        if (amount > settlement.Value)
            return ServiceResult<OnlinePaymentView>.Fail($"That is more than you owe today. The most you can pay is {R(settlement.Value)}.", 422);

        return await InitiateAsync(loan, amount, method, idempotencyKey, testOutcome, null, ct);
    }

    private Task<OnlinePayment?> FindByKeyAsync(int customerId, int loanId, string? key, CancellationToken ct) =>
        string.IsNullOrWhiteSpace(key)
            ? Task.FromResult<OnlinePayment?>(null)
            : db.OnlinePayments.FirstOrDefaultAsync(p => p.CustomerId == customerId && p.LoanId == loanId && p.IdempotencyKey == key, ct);

    private async Task<ServiceResult<OnlinePaymentView>> InitiateAsync(
        Loan loan, decimal amount, OnlinePaymentMethod method, string? idempotencyKey, string? testOutcome, SettlementQuote? quote, CancellationToken ct)
    {
        var mode = (await gate.EvaluateAsync(ct)).Mode;
        var refusal = ConsumerPaymentRules.GatewayRefusal(mode, gateway.IsMock, loan.IsTest);
        if (refusal is not null) return ServiceResult<OnlinePaymentView>.Fail(refusal, 409);

        GatewayPaymentResult result;
        try
        {
            result = await gateway.InitiateAsync(new GatewayPaymentRequest(
                $"{loan.LoanNumber}-{Guid.NewGuid():N}"[..24], amount, method, loan.LoanNumber, gateway.IsMock && mode == LendingMode.Sandbox ? testOutcome : null), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ServiceResult<OnlinePaymentView>.Fail($"The payment service could not be reached, and nothing was taken from you. Please try again. ({ex.Message})", 502);
        }

        // The same reference must never be recorded twice.
        var duplicate = await db.OnlinePayments.FirstOrDefaultAsync(p => p.GatewayReference == result.GatewayReference, ct);
        if (duplicate is not null)
            return duplicate.CustomerId == loan.CustomerId
                ? ServiceResult<OnlinePaymentView>.Success(await ViewAsync(duplicate, ct))
                : ServiceResult<OnlinePaymentView>.Fail("This payment reference is already in use.", 409);

        var payment = new OnlinePayment
        {
            LoanId = loan.Id, CustomerId = loan.CustomerId, Amount = amount, Method = method, GatewayReference = result.GatewayReference,
            IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim(), SettlementQuoteId = quote?.Id,
            IsSettlement = quote is not null, IsTest = gateway.IsMock || loan.IsTest, InitiatedBy = user.Username
        };
        db.OnlinePayments.Add(payment);
        db.Audit("OnlinePayment.Started", payment, $"Loan {loan.LoanNumber}: {R(amount)} by {method}, reference {payment.GatewayReference}{(payment.IsTest ? " (TEST)" : "")}");
        await db.SaveChangesAsync(ct);

        var outcome = result.Status switch { GatewayStatus.Succeeded => "Succeeded", GatewayStatus.Failed => "Failed", _ => "Pending" };
        var applied = await ApplyAsync(payment, outcome, result.FailureReason, result.AmountCharged, ct);
        return ServiceResult<OnlinePaymentView>.Success(await ViewAsync(applied, ct));
    }

    // ---- The result of a payment, from the gateway now or from its message later ----

    // The signature has been checked by the caller. A result for a payment that is already settled in that state changes nothing.
    public async Task<ServiceResult<OnlinePaymentView>> HandleCallbackAsync(GatewayCallback callback, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(callback.Reference)) return ServiceResult<OnlinePaymentView>.Fail("The message has no payment reference.", 422);
        var payment = await db.OnlinePayments.FirstOrDefaultAsync(p => p.GatewayReference == callback.Reference.Trim(), ct);
        if (payment is null) return ServiceResult<OnlinePaymentView>.Fail("Unknown payment reference.", 404);
        if (!Enum.TryParse<GatewayOutcome>(callback.Status, true, out var outcome) || !Enum.IsDefined(outcome))
            return ServiceResult<OnlinePaymentView>.Fail("The payment status is not recognised.", 422);

        var applied = await ApplyAsync(payment, outcome.ToString(), callback.Reason, callback.AmountCharged ?? payment.Amount, ct);
        return ServiceResult<OnlinePaymentView>.Success(await ViewAsync(applied, ct));
    }

    private enum GatewayOutcome
    {
        Succeeded = 1,
        Pending = 2,
        Failed = 3,
        Reversed = 4
    }

    private async Task<OnlinePayment> ApplyAsync(OnlinePayment payment, string outcomeName, string? reason, decimal? amountCharged, CancellationToken ct)
    {
        var outcome = Enum.Parse<GatewayOutcome>(outcomeName);
        switch (outcome)
        {
            case GatewayOutcome.Succeeded:
                if (payment.Status is OnlinePaymentStatus.Succeeded or OnlinePaymentStatus.Reversed or OnlinePaymentStatus.NeedsReview) return payment;
                return await PostAsync(payment, amountCharged ?? payment.Amount, ct);

            case GatewayOutcome.Failed:
                if (payment.Status == OnlinePaymentStatus.Pending)
                {
                    payment.Status = OnlinePaymentStatus.Failed;
                    payment.FailureReason = reason ?? "The payment did not go through.";
                    payment.CompletedAt = DateTime.UtcNow;
                    db.Audit("OnlinePayment.Failed", payment, $"{payment.GatewayReference}: {payment.FailureReason}");
                    await db.SaveChangesAsync(ct);
                    await NoticeAsync(payment, "Your payment did not go through",
                        $"Your payment of {R(payment.Amount)} did not go through. Nothing was taken from you and nothing was applied to your loan. You can try again at any time.", ct);
                    return payment;
                }
                // A failure that follows a success means the money came back: treat it like a reversal.
                return payment.Status == OnlinePaymentStatus.Succeeded ? await ReverseAsync(payment, reason ?? "The payment failed after it was accepted.", ct) : payment;

            case GatewayOutcome.Reversed:
                if (payment.Status == OnlinePaymentStatus.Succeeded) return await ReverseAsync(payment, reason ?? "The payment was returned by the bank.", ct);
                if (payment.Status == OnlinePaymentStatus.Pending)
                {
                    payment.Status = OnlinePaymentStatus.Failed;
                    payment.FailureReason = reason ?? "The payment was returned before it was applied.";
                    payment.CompletedAt = DateTime.UtcNow;
                    db.Audit("OnlinePayment.Failed", payment, $"{payment.GatewayReference}: {payment.FailureReason}");
                    await db.SaveChangesAsync(ct);
                }
                return payment;

            default:
                return payment;
        }
    }

    private async Task<OnlinePayment> PostAsync(OnlinePayment payment, decimal amountCharged, CancellationToken ct)
    {
        // If the gateway took more than the consumer chose, nothing is posted and a person looks at it.
        var guard = ConsumerPaymentRules.Check(payment.Amount, amountCharged);
        if (!guard.Allowed) return await ReviewAsync(payment, guard.Message!, amountCharged, ct);

        if (payment.PaymentId is not null) return payment;
        if (await db.Payments.AnyAsync(p => p.LoanId == payment.LoanId && p.Reference == payment.GatewayReference && p.ReversedAt == null, ct))
            return await ReviewAsync(payment, "A payment with this reference has already been posted to the loan.", null, ct);

        var loan = await db.Loans.Include(l => l.Customer).FirstAsync(l => l.Id == payment.LoanId, ct);
        var quote = payment.SettlementQuoteId is null ? null : await db.SettlementQuotes.FirstOrDefaultAsync(q => q.Id == payment.SettlementQuoteId, ct);
        var date = quote?.SettlementDate ?? Today;
        var method = payment.Method == OnlinePaymentMethod.Card ? PaymentMethod.Card : PaymentMethod.Eft;

        var posted = await payments.RecordAsync(payment.LoanId, payment.Amount, date, method, payment.GatewayReference, ct);
        if (!posted.Ok) return await ReviewAsync(payment, $"The money was received but could not be applied: {posted.Error}", null, ct);

        var p = posted.Value!;
        payment.Status = OnlinePaymentStatus.Succeeded;
        payment.PaymentId = p.Id;
        payment.IsSettlement = p.IsSettlement;
        payment.InterestAllocated = p.InterestAllocated;
        payment.FeesAllocated = p.FeesAllocated;
        payment.PrincipalAllocated = p.PrincipalAllocated;
        payment.CompletedAt = DateTime.UtcNow;
        payment.FailureReason = null;
        db.Audit("OnlinePayment.Posted", payment, $"{payment.GatewayReference}: {R(payment.Amount)} applied to {loan.LoanNumber} dated {date:yyyy-MM-dd}");
        if (quote is not null && quote.Status == QuoteStatus.Open)
        {
            quote.Status = QuoteStatus.Honoured;
            db.Audit("SettlementQuote.Honoured", quote, quote.QuoteNumber);
        }
        await db.SaveChangesAsync(ct);

        if (loan.Status == LoanStatus.Settled) await closure.CompleteAsync(loan, ct);
        return payment;
    }

    private async Task<OnlinePayment> ReverseAsync(OnlinePayment payment, string reason, CancellationToken ct)
    {
        if (payment.PaymentId is null) return await ReviewAsync(payment, "The payment was reversed but was never posted.", null, ct);

        var loan = await db.Loans.Include(l => l.Customer).FirstAsync(l => l.Id == payment.LoanId, ct);
        var wasSettled = loan.Status == LoanStatus.Settled;
        var reversed = await payments.ReverseAsync(payment.PaymentId.Value, reason, ct);
        if (!reversed.Ok) return await ReviewAsync(payment, $"The payment was reversed by the gateway but the loan could not be corrected: {reversed.Error}", null, ct);

        payment.Status = OnlinePaymentStatus.Reversed;
        payment.ReversedAt = DateTime.UtcNow;
        payment.FailureReason = reason;
        db.Audit("OnlinePayment.Reversed", payment, $"{payment.GatewayReference}: {reason}");
        if (wasSettled)
            db.StaffTasks.Add(new StaffTask
            {
                Kind = TaskKind.PaymentReview, LoanId = loan.Id, Amount = payment.Amount, DueOn = Today,
                Title = $"The payment that settled {loan.LoanNumber} was reversed",
                Details = "The loan is open again. Check the paid-up letter, the bureau update and the insurance release that were done when it was settled."
            });
        await db.SaveChangesAsync(ct);
        await NoticeAsync(payment, "Your payment was reversed",
            $"Your payment of {R(payment.Amount)} (reference {payment.GatewayReference}) was returned, so we have reversed it on your account and your balance is back to what it was. " +
            "You can pay again at any time. If you think this is wrong, contact us and we will look at it.", ct);
        return payment;
    }

    private async Task<OnlinePayment> ReviewAsync(OnlinePayment payment, string why, decimal? charged, CancellationToken ct)
    {
        payment.Status = OnlinePaymentStatus.NeedsReview;
        payment.FailureReason = why;
        payment.CompletedAt = DateTime.UtcNow;
        var loanNumber = await db.Loans.Where(l => l.Id == payment.LoanId).Select(l => l.LoanNumber).FirstAsync(ct);
        db.Audit("OnlinePayment.NeedsReview", payment, $"{payment.GatewayReference}: {why}");
        db.StaffTasks.Add(new StaffTask
        {
            Kind = TaskKind.PaymentReview, LoanId = payment.LoanId, Amount = charged ?? payment.Amount, DueOn = Today,
            Title = $"Check an online payment on {loanNumber}", Details = $"Reference {payment.GatewayReference}. {why} Nothing was applied to the loan by this step."
        });
        await db.SaveChangesAsync(ct);
        return payment;
    }

    private async Task NoticeAsync(OnlinePayment payment, string subject, string text, CancellationToken ct)
    {
        var customer = await db.Customers.FirstAsync(c => c.Id == payment.CustomerId, ct);
        var record = await delivery.SendAsync(customer, null, "PaymentNotice", payment.Id, Hashing.Sha(text), subject, text, false, ct);
        db.Audit("OnlinePayment.NoticeSent", payment, $"{subject}: {record.Proof}");
        await db.SaveChangesAsync(ct);
    }

    // ---- Showing payments ----

    private async Task<OnlinePaymentView> ViewAsync(OnlinePayment p, CancellationToken ct)
    {
        var settled = await db.Loans.AsNoTracking().Where(l => l.Id == p.LoanId).Select(l => l.Status == LoanStatus.Settled).FirstAsync(ct);
        var message = p.Status switch
        {
            OnlinePaymentStatus.Pending => "We are waiting for the payment service to confirm your payment. Nothing has been applied to your loan yet.",
            OnlinePaymentStatus.Succeeded => $"Your payment was received and applied: interest {R(p.InterestAllocated)}, fees {R(p.FeesAllocated)}, the amount you borrowed {R(p.PrincipalAllocated)}." +
                                             (settled ? " Your loan is now paid up." : ""),
            OnlinePaymentStatus.Failed => "The payment did not go through. Nothing was taken from you and nothing was applied to your loan.",
            OnlinePaymentStatus.Reversed => "This payment was returned and reversed. Your balance is back to what it was.",
            _ => "We have your payment but a staff member must check it before it is applied. You will not lose any money."
        };
        return new(p.Id, p.LoanId, p.Amount, p.Method, p.Status, p.GatewayReference, p.IsSettlement, message, p.InterestAllocated, p.FeesAllocated, p.PrincipalAllocated,
            settled && p.Status == OnlinePaymentStatus.Succeeded, p.IsTest, p.CreatedAt, p.CompletedAt);
    }

    public async Task<ServiceResult<OnlinePaymentView>> GetAsync(int customerId, int id, CancellationToken ct)
    {
        var payment = await db.OnlinePayments.FirstOrDefaultAsync(p => p.Id == id && p.CustomerId == customerId, ct);
        return payment is null ? ServiceResult<OnlinePaymentView>.Fail("Payment not found.", 404) : ServiceResult<OnlinePaymentView>.Success(await ViewAsync(payment, ct));
    }

    // Every payment on the loan with its status: those made online (including pending and failed ones) and those posted another way.
    public async Task<ServiceResult<List<PaymentHistoryRow>>> HistoryAsync(int customerId, int loanId, CancellationToken ct)
    {
        if (!await db.Loans.AnyAsync(l => l.Id == loanId && l.CustomerId == customerId, ct)) return ServiceResult<List<PaymentHistoryRow>>.Fail("Loan not found.", 404);

        var online = await db.OnlinePayments.AsNoTracking().Where(p => p.LoanId == loanId).ToListAsync(ct);
        var posted = await db.Payments.AsNoTracking().Where(p => p.LoanId == loanId).ToListAsync(ct);
        var linked = online.Where(o => o.PaymentId is not null).Select(o => o.PaymentId!.Value).ToHashSet();

        var rows = new List<(DateTime At, PaymentHistoryRow Row)>();
        foreach (var o in online)
        {
            var date = DateOnly.FromDateTime(o.CreatedAt);
            rows.Add((o.CreatedAt, new PaymentHistoryRow("Online", date, o.Amount, o.Method == OnlinePaymentMethod.Card ? "Card" : "Instant EFT",
                o.Status.ToString(), o.GatewayReference,
                o.Status is OnlinePaymentStatus.Succeeded or OnlinePaymentStatus.Reversed ? o.InterestAllocated : null,
                o.Status is OnlinePaymentStatus.Succeeded or OnlinePaymentStatus.Reversed ? o.FeesAllocated : null,
                o.Status is OnlinePaymentStatus.Succeeded or OnlinePaymentStatus.Reversed ? o.PrincipalAllocated : null, o.Id)));
        }
        foreach (var p in posted.Where(p => !linked.Contains(p.Id)))
            rows.Add((p.CreatedAt, new PaymentHistoryRow("Payment", p.PaymentDate, p.Amount, p.Method.ToString(), p.IsReversed ? "Reversed" : "Received",
                p.Reference, p.InterestAllocated, p.FeesAllocated, p.PrincipalAllocated, null)));
        return ServiceResult<List<PaymentHistoryRow>>.Success(rows.OrderByDescending(r => r.At).Select(r => r.Row).ToList());
    }

    // ---- Settle now ----

    // The itemised settlement amount for the chosen date. It is information only until the consumer asks for a statement.
    public async Task<ServiceResult<SettlementPreview>> SettlementAsync(int customerId, int loanId, DateOnly date, CancellationToken ct)
    {
        var loan = await LoadOwnAsync(customerId, loanId, ct);
        if (loan is null) return ServiceResult<SettlementPreview>.Fail("Loan not found.", 404);
        if (LoanStates.IsClosed(loan.Status)) return ServiceResult<SettlementPreview>.Fail("This loan is already paid up.", 409);
        var today = Today;
        if (SettlementDateRules.Validate(date, today) is { } bad) return ServiceResult<SettlementPreview>.Fail(bad, 422);

        var s = SettlementCalculator.Calculate(loan.Schedule, date, loan.DisbursementDate);
        var statements = await StatementsAsync(loanId, ct);
        var validity = await parameters.GetIntAsync(ParameterKeys.SettlementValidityBusinessDays, today, ct);
        return ServiceResult<SettlementPreview>.Success(new SettlementPreview(
            date, s.Principal, s.Interest, s.Fees, s.Value, s.UnearnedWaived,
            $"This is what you owe if you settle on {date:d MMMM yyyy}. Interest and fees that are not yet earned are left out. " +
            $"If you ask for a settlement statement, the amount is held for {(validity <= 0 ? 5 : validity)} business days.", statements));
    }

    private async Task<List<SettlementStatementView>> StatementsAsync(int loanId, CancellationToken ct)
    {
        var today = Today;
        var quotes = await db.SettlementQuotes.AsNoTracking().Where(q => q.LoanId == loanId && q.DeliveredAt != null && q.Status == QuoteStatus.Open)
            .OrderByDescending(q => q.RequestedAt).ToListAsync(ct);
        return quotes.Where(q => q.ValidUntil >= today).Select(q => ToView(q, today)).ToList();
    }

    private static SettlementStatementView ToView(SettlementQuote q, DateOnly today) =>
        new(q.Id, q.QuoteNumber, q.SettlementDate, q.TotalCents / 100m, q.ValidUntil, q.Status,
            q.Status == QuoteStatus.Open && q.DeliveredAt is not null && q.ValidUntil >= today && q.SettlementDate <= today, q.Text);

    // A binding settlement statement, delivered to the consumer. The amount is locked for the validity period.
    public async Task<ServiceResult<SettlementStatementView>> RequestStatementAsync(int customerId, int loanId, DateOnly date, CancellationToken ct)
    {
        var loan = await LoadOwnAsync(customerId, loanId, ct);
        if (loan is null) return ServiceResult<SettlementStatementView>.Fail("Loan not found.", 404);
        var today = Today;
        if (SettlementDateRules.Validate(date, today) is { } bad) return ServiceResult<SettlementStatementView>.Fail(bad, 422);

        var held = (await StatementsAsync(loanId, ct)).FirstOrDefault(q => q.SettlementDate == date);
        if (held is not null) return ServiceResult<SettlementStatementView>.Success(held);

        var quote = await statements.QuoteSettlementAsync(loanId, ct, date);
        if (!quote.Ok) return ServiceResult<SettlementStatementView>.Fail(quote.Error!, quote.Status);
        var delivered = await statements.DeliverQuoteAsync(quote.Value!.Id, ct);
        if (!delivered.Ok) return ServiceResult<SettlementStatementView>.Fail(delivered.Error!, delivered.Status);
        return ServiceResult<SettlementStatementView>.Success(ToView(delivered.Value!, today));
    }

    // Pays the whole settlement amount, as at today or as held in a settlement statement. Closing the loan follows the payment.
    public async Task<ServiceResult<OnlinePaymentView>> PaySettlementAsync(
        int customerId, int loanId, OnlinePaymentMethod method, int? statementId, string? idempotencyKey, string? testOutcome, CancellationToken ct)
    {
        var loan = await LoadOwnAsync(customerId, loanId, ct);
        if (loan is null) return ServiceResult<OnlinePaymentView>.Fail("Loan not found.", 404);
        if (await FindByKeyAsync(customerId, loanId, idempotencyKey, ct) is { } repeat) return ServiceResult<OnlinePaymentView>.Success(await ViewAsync(repeat, ct));
        if (!Enum.IsDefined(method)) return ServiceResult<OnlinePaymentView>.Fail("Choose instant EFT or card.", 422);
        if (!LoanStates.AcceptsPayments(loan.Status)) return ServiceResult<OnlinePaymentView>.Fail($"Payments cannot be made on a {loan.Status} loan.", 409);

        var today = Today;
        SettlementQuote? quote = null;
        decimal amount;
        if (statementId is null)
        {
            amount = SettlementCalculator.Calculate(loan.Schedule, today, loan.DisbursementDate).Value;
        }
        else
        {
            quote = await db.SettlementQuotes.FirstOrDefaultAsync(q => q.Id == statementId && q.LoanId == loanId, ct);
            if (quote is null) return ServiceResult<OnlinePaymentView>.Fail("Settlement statement not found.", 404);
            if (quote.Status != QuoteStatus.Open || quote.DeliveredAt is null) return ServiceResult<OnlinePaymentView>.Fail("Only a settlement statement that is still open can be paid.", 409);
            if (quote.ValidUntil is null || today > quote.ValidUntil) return ServiceResult<OnlinePaymentView>.Fail("This settlement statement has expired. Ask for a new one.", 409);
            if (quote.SettlementDate > today)
                return ServiceResult<OnlinePaymentView>.Fail($"This statement is for {quote.SettlementDate:d MMMM yyyy}. You can pay it from that day.", 409);
            amount = quote.TotalCents / 100m;
            if (SettlementCalculator.Calculate(loan.Schedule, quote.SettlementDate, loan.DisbursementDate).Value != amount)
                return ServiceResult<OnlinePaymentView>.Fail("Your account has changed since this statement was made. Ask for a new settlement statement.", 409);
        }
        if (amount <= 0m) return ServiceResult<OnlinePaymentView>.Fail("There is nothing left to settle.", 409);

        var guard = ConsumerPaymentRules.Check(amount, amount);
        if (!guard.Allowed) return ServiceResult<OnlinePaymentView>.Fail(guard.Message!, 422);
        return await InitiateAsync(loan, amount, method, idempotencyKey, testOutcome, quote, ct);
    }

    // ---- For staff ----

    public async Task<List<object>> ListForStaffAsync(OnlinePaymentStatus? status, CancellationToken ct)
    {
        var query = db.OnlinePayments.AsNoTracking().Include(p => p.Loan).AsQueryable();
        if (status is not null) query = query.Where(p => p.Status == status);
        var rows = await query.OrderByDescending(p => p.CreatedAt).Take(200).ToListAsync(ct);
        return rows.Select(p => (object)new
        {
            p.Id, p.LoanId, loanNumber = p.Loan.LoanNumber, p.Amount, p.Method, p.Status, reference = p.GatewayReference, p.FailureReason, p.IsTest, p.CreatedAt, p.CompletedAt
        }).ToList();
    }
}
