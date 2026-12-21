using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Api.Services;

// ---- 10.8 Bank account verification ----

public record BankVerificationRequest(
    string BankName, string BranchCode, string AccountNumber, BankAccountType AccountType, string HolderName, string IdNumber);

public record BankVerificationResult(bool AccountOpen, string? ReportedHolderName, string Reference, string Notes);

// The check with the bank (or a licensed provider) that the account exists, is open and who holds it. A mock stands in
// until one is connected. The full account number is sent here and goes no further.
public interface IBankAccountVerifier
{
    bool IsMock { get; }
    string Name { get; }
    Task<BankVerificationResult> VerifyAsync(BankVerificationRequest request, CancellationToken ct);
}

// Simulated: an account number that ends in 0000 is closed, and one that ends in 9999 is held by someone else.
public class MockBankAccountVerifier : IBankAccountVerifier
{
    public bool IsMock => true;
    public string Name => "Simulated bank account check (mock, not a bank)";

    public Task<BankVerificationResult> VerifyAsync(BankVerificationRequest request, CancellationToken ct)
    {
        var digits = request.AccountNumber;
        var open = !digits.EndsWith("0000", StringComparison.Ordinal);
        var holder = digits.EndsWith("9999", StringComparison.Ordinal) ? "UNKNOWN ACCOUNT HOLDER" : request.HolderName;
        return Task.FromResult(new BankVerificationResult(open, open ? holder : null, $"MOCK-BANKCHECK-{Guid.NewGuid():N}"[..26], "Simulated check only."));
    }
}

public record BankDetailsInput(string? BankName, string? BranchCode, string? AccountNumber, BankAccountType AccountType, string? HolderName, string? StepUpToken);

public record BankAccountView(
    int Id, string BankName, string BranchCode, BankAccountType AccountType, string HolderName, string AccountMasked, BankVerificationStatus Status,
    DateTime? VerifiedAt, string? Message, bool VerifiedInTestMode, DateTime CreatedAt);

public record BankAccountScreen(BankAccountView? Current, bool ChangeNeedsStepUp, int EarlierAccounts, string Notice);

public class BankAccountService(
    AppDbContext db, IBankAccountVerifier verifier, ILendingGate gate, OtpService otp, PayoutService payouts, ICurrentUser user, FraudService? fraud = null)
{
    public const string Notice =
        "Your loan is paid only into a bank account in your own name. We check the account with your bank. We will never ask for your PIN, your online banking password or your card.";

    internal static BankAccountView ToView(BankAccount a) =>
        new(a.Id, a.BankName, a.BranchCode, a.AccountType, a.HolderName, a.AccountMasked, a.Status, a.VerifiedAt, Message(a), a.VerifiedInTestMode, a.CreatedAt);

    private static string? Message(BankAccount a) => a.Status switch
    {
        BankVerificationStatus.Verified => a.VerifiedInTestMode ? "Verified (test mode: this was a simulated check)." : "Verified.",
        BankVerificationStatus.Failed => a.FailureReason ?? "We could not verify this account.",
        _ => a.FailureReason ?? "We are checking this account."
    };

    public async Task<ServiceResult<BankAccountScreen>> ScreenAsync(int customerId, CancellationToken ct)
    {
        var all = await db.BankAccounts.AsNoTracking().Where(a => a.CustomerId == customerId).OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).ToListAsync(ct);
        var current = all.FirstOrDefault(a => a.IsCurrent);
        return ServiceResult<BankAccountScreen>.Success(new BankAccountScreen(
            current is null ? null : ToView(current), current is not null, all.Count(a => !a.IsCurrent), Notice));
    }

    // Adds the account and checks it. Changing existing details needs a fresh security code, and the new account must
    // pass the check again before anything is paid into it.
    public async Task<ServiceResult<BankAccountView>> SubmitAsync(int customerId, int? userId, BankDetailsInput input, CancellationToken ct)
    {
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null) return ServiceResult<BankAccountView>.Fail("Customer not found.", 404);

        var check = BankDetailRules.Validate(input.BankName, input.BranchCode, input.AccountNumber, input.HolderName);
        if (check.Errors.Count > 0) return ServiceResult<BankAccountView>.Fail(string.Join(" ", check.Errors), 422);
        if (!Enum.IsDefined(input.AccountType)) return ServiceResult<BankAccountView>.Fail("Choose the type of account.", 422);

        var existing = await db.BankAccounts.Where(a => a.CustomerId == customerId && a.IsCurrent).ToListAsync(ct);
        if (existing.Count > 0 && (userId is null || !await otp.ConsumeStepUpAsync(userId.Value, input.StepUpToken, ct)))
            return ServiceResult<BankAccountView>.Fail("Confirm it is you with a security code before you change your bank details.", 403);

        var bank = input.BankName!.Trim();
        var account = new BankAccount
        {
            CustomerId = customerId, BankName = bank, BranchCode = check.BranchDigits, AccountType = input.AccountType, HolderName = input.HolderName!.Trim(),
            AccountMasked = BankDetailRules.Mask(check.Digits), AccountToken = BankDetailRules.Token(bank, check.Digits), SubmittedBy = user.Username
        };
        foreach (var old in existing)
        {
            old.IsCurrent = false;
            old.SupersededAt = DateTime.UtcNow;
            db.Audit("BankAccount.Replaced", old, $"{old.AccountMasked} replaced by {account.AccountMasked}");
        }
        db.BankAccounts.Add(account);
        db.Audit("BankAccount.Submitted", account, $"{account.BankName} {account.AccountMasked} for customer {customerId}");
        await db.SaveChangesAsync(ct);

        await FlagDuplicatesAsync(account, ct);
        await VerifyAsync(account, customer, check.Digits, ct);
        await db.SaveChangesAsync(ct);

        // A new account on an approved application, or one used by someone else, goes to a credit officer.
        if (fraud is not null) await fraud.CheckDetailsChangeAsync(customerId, FraudRules.BankChange, ct);
        if (account.Status == BankVerificationStatus.Verified) await payouts.TryReleaseForCustomerAsync(customerId, ct);
        return ServiceResult<BankAccountView>.Success(ToView(account));
    }

    // Never accepts a mock result as a real check: in production a mock leaves the account unverified.
    private async Task VerifyAsync(BankAccount account, Customer customer, string digits, CancellationToken ct)
    {
        var identityChecked = await db.IdentityVerifications.AsNoTracking().AnyAsync(v => v.CustomerId == customer.Id && v.Result == VerificationResult.Passed, ct);
        var typed = AccountHolderName.Matches(account.HolderName, customer.FirstName, customer.LastName);
        var isTest = (await gate.EvaluateAsync(ct)).IsTest;

        if (!identityChecked)
        {
            account.Status = BankVerificationStatus.Pending;
            account.FailureReason = "Your identity has not been verified yet, so we cannot check the account holder.";
        }
        else if (!typed.Matches)
        {
            account.Status = BankVerificationStatus.Failed;
            account.FailureReason = typed.Reason;
        }
        else if (verifier.IsMock && !isTest)
        {
            account.Status = BankVerificationStatus.Pending;
            account.AdapterName = verifier.Name;
            account.FailureReason = "The bank account check is not connected yet, so we cannot confirm this account. A staff member will contact you.";
        }
        else
        {
            var result = await verifier.VerifyAsync(new BankVerificationRequest(
                account.BankName, account.BranchCode, digits, account.AccountType, account.HolderName, customer.NationalIdNumber), ct);
            account.AdapterName = verifier.Name;
            account.AdapterReference = result.Reference;
            var reported = AccountHolderName.Matches(result.ReportedHolderName, customer.FirstName, customer.LastName);
            if (!result.AccountOpen)
            {
                account.Status = BankVerificationStatus.Failed;
                account.FailureReason = "The bank says this account is not open or cannot be found. Check the details and try again.";
            }
            else if (!reported.Matches)
            {
                account.Status = BankVerificationStatus.Failed;
                account.FailureReason = "The name the bank holds for this account does not match your name. The account must be in your own name.";
            }
            else
            {
                account.Status = BankVerificationStatus.Verified;
                account.VerifiedAt = DateTime.UtcNow;
                account.VerifiedInTestMode = verifier.IsMock;
                account.FailureReason = null;
            }
        }
        db.Audit($"BankAccount.{account.Status}", account, $"{account.AccountMasked}: {account.FailureReason ?? "verified"}");
    }

    // The same account given by another customer, or already named in another customer's debit order, is looked at by a person.
    private async Task FlagDuplicatesAsync(BankAccount account, CancellationToken ct)
    {
        var others = await db.BankAccounts.AsNoTracking().Where(a => a.AccountToken == account.AccountToken && a.CustomerId != account.CustomerId)
            .Select(a => a.CustomerId).ToListAsync(ct);
        others.AddRange(await db.PaymentAuthorisations.AsNoTracking().Where(a => a.AccountToken == account.AccountToken && a.CustomerId != account.CustomerId)
            .Select(a => a.CustomerId).ToListAsync(ct));

        foreach (var other in others.Distinct())
        {
            if (await db.DuplicateCandidates.AnyAsync(d => d.Reason == DuplicateReason.BankAccount
                    && ((d.CustomerId == account.CustomerId && d.OtherCustomerId == other) || (d.CustomerId == other && d.OtherCustomerId == account.CustomerId)), ct)) continue;
            var candidate = new DuplicateCandidate
            {
                CustomerId = account.CustomerId, OtherCustomerId = other, Reason = DuplicateReason.BankAccount,
                Detail = $"Both customers gave bank account {account.AccountMasked} at {account.BankName}."
            };
            db.DuplicateCandidates.Add(candidate);
            db.Audit("Consumer.DuplicateFlagged", candidate, candidate.Detail);
        }
        await db.SaveChangesAsync(ct);
    }
}

// ---- 10.8 Debit order authority for the consumer ----

public record DebitOrderScreen(
    int LoanId, string LoanNumber, bool Mandatory, bool AccountReady, string? AccountProblem, string? BankName, string? AccountMasked, string? HolderName,
    string? AccountType, string Obligation, decimal MaxAmount, string AmountText, IReadOnlyList<DateOnly> Dates, string WordingVersion, string WordingText,
    int? AuthorityId, DateTime? ConsentedAt, bool Form27Sent, RepaymentMethodChoice? Choice, string AlternativeText);

public static class PayoutPolicy
{
    // When the value is not set, a debit order is required: the safer choice for the company, and the consumer can still pay online.
    public static async Task<bool> DebitOrderMandatoryAsync(IRegulatoryParameters parameters, CancellationToken ct)
    {
        var value = (await parameters.GetAsync(ParameterKeys.PayoutDebitOrderMandatory, DateOnly.FromDateTime(DateTime.UtcNow), ct))?.Value;
        return !bool.TryParse(value, out var mandatory) || mandatory;
    }
}

// The debit order screen, built on the existing debit order service. It adds only what is new for the website: the
// consumer's own verified account, plain wording shown and stored with its version, and a fresh security code.
public class DebitOrderAuthorityService(
    AppDbContext db, DebitOrderService debit, OtpService otp, IRegulatoryParameters parameters, PayoutService payouts, IOptions<CompanyOptions> company)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    public const string AlternativeText =
        "You can also pay each instalment yourself by instant EFT or card on the website, at no extra cost. A debit order is not the only way to repay.";

    private async Task<Loan?> LoadOwnAsync(int customerId, int loanId, CancellationToken ct) =>
        await db.Loans.Include(l => l.Schedule).Include(l => l.Customer).FirstOrDefaultAsync(l => l.Id == loanId && l.CustomerId == customerId, ct);

    // The most that may be debited is the largest instalment on the signed schedule. Only the amount due is ever taken.
    internal static decimal MaxAmount(Loan loan) =>
        loan.Schedule.Count == 0 ? loan.MonthlyInstallment : Math.Round(loan.Schedule.Max(r => r.TotalDue), 2, MidpointRounding.AwayFromZero);

    private async Task<(BankAccount? Account, string? Problem)> UsableAccountAsync(Customer customer, CancellationToken ct)
    {
        var account = await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.CustomerId == customer.Id && a.IsCurrent, ct);
        if (account is null) return (null, "Add and verify your bank account first.");
        if (account.Status != BankVerificationStatus.Verified) return (account, "Your bank account has not been verified yet.");
        if (!AccountHolderName.Matches(account.HolderName, customer.FirstName, customer.LastName).Matches)
            return (account, "The account is not in your name.");
        return (account, null);
    }

    private string Wording(Loan loan, BankAccount account) => DebitOrderWording.Build(new DebitOrderWordingInput(
        string.IsNullOrWhiteSpace(company.Value.Name) ? "the lender" : company.Value.Name, account.HolderName, account.BankName, account.AccountType.ToString().ToLowerInvariant(),
        account.AccountMasked, loan.LoanNumber, MaxAmount(loan), loan.Schedule.Where(r => r.Outstanding > 0m).OrderBy(r => r.DueDate).Select(r => r.DueDate).ToList()));

    public async Task<ServiceResult<DebitOrderScreen>> ScreenAsync(int customerId, int loanId, CancellationToken ct)
    {
        var loan = await LoadOwnAsync(customerId, loanId, ct);
        if (loan is null) return ServiceResult<DebitOrderScreen>.Fail("Loan not found.", 404);

        var (account, problem) = await UsableAccountAsync(loan.Customer, ct);
        var mandatory = await PayoutPolicy.DebitOrderMandatoryAsync(parameters, ct);
        var authority = await db.PaymentAuthorisations.AsNoTracking().Where(a => a.LoanId == loanId && a.Status == AuthorisationStatus.Active)
            .OrderByDescending(a => a.Id).FirstOrDefaultAsync(ct);
        var choice = await db.RepaymentChoices.AsNoTracking().Where(c => c.LoanId == loanId).OrderByDescending(c => c.RecordedAt).ThenByDescending(c => c.Id)
            .Select(c => (RepaymentMethodChoice?)c.Choice).FirstOrDefaultAsync(ct);
        var max = MaxAmount(loan);
        var dates = loan.Schedule.Where(r => r.Outstanding > 0m).OrderBy(r => r.DueDate).Select(r => r.DueDate).ToList();

        return ServiceResult<DebitOrderScreen>.Success(new DebitOrderScreen(
            loan.Id, loan.LoanNumber, mandatory, problem is null, problem, account?.BankName, account?.AccountMasked, account?.HolderName,
            account?.AccountType.ToString(),
            $"The monthly instalments of your loan {loan.LoanNumber}, and nothing else.",
            max, $"Only the amount due on the day, never more than R{Money.Rand(max)}.", dates, DebitOrderWording.Version,
            account is null ? "" : Wording(loan, account), authority?.Id, authority?.ConsentedAt, authority?.Form27SentAt is not null, choice, AlternativeText));
    }

    // The consumer's electronic consent. It needs a fresh security code, and the account named must be their own verified one.
    public async Task<ServiceResult<DebitOrderScreen>> AgreeAsync(
        int customerId, int? userId, int loanId, bool agreed, string? wordingVersion, string? stepUpToken, CancellationToken ct)
    {
        var loan = await LoadOwnAsync(customerId, loanId, ct);
        if (loan is null) return ServiceResult<DebitOrderScreen>.Fail("Loan not found.", 404);
        if (!LoanStates.AcceptsPayments(loan.Status)) return ServiceResult<DebitOrderScreen>.Fail("A debit order cannot be set up on this loan.", 409);
        if (!agreed) return ServiceResult<DebitOrderScreen>.Fail("Tick the box to show that you agree. We cannot do it for you.", 422);
        if (wordingVersion != DebitOrderWording.Version)
            return ServiceResult<DebitOrderScreen>.Fail("The wording has changed. Please read it again before you agree.", 409);

        var (account, problem) = await UsableAccountAsync(loan.Customer, ct);
        if (account is null || problem is not null) return ServiceResult<DebitOrderScreen>.Fail(problem!, 422);

        var text = Wording(loan, account);
        if (PaymentWordingRules.Scan(text).Count > 0) return ServiceResult<DebitOrderScreen>.Fail("This wording cannot be used.", 500);

        if (userId is null || !await otp.ConsumeStepUpAsync(userId.Value, stepUpToken, ct))
            return ServiceResult<DebitOrderScreen>.Fail("Confirm it is you with a security code before you agree.", 403);

        var now = DateTime.UtcNow;
        var evidence = $"Agreed on the website on {now:yyyy-MM-dd HH:mm} UTC after a security code check; wording {DebitOrderWording.Version}; fingerprint {Hashing.Sha(text)}.";
        var created = await debit.CreateForVerifiedAccountAsync(loan, await db.BankAccounts.FirstAsync(a => a.Id == account.Id, ct), MaxAmount(loan), "due", evidence,
            DebitOrderWording.Version, text, ct);
        if (!created.Ok) return ServiceResult<DebitOrderScreen>.Fail(created.Error!, created.Status);

        // The Form 27 notice goes out now, before the first collection. It carries the same terms in writing.
        var authority = created.Value!;
        var form27 = await debit.SendForm27Async(authority.Id, ct);
        if (form27.Ok) await debit.ReduceToWritingAsync(authority.Id, Today, ct);

        await RecordChoiceAsync(loan, RepaymentMethodChoice.DebitOrder, ct);
        await payouts.TryReleaseForCustomerAsync(customerId, ct);
        return await ScreenAsync(customerId, loanId, ct);
    }

    // When a debit order is optional the consumer can choose to pay by instant EFT or card instead.
    public async Task<ServiceResult<DebitOrderScreen>> ChooseOnlinePaymentAsync(int customerId, int loanId, CancellationToken ct)
    {
        var loan = await LoadOwnAsync(customerId, loanId, ct);
        if (loan is null) return ServiceResult<DebitOrderScreen>.Fail("Loan not found.", 404);
        if (await PayoutPolicy.DebitOrderMandatoryAsync(parameters, ct))
            return ServiceResult<DebitOrderScreen>.Fail("A debit order is needed for this loan.", 422);

        await RecordChoiceAsync(loan, RepaymentMethodChoice.OnlinePayment, ct);
        await payouts.TryReleaseForCustomerAsync(customerId, ct);
        return await ScreenAsync(customerId, loanId, ct);
    }

    private async Task RecordChoiceAsync(Loan loan, RepaymentMethodChoice choice, CancellationToken ct)
    {
        var text = choice == RepaymentMethodChoice.DebitOrder
            ? "I will repay my loan by debit order from my own bank account."
            : "I will repay my loan myself by instant EFT or card, with no debit order.";
        var record = new RepaymentChoiceRecord
        {
            LoanId = loan.Id, CustomerId = loan.CustomerId, Choice = choice, WordingVersion = DebitOrderWording.Version, WordingText = text,
            RecordedBy = loan.Customer.Email
        };
        db.RepaymentChoices.Add(record);
        db.Audit("Repayment.ChoiceRecorded", record, $"Loan {loan.LoanNumber}: {choice}");
        await db.SaveChangesAsync(ct);
    }
}
