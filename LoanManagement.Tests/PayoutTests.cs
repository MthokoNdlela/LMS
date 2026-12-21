using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Tests;

public class FixedGate(LendingMode mode) : ILendingGate
{
    public LendingMode Mode { get; set; } = mode;

    public Task<LendingGateResult> EvaluateAsync(CancellationToken ct) =>
        Task.FromResult(new LendingGateResult(Mode, [], RegistrationStatus.Registered, "NCRCP9999"));
}

public class FakePayoutGateway(bool mock = true) : IPayoutGateway
{
    public bool IsMock => mock;
    public string Name => "fake payout";
    public bool Fail { get; set; }
    public List<PayoutGatewayRequest> Requests { get; } = [];

    public Task<PayoutGatewayResult> PayAsync(PayoutGatewayRequest request, CancellationToken ct)
    {
        Requests.Add(request);
        return Task.FromResult(Fail ? new PayoutGatewayResult(false, request.Reference, "The bank declined the payment.") : new PayoutGatewayResult(true, "FAKE-" + request.Reference, null));
    }
}

public class FakeBankVerifier(bool mock = true) : IBankAccountVerifier
{
    public bool IsMock => mock;
    public string Name => "fake bank check";
    public int Calls { get; private set; }

    public Task<BankVerificationResult> VerifyAsync(BankVerificationRequest request, CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(new BankVerificationResult(true, request.HolderName, "FAKE-CHECK", "ok"));
    }
}

public class FakePaymentGateway(bool mock = true) : IPaymentGateway
{
    private int _n;
    public bool IsMock => mock;
    public string Name => "fake payments";
    public GatewayStatus Status { get; set; } = GatewayStatus.Succeeded;
    public decimal? Charge { get; set; }
    public string? FixedReference { get; set; }
    public bool Unreachable { get; set; }
    public List<GatewayPaymentRequest> Requests { get; } = [];

    public Task<GatewayPaymentResult> InitiateAsync(GatewayPaymentRequest request, CancellationToken ct)
    {
        Requests.Add(request);
        if (Unreachable) throw new HttpRequestException("timeout");
        return Task.FromResult(new GatewayPaymentResult(FixedReference ?? $"GW-{++_n:D5}", Status, Charge ?? request.Amount, Status == GatewayStatus.Failed ? "Declined" : null));
    }
}

// A signed loan for a customer who has a website account, with every payout and payment service wired to one database.
public class PayoutHarness
{
    public ServicingHarness S { get; private set; } = null!;
    public AppDbContext Db => S.Db;
    public Loan Loan => S.Loan;
    public Customer Customer => S.H.Customer;
    public AppUser User { get; private set; } = null!;
    public RecordingSender OtpSender { get; } = new();
    public RecordingSender Messages { get; } = new();
    public FixedGate Gate { get; private set; } = null!;
    public OtpService Otp { get; private set; } = null!;
    public FakeBankVerifier Verifier { get; private set; } = null!;
    public FakePayoutGateway PayoutGateway { get; private set; } = null!;
    public FakePaymentGateway PaymentGateway { get; private set; } = null!;
    public Delivery Delivery { get; private set; } = null!;
    public PayoutService Payouts { get; private set; } = null!;
    public BankAccountService Banking { get; private set; } = null!;
    public DebitOrderAuthorityService Authority { get; private set; } = null!;
    public LoanClosureService Closure { get; private set; } = null!;
    public OnlinePaymentService Online { get; private set; } = null!;

    public static async Task<PayoutHarness> CreateAsync(
        LendingMode mode = LendingMode.Sandbox, bool payoutMock = true, bool verifierMock = true, bool paymentMock = true, int monthsAgo = 0)
    {
        var h = new PayoutHarness { S = await ServicingHarness.CreateAsync(monthsAgo) };
        h.Gate = new FixedGate(mode);
        h.User = new AppUser
        {
            Username = "thandi@example.com", Email = "thandi@example.com", Phone = "0821234567", Role = UserRole.Applicant, CustomerId = h.Customer.Id,
            PhoneVerifiedAt = DateTime.UtcNow, EmailVerifiedAt = DateTime.UtcNow
        };
        h.Db.Users.Add(h.User);
        await h.Db.SaveChangesAsync();

        h.Otp = new OtpService(h.Db, h.OtpSender, h.Gate);
        h.Verifier = new FakeBankVerifier(verifierMock);
        h.PayoutGateway = new FakePayoutGateway(payoutMock);
        h.PaymentGateway = new FakePaymentGateway(paymentMock);
        h.Delivery = new Delivery(h.Db, h.Messages, h.S.User);
        h.Payouts = new PayoutService(h.Db, h.PayoutGateway, h.Gate, h.S.Parameters, h.Delivery, h.S.User);
        h.Banking = new BankAccountService(h.Db, h.Verifier, h.Gate, h.Otp, h.Payouts, h.S.User);
        h.Authority = new DebitOrderAuthorityService(
            h.Db, new DebitOrderService(h.Db, h.Delivery, h.S.User), h.Otp, h.S.Parameters, h.Payouts,
            Options.Create(new CompanyOptions { Name = "Test Lender (Pty) Ltd" }));
        var bureau = new BureauService(h.Db, new MockBureauAdapter(), h.S.Days, h.S.Parameters, h.S.User);
        h.Closure = new LoanClosureService(h.Db, h.S.Statements, bureau, h.Delivery);
        h.Online = new OnlinePaymentService(h.Db, h.PaymentGateway, h.S.Payments, h.S.Statements, h.Closure, h.Gate, h.S.Parameters, h.Delivery, h.S.User);
        return h;
    }

    public async Task<string> StepUpAsync()
    {
        foreach (var pin in await Db.OneTimePins.Where(o => o.UserId == User.Id).ToListAsync()) pin.CreatedAt = pin.CreatedAt.AddHours(-2);
        await Db.SaveChangesAsync();
        var issued = await Otp.IssueAsync(User, OtpPurpose.StepUp, DeliveryChannel.Sms, User.Phone!, Customer, default);
        Assert.True(issued.Ok, issued.Error);
        var verified = await Otp.VerifyStepUpAsync(User.Id, OtpSender.LastCode(), default);
        Assert.True(verified.Ok, verified.Error);
        return verified.Value.Token;
    }

    public Task<ServiceResult<BankAccountView>> SubmitBankAsync(
        string holder = "Thandi Nkosi", string account = "1234567890", string bank = "Test Bank", string? stepUp = null, int? customerId = null, int? userId = null) =>
        Banking.SubmitAsync(customerId ?? Customer.Id, userId ?? User.Id, new BankDetailsInput(bank, "250655", account, BankAccountType.Cheque, holder, stepUp), default);

    public async Task<DebitOrderScreen> AgreeToDebitOrderAsync()
    {
        var screen = await Authority.ScreenAsync(Customer.Id, Loan.Id, default);
        var agreed = await Authority.AgreeAsync(Customer.Id, User.Id, Loan.Id, true, screen.Value!.WordingVersion, await StepUpAsync(), default);
        Assert.True(agreed.Ok, agreed.Error);
        return agreed.Value!;
    }

    // Everything a payout needs: a verified account in the consumer's name and, when it is mandatory, the debit order.
    public async Task MakeReadyAsync()
    {
        var bank = await SubmitBankAsync();
        Assert.Equal(BankVerificationStatus.Verified, bank.Value!.Status);
        await AgreeToDebitOrderAsync();
    }

    public async Task SetParameterAsync(string key, string value)
    {
        var parameter = await Db.RegulatoryParameters.FirstAsync(p => p.Key == key);
        parameter.Value = value;
        await Db.SaveChangesAsync();
    }

    public async Task<Customer> AddOtherCustomerAsync(string first = "Sipho", string last = "Dlamini", string id = "9202025000081")
    {
        var other = new Customer { FirstName = first, LastName = last, Email = $"{first.ToLower()}@example.com", NationalIdNumber = id, DateOfBirth = new DateOnly(1992, 2, 2), Phone = "0831112222" };
        Db.Customers.Add(other);
        Db.IdentityVerifications.Add(new IdentityVerification { Customer = other, Method = "Test", Result = VerificationResult.Passed, VerifiedBy = "t" });
        Db.Users.Add(new AppUser { Username = other.Email, Email = other.Email, Role = UserRole.Applicant, Customer = other });
        await Db.SaveChangesAsync();
        return other;
    }
}

public class AccountHolderNameTests
{
    [Theory]
    [InlineData("Thandi Nkosi", "Thandi", "Nkosi")]
    [InlineData("THANDI NKOSI", "Thandi", "Nkosi")]
    [InlineData("thandi   nkosi", "Thandi", "Nkosi")]
    [InlineData("T Nkosi", "Thandi", "Nkosi")]
    [InlineData("T. Nkosi", "Thandi", "Nkosi")]
    [InlineData("Nkosi T", "Thandi", "Nkosi")]
    [InlineData("NKOSI THANDI", "Thandi", "Nkosi")]
    [InlineData("Mrs Thandi Nkosi", "Thandi", "Nkosi")]
    [InlineData("Ms T Nkosi", "Thandi", "Nkosi")]
    [InlineData("Thandi Zodwa Nkosi", "Thandi", "Nkosi")]
    [InlineData("Thándi Nkosi", "Thandi", "Nkosi")]
    [InlineData("TZ Nkosi", "Thandi Zodwa", "Nkosi")]
    [InlineData("Z Nkosi", "Thandi Zodwa", "Nkosi")]
    [InlineData("Anna Smith Jones", "Anna", "Smith-Jones")]
    [InlineData("A Smith-Jones", "Anna", "Smith Jones")]
    [InlineData("Anna SmithJones", "Anna", "Smith-Jones")]
    [InlineData("Anna Smith", "Anna", "Smith-Jones")]
    [InlineData("Piet Merwe", "Piet", "Van der Merwe")]
    [InlineData("P van der Merwe", "Piet", "Van der Merwe")]
    public void A_name_that_differs_only_in_case_spacing_hyphens_accents_titles_or_initials_matches(string holder, string first, string last)
    {
        var result = AccountHolderName.Matches(holder, first, last);

        Assert.True(result.Matches, result.Reason);
    }

    [Theory]
    [InlineData("Sipho Nkosi", "Thandi", "Nkosi")]
    [InlineData("Thandi Dlamini", "Thandi", "Nkosi")]
    [InlineData("Nkosi", "Thandi", "Nkosi")]
    [InlineData("Mr Nkosi", "Thandi", "Nkosi")]
    [InlineData("A Nkosi", "Thandi", "Nkosi")]
    [InlineData("Thandi & Sipho Nkosi", "Thandi", "Nkosi")]
    [InlineData("Thandi Nkosi and Sipho Nkosi", "Thandi", "Nkosi")]
    [InlineData("Thandi Nkosi/Sipho Nkosi", "Thandi", "Nkosi")]
    [InlineData("Nkosi Family Trust", "Thandi", "Nkosi")]
    [InlineData("Anna Brown", "Anna", "Smith-Jones")]
    [InlineData("Piet Van Der", "Piet", "Van der Merwe")]
    [InlineData("", "Thandi", "Nkosi")]
    [InlineData("   ", "Thandi", "Nkosi")]
    public void A_different_person_a_missing_first_name_or_a_joint_account_does_not_match(string holder, string first, string last)
    {
        var result = AccountHolderName.Matches(holder, first, last);

        Assert.False(result.Matches);
        Assert.False(string.IsNullOrWhiteSpace(result.Reason));
    }

    [Fact]
    public void Missing_names_on_record_do_not_match_anything()
    {
        Assert.False(AccountHolderName.Matches("Thandi Nkosi", "", "Nkosi").Matches);
        Assert.False(AccountHolderName.Matches("Thandi Nkosi", "Thandi", "").Matches);
    }

    [Theory]
    [InlineData("250655", "1234567890", 0)]
    [InlineData("25065", "1234567890", 1)]
    [InlineData("250655", "12345", 1)]
    [InlineData("250655", "12345678901234567", 1)]
    [InlineData("", "", 2)]
    public void Bank_details_are_checked_for_format(string branch, string account, int errors)
    {
        var check = BankDetailRules.Validate("Test Bank", branch, account, "Thandi Nkosi");

        Assert.Equal(errors, check.Errors.Count);
    }

    [Fact]
    public void The_account_number_is_masked_and_tokenised_the_same_way_as_a_debit_order_authority()
    {
        Assert.Equal("****7890", BankDetailRules.Mask("1234567890"));
        Assert.Equal(BankDetailRules.Token("Test Bank", "1234567890"), BankDetailRules.Token("  TEST BANK ", "1234567890"));
        Assert.NotEqual(BankDetailRules.Token("Test Bank", "1234567890"), BankDetailRules.Token("Test Bank", "1234567891"));
    }

    [Theory]
    [InlineData("We may set off any amount against your deposits", 1)]
    [InlineData("a right of set-off", 1)]
    [InlineData("This claim has priority over your other creditors", 1)]
    [InlineData("We rank ahead of other creditors", 1)]
    [InlineData("We take our money before your other creditors", 1)]
    [InlineData("You can cancel this at any time.", 0)]
    [InlineData("We cannot take money from any other account.", 0)]
    public void Set_off_and_priority_wording_is_found(string text, int hits)
    {
        Assert.Equal(hits, PaymentWordingRules.Scan(text).Count > 0 ? 1 : 0);
    }
}

public class BankAccountServiceTests
{
    [Fact]
    public async Task An_account_in_the_consumers_name_is_verified_and_the_full_number_is_never_stored()
    {
        var h = await PayoutHarness.CreateAsync();

        var result = await h.SubmitBankAsync();

        Assert.True(result.Ok, result.Error);
        Assert.Equal(BankVerificationStatus.Verified, result.Value!.Status);
        Assert.Equal("****7890", result.Value.AccountMasked);
        Assert.True(result.Value.VerifiedInTestMode);
        var stored = await h.Db.BankAccounts.SingleAsync();
        Assert.NotNull(stored.VerifiedAt);
        Assert.NotEmpty(stored.AdapterReference!);
        Assert.DoesNotContain("1234567890", string.Join("|", stored.BankName, stored.BranchCode, stored.HolderName, stored.AccountMasked, stored.AccountToken, stored.AdapterName, stored.AdapterReference, stored.FailureReason));
        Assert.DoesNotContain(await h.Db.AuditLogs.AsNoTracking().ToListAsync(), a => (a.Details ?? "").Contains("1234567890"));
    }

    [Fact]
    public async Task An_account_held_by_someone_else_fails_and_blocks_the_payout()
    {
        var h = await PayoutHarness.CreateAsync();

        var result = await h.SubmitBankAsync(holder: "Sipho Dlamini");

        Assert.Equal(BankVerificationStatus.Failed, result.Value!.Status);
        Assert.Contains("name", result.Value.Message);
        var payout = await h.Payouts.CreateAsync(h.Loan.Id, default);
        Assert.False(payout.Ok);
        Assert.Empty(h.Db.Payouts);
    }

    [Fact]
    public async Task A_joint_account_fails()
    {
        var h = await PayoutHarness.CreateAsync();

        var result = await h.SubmitBankAsync(holder: "Thandi Nkosi & Sipho Nkosi");

        Assert.Equal(BankVerificationStatus.Failed, result.Value!.Status);
    }

    [Fact]
    public async Task A_closed_account_fails_the_bank_check()
    {
        var h = await PayoutHarness.CreateAsync(verifierMock: false);
        var mock = new BankAccountService(h.Db, new MockBankAccountVerifier(), h.Gate, h.Otp, h.Payouts, h.S.User);

        var result = await mock.SubmitAsync(h.Customer.Id, h.User.Id, new BankDetailsInput("Test Bank", "250655", "1234560000", BankAccountType.Savings, "Thandi Nkosi", null), default);

        Assert.Equal(BankVerificationStatus.Failed, result.Value!.Status);
        Assert.Contains("not open", result.Value.Message);
    }

    [Fact]
    public async Task The_bank_holding_a_different_name_fails_the_check()
    {
        var h = await PayoutHarness.CreateAsync();
        var mock = new BankAccountService(h.Db, new MockBankAccountVerifier(), h.Gate, h.Otp, h.Payouts, h.S.User);

        var result = await mock.SubmitAsync(h.Customer.Id, h.User.Id, new BankDetailsInput("Test Bank", "250655", "1234569999", BankAccountType.Cheque, "Thandi Nkosi", null), default);

        Assert.Equal(BankVerificationStatus.Failed, result.Value!.Status);
        Assert.Contains("bank holds", result.Value.Message);
    }

    [Fact]
    public async Task A_mock_check_never_counts_as_verified_in_production()
    {
        var h = await PayoutHarness.CreateAsync(LendingMode.Production);

        var result = await h.SubmitBankAsync();

        Assert.Equal(BankVerificationStatus.Pending, result.Value!.Status);
        Assert.Equal(0, h.Verifier.Calls);
        Assert.Null((await h.Db.BankAccounts.SingleAsync()).VerifiedAt);
    }

    [Fact]
    public async Task A_real_check_in_production_verifies()
    {
        var h = await PayoutHarness.CreateAsync(LendingMode.Production, verifierMock: false);

        var result = await h.SubmitBankAsync();

        Assert.Equal(BankVerificationStatus.Verified, result.Value!.Status);
        Assert.False(result.Value.VerifiedInTestMode);
        Assert.Equal(1, h.Verifier.Calls);
    }

    [Fact]
    public async Task An_account_stays_pending_until_the_identity_has_been_verified()
    {
        var h = await PayoutHarness.CreateAsync();
        h.Db.IdentityVerifications.RemoveRange(h.Db.IdentityVerifications);
        await h.Db.SaveChangesAsync();

        var result = await h.SubmitBankAsync();

        Assert.Equal(BankVerificationStatus.Pending, result.Value!.Status);
        Assert.Contains("identity", result.Value.Message);
    }

    [Fact]
    public async Task Bad_details_are_refused_with_a_plain_message()
    {
        var h = await PayoutHarness.CreateAsync();

        var result = await h.Banking.SubmitAsync(h.Customer.Id, h.User.Id, new BankDetailsInput("", "12", "123", BankAccountType.Cheque, "", null), default);

        Assert.Equal(422, result.Status);
        Assert.Empty(h.Db.BankAccounts);
    }

    [Fact]
    public async Task Changing_the_bank_details_needs_a_step_up_token_that_works_once_and_is_checked_again()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.SubmitBankAsync();

        var refused = await h.SubmitBankAsync(account: "9876543210");
        Assert.Equal(403, refused.Status);
        Assert.Single(h.Db.BankAccounts);
        Assert.Equal("****7890", (await h.Db.BankAccounts.SingleAsync(a => a.IsCurrent)).AccountMasked);

        var token = await h.StepUpAsync();
        var changed = await h.SubmitBankAsync(account: "9876543210", stepUp: token);
        Assert.True(changed.Ok, changed.Error);
        Assert.Equal("****3210", (await h.Db.BankAccounts.SingleAsync(a => a.IsCurrent)).AccountMasked);
        var old = await h.Db.BankAccounts.SingleAsync(a => !a.IsCurrent);
        Assert.NotNull(old.SupersededAt);
        Assert.Equal(2, h.Verifier.Calls);

        var reused = await h.SubmitBankAsync(account: "1111222233", stepUp: token);
        Assert.Equal(403, reused.Status);
    }

    [Fact]
    public async Task A_wrong_or_missing_step_up_token_is_refused_for_a_change()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.SubmitBankAsync();

        Assert.Equal(403, (await h.SubmitBankAsync(account: "9876543210", stepUp: "not-a-token")).Status);
        Assert.Equal(403, (await h.Banking.SubmitAsync(h.Customer.Id, null, new BankDetailsInput("Test Bank", "250655", "9876543210", BankAccountType.Cheque, "Thandi Nkosi", null), default)).Status);
    }

    [Fact]
    public async Task The_same_account_on_another_customer_raises_a_duplicate_for_staff_review_only_once()
    {
        var h = await PayoutHarness.CreateAsync();
        var other = await h.AddOtherCustomerAsync();
        await h.Banking.SubmitAsync(other.Id, null, new BankDetailsInput("Test Bank", "250655", "1234567890", BankAccountType.Cheque, "Sipho Dlamini", null), default);

        await h.SubmitBankAsync();
        await h.SubmitBankAsync(stepUp: await h.StepUpAsync());

        var duplicate = await h.Db.DuplicateCandidates.SingleAsync();
        Assert.Equal(DuplicateReason.BankAccount, duplicate.Reason);
        Assert.Equal(DuplicateStatus.Open, duplicate.Status);
        Assert.Contains("****7890", duplicate.Detail);
        Assert.Equal(new[] { h.Customer.Id, other.Id }.Order(), new[] { duplicate.CustomerId, duplicate.OtherCustomerId }.Order());
    }

    [Fact]
    public async Task An_account_named_in_another_customers_debit_order_also_raises_a_duplicate()
    {
        var h = await PayoutHarness.CreateAsync();
        h.Db.PaymentAuthorisations.Add(new PaymentAuthorisation
        {
            CustomerId = (await h.AddOtherCustomerAsync()).Id, LoanId = h.Loan.Id, BankName = "Test Bank", AccountHolder = "x", AccountMasked = "****7890",
            AccountToken = BankDetailRules.Token("Test Bank", "1234567890"), MaxAmount = 100m, ConsentEvidence = "x"
        });
        await h.Db.SaveChangesAsync();

        await h.SubmitBankAsync();

        Assert.Single(h.Db.DuplicateCandidates);
    }

    [Fact]
    public async Task A_screen_shows_only_the_masked_account_and_whether_a_change_needs_a_code()
    {
        var h = await PayoutHarness.CreateAsync();
        Assert.False((await h.Banking.ScreenAsync(h.Customer.Id, default)).Value!.ChangeNeedsStepUp);
        await h.SubmitBankAsync();

        var screen = (await h.Banking.ScreenAsync(h.Customer.Id, default)).Value!;

        Assert.True(screen.ChangeNeedsStepUp);
        Assert.Equal("****7890", screen.Current!.AccountMasked);
        Assert.Contains("never ask", screen.Notice);
    }

    [Fact]
    public async Task One_customer_cannot_see_or_change_another_customers_account()
    {
        var h = await PayoutHarness.CreateAsync();
        var other = await h.AddOtherCustomerAsync();
        await h.SubmitBankAsync();

        var otherScreen = (await h.Banking.ScreenAsync(other.Id, default)).Value!;

        Assert.Null(otherScreen.Current);
        var controller = new BankingController(h.Banking, h.Authority, h.Payouts, new FakeAccess(false, other.Id)).WithContext();
        Assert.Equal(404, (await controller.DebitOrder(h.Loan.Id, default)).Status());
        Assert.Equal(404, (await controller.Payout(h.Loan.Id, default)).Status());
        Assert.Equal(404, (await controller.Agree(h.Loan.Id, new DebitOrderConsentRequest(true, DebitOrderWording.Version, "x"), default)).Status());
        Assert.Equal(404, (await controller.ChooseOnlinePayment(h.Loan.Id, default)).Status());
    }
}

public class DebitOrderAuthorityTests
{
    [Fact]
    public async Task The_screen_names_the_account_the_obligation_the_amount_and_the_dates_in_plain_words()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.SubmitBankAsync();

        var screen = (await h.Authority.ScreenAsync(h.Customer.Id, h.Loan.Id, default)).Value!;

        Assert.True(screen.AccountReady);
        Assert.Equal("****7890", screen.AccountMasked);
        Assert.Equal("Thandi Nkosi", screen.HolderName);
        Assert.Contains(h.Loan.LoanNumber, screen.Obligation);
        Assert.Equal(h.Loan.Schedule.Max(r => r.TotalDue), screen.MaxAmount);
        Assert.Equal(h.Loan.Schedule.Count, screen.Dates.Count);
        Assert.Contains("never more than R", screen.AmountText);
        Assert.Contains("****7890", screen.WordingText);
        Assert.Contains(h.Loan.LoanNumber, screen.WordingText);
        Assert.Contains($"R{Money.Rand(screen.MaxAmount)}", screen.WordingText);
        Assert.Contains(screen.Dates[0].Year.ToString(), screen.WordingText);
        Assert.Contains("Test Lender (Pty) Ltd", screen.WordingText);
        Assert.Contains("cancel", screen.WordingText);
        Assert.Equal(DebitOrderWording.Version, screen.WordingVersion);
        Assert.True(screen.Mandatory);
        Assert.Contains("instant EFT or card", screen.AlternativeText);
    }

    [Fact]
    public async Task The_screen_is_not_ready_until_a_verified_account_in_the_consumers_name_exists()
    {
        var h = await PayoutHarness.CreateAsync();

        var none = (await h.Authority.ScreenAsync(h.Customer.Id, h.Loan.Id, default)).Value!;
        Assert.False(none.AccountReady);
        Assert.Equal("", none.WordingText);

        await h.SubmitBankAsync(holder: "Sipho Dlamini");
        var failed = (await h.Authority.ScreenAsync(h.Customer.Id, h.Loan.Id, default)).Value!;
        Assert.False(failed.AccountReady);
        Assert.Contains("not been verified", failed.AccountProblem);
    }

    [Fact]
    public async Task Consent_needs_a_step_up_token_an_explicit_tick_and_the_current_wording()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.SubmitBankAsync();

        Assert.Equal(403, (await h.Authority.AgreeAsync(h.Customer.Id, h.User.Id, h.Loan.Id, true, DebitOrderWording.Version, null, default)).Status);
        Assert.Equal(403, (await h.Authority.AgreeAsync(h.Customer.Id, h.User.Id, h.Loan.Id, true, DebitOrderWording.Version, "wrong", default)).Status);
        Assert.Equal(422, (await h.Authority.AgreeAsync(h.Customer.Id, h.User.Id, h.Loan.Id, false, DebitOrderWording.Version, await h.StepUpAsync(), default)).Status);
        Assert.Equal(409, (await h.Authority.AgreeAsync(h.Customer.Id, h.User.Id, h.Loan.Id, true, "old-version", await h.StepUpAsync(), default)).Status);
        Assert.Empty(h.Db.PaymentAuthorisations);
        Assert.Empty(h.Db.RepaymentChoices);
    }

    [Fact]
    public async Task A_step_up_token_is_used_up_by_the_consent()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.SubmitBankAsync();
        var token = await h.StepUpAsync();

        Assert.True((await h.Authority.AgreeAsync(h.Customer.Id, h.User.Id, h.Loan.Id, true, DebitOrderWording.Version, token, default)).Ok);
        Assert.Equal(403, (await h.Authority.AgreeAsync(h.Customer.Id, h.User.Id, h.Loan.Id, true, DebitOrderWording.Version, token, default)).Status);
    }

    [Fact]
    public async Task Consent_cannot_be_given_for_an_account_that_is_not_verified_or_not_the_consumers_own()
    {
        var h = await PayoutHarness.CreateAsync();
        Assert.Equal(422, (await h.Authority.AgreeAsync(h.Customer.Id, h.User.Id, h.Loan.Id, true, DebitOrderWording.Version, await h.StepUpAsync(), default)).Status);

        await h.SubmitBankAsync(holder: "Sipho Dlamini");
        Assert.Equal(422, (await h.Authority.AgreeAsync(h.Customer.Id, h.User.Id, h.Loan.Id, true, DebitOrderWording.Version, await h.StepUpAsync(), default)).Status);
        Assert.Empty(h.Db.PaymentAuthorisations);
    }

    [Fact]
    public async Task Another_customer_cannot_agree_to_a_debit_order_on_this_loan()
    {
        var h = await PayoutHarness.CreateAsync();
        var other = await h.AddOtherCustomerAsync();

        Assert.Equal(404, (await h.Authority.ScreenAsync(other.Id, h.Loan.Id, default)).Status);
        Assert.Equal(404, (await h.Authority.AgreeAsync(other.Id, 99, h.Loan.Id, true, DebitOrderWording.Version, "x", default)).Status);
        Assert.Equal(404, (await h.Authority.ChooseOnlinePaymentAsync(other.Id, h.Loan.Id, default)).Status);
    }

    [Fact]
    public async Task Consent_is_stored_with_the_time_the_wording_and_the_verified_account_and_the_form_27_goes_out_first()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.SubmitBankAsync();
        var before = DateTime.UtcNow.AddSeconds(-1);

        var screen = await h.AgreeToDebitOrderAsync();

        var auth = await h.Db.PaymentAuthorisations.SingleAsync();
        Assert.Equal(AuthorisationStatus.Active, auth.Status);
        Assert.Equal(DebitOrderWording.Version, auth.ConsentWordingVersion);
        Assert.Equal(screen.WordingText, auth.ConsentWordingText);
        Assert.True(auth.ConsentedAt >= before);
        Assert.Equal((await h.Db.BankAccounts.SingleAsync()).Id, auth.BankAccountId);
        Assert.Equal(BankDetailRules.Token("Test Bank", "1234567890"), auth.AccountToken);
        Assert.Equal("****7890", auth.AccountMasked);
        Assert.True(auth.FormulaIsAmountDue);
        Assert.Contains("security code", auth.ConsentEvidence);
        Assert.NotNull(auth.Form27SentAt);
        Assert.NotNull(auth.ReducedToWritingOn);
        Assert.Contains(await h.Db.DeliveryRecords.ToListAsync(), d => d.DocumentType == "Form27" && d.DocumentId == auth.Id);
        Assert.True(screen.Form27Sent);
        Assert.Equal(RepaymentMethodChoice.DebitOrder, screen.Choice);

        // The existing collection check accepts it: the Form 27 notice is out and it is in writing.
        var due = h.Loan.Schedule.Min(r => r.DueDate);
        Assert.True(DebitOrderRules.Check(auth, h.Loan.Id, 50m, due, auth.AccountToken, 100m, false, null).Allowed);
    }

    [Fact]
    public async Task A_new_consent_replaces_the_earlier_authority()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.SubmitBankAsync();
        await h.AgreeToDebitOrderAsync();
        await h.AgreeToDebitOrderAsync();

        var all = await h.Db.PaymentAuthorisations.OrderBy(a => a.Id).ToListAsync();
        Assert.Equal(2, all.Count);
        Assert.Equal(AuthorisationStatus.CancelledByConsumer, all[0].Status);
        Assert.Equal(AuthorisationStatus.Active, all[1].Status);
    }

    [Fact]
    public async Task Paying_online_instead_is_refused_while_a_debit_order_is_mandatory_and_recorded_when_optional()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.SubmitBankAsync();

        var refused = await h.Authority.ChooseOnlinePaymentAsync(h.Customer.Id, h.Loan.Id, default);
        Assert.Equal(422, refused.Status);

        await h.SetParameterAsync(ParameterKeys.PayoutDebitOrderMandatory, "false");
        var chosen = await h.Authority.ChooseOnlinePaymentAsync(h.Customer.Id, h.Loan.Id, default);

        Assert.True(chosen.Ok, chosen.Error);
        Assert.False(chosen.Value!.Mandatory);
        Assert.Equal(RepaymentMethodChoice.OnlinePayment, chosen.Value.Choice);
        var record = await h.Db.RepaymentChoices.SingleAsync();
        Assert.Equal(DebitOrderWording.Version, record.WordingVersion);
        Assert.Contains("instant EFT or card", record.WordingText);
    }

    [Fact]
    public async Task A_repayment_choice_record_cannot_be_edited()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.SetParameterAsync(ParameterKeys.PayoutDebitOrderMandatory, "false");
        await h.Authority.ChooseOnlinePaymentAsync(h.Customer.Id, h.Loan.Id, default);

        var record = await h.Db.RepaymentChoices.SingleAsync();
        record.WordingText = "changed";

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task No_wording_the_consumer_sees_offers_set_off_or_priority()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.MakeReadyAsync();
        var payout = await h.Payouts.CreateAsync(h.Loan.Id, default);
        Assert.True(payout.Ok, payout.Error);

        var texts = new List<string>
        {
            (await h.Authority.ScreenAsync(h.Customer.Id, h.Loan.Id, default)).Value!.WordingText,
            (await h.Authority.ScreenAsync(h.Customer.Id, h.Loan.Id, default)).Value!.AlternativeText,
            BankAccountService.Notice,
            ConsumerPaymentRules.NoChargeStatement,
            (await h.Db.CreditAgreements.SingleAsync()).DocumentText,
            (await h.Db.Quotations.SingleAsync()).DocumentText
        };
        texts.AddRange(h.Messages.Sent.Select(m => m.Body));

        Assert.Contains(h.Messages.Sent, m => m.Body.Contains("FORM 27"));
        Assert.Contains(h.Messages.Sent, m => m.Subject.Contains("paid out"));
        foreach (var text in texts) Assert.Empty(PaymentWordingRules.Scan(text));
        foreach (var text in texts) Assert.Empty(ProhibitedClauses.Scan(text).Where(c => c.RuleId == "S90-SETOFF"));
    }
}

public class PayoutServiceTests
{
    private static async Task<PayoutHarness> ReadyAsync(LendingMode mode = LendingMode.Sandbox, bool payoutMock = true, bool verifierMock = true)
    {
        var h = await PayoutHarness.CreateAsync(mode, payoutMock, verifierMock);
        await h.MakeReadyAsync();
        return h;
    }

    [Fact]
    public async Task A_ready_loan_in_test_mode_records_a_simulated_payout_marked_test_and_confirms_it_to_the_consumer()
    {
        var h = await ReadyAsync();

        var result = await h.Payouts.CreateAsync(h.Loan.Id, default);

        Assert.True(result.Ok, result.Error);
        var payout = result.Value!;
        Assert.Equal(PayoutStatus.Paid, payout.Status);
        Assert.True(payout.IsTest);
        Assert.Equal(1, payout.AttemptCount);
        Assert.Equal(h.Loan.PrincipalAmount, payout.Amount);
        Assert.Equal($"PAYOUT-{h.Loan.LoanNumber}", payout.Reference);
        Assert.Equal("****7890", payout.AccountMasked);
        Assert.NotNull(payout.PaidAt);
        Assert.NotNull(payout.ConfirmationSentAt);
        Assert.Single(h.PayoutGateway.Requests);
        Assert.True(h.PayoutGateway.Requests[0].IsTest);
        var message = h.Messages.Sent.Single(m => m.Subject == "Your loan has been paid out");
        Assert.Contains("TEST", message.Body);
        Assert.Contains("****7890", message.Body);
        Assert.Contains(h.Loan.LoanNumber, message.Body);
        Assert.Contains(await h.Db.DeliveryRecords.ToListAsync(), d => d.DocumentType == "PayoutConfirmation" && d.DocumentId == payout.Id);
        Assert.Contains(await h.Db.AuditLogs.ToListAsync(), a => a.Action == "Payout.Paid");
        Assert.Contains(await h.Db.AuditLogs.ToListAsync(), a => a.Action == "Payout.Created");
    }

    [Fact]
    public async Task In_production_a_real_provider_pays_and_the_payout_is_not_marked_test()
    {
        var h = await ReadyAsync(LendingMode.Production, payoutMock: false, verifierMock: false);
        h.Loan.IsTest = false;
        await h.Db.SaveChangesAsync();

        var result = await h.Payouts.CreateAsync(h.Loan.Id, default);

        Assert.True(result.Ok, result.Error);
        Assert.Equal(PayoutStatus.Paid, result.Value!.Status);
        Assert.False(result.Value.IsTest);
        Assert.StartsWith("FAKE-", result.Value.GatewayReference);
        Assert.DoesNotContain("TEST", h.Messages.Sent.Single(m => m.Subject == "Your loan has been paid out").Body);
    }

    [Fact]
    public async Task A_mock_provider_can_never_pay_out_in_production()
    {
        var h = await ReadyAsync(LendingMode.Production, payoutMock: true, verifierMock: false);
        h.Loan.IsTest = false;
        await h.Db.SaveChangesAsync();

        var result = await h.Payouts.CreateAsync(h.Loan.Id, default);

        Assert.Equal(409, result.Status);
        Assert.Contains("No payout provider", result.Error);
        Assert.Empty(h.PayoutGateway.Requests);
        Assert.Empty(h.Db.Payouts);
    }

    [Fact]
    public async Task A_live_provider_is_never_used_in_test_mode_or_for_a_test_loan_in_production()
    {
        var sandbox = await ReadyAsync(LendingMode.Sandbox, payoutMock: false);
        Assert.Equal(409, (await sandbox.Payouts.CreateAsync(sandbox.Loan.Id, default)).Status);
        Assert.Empty(sandbox.PayoutGateway.Requests);

        var production = await ReadyAsync(LendingMode.Production, payoutMock: false, verifierMock: false);
        production.Loan.IsTest = true;
        await production.Db.SaveChangesAsync();
        var refused = await production.Payouts.CreateAsync(production.Loan.Id, default);
        Assert.Equal(409, refused.Status);
        Assert.Contains("test mode", refused.Error);
        Assert.Empty(production.PayoutGateway.Requests);
    }

    [Fact]
    public async Task Nothing_is_paid_when_new_lending_is_blocked()
    {
        var h = await ReadyAsync();
        h.Gate.Mode = LendingMode.Blocked;

        var result = await h.Payouts.CreateAsync(h.Loan.Id, default);

        Assert.Equal(409, result.Status);
        Assert.Contains("blocked", result.Error);
        Assert.Empty(h.PayoutGateway.Requests);
    }

    [Fact]
    public async Task Nothing_is_paid_without_a_bank_account()
    {
        var h = await PayoutHarness.CreateAsync();

        var result = await h.Payouts.CreateAsync(h.Loan.Id, default);

        Assert.Equal(409, result.Status);
        Assert.Contains("Add your bank account", result.Error);
        Assert.Empty(h.Db.Payouts);
    }

    [Fact]
    public async Task Nothing_is_paid_into_an_account_that_is_not_verified_or_not_the_consumers_own()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.SubmitBankAsync(holder: "Sipho Dlamini");
        Assert.Equal(409, (await h.Payouts.CreateAsync(h.Loan.Id, default)).Status);

        // Even a row marked verified is checked again against the name on the identity.
        var account = await h.Db.BankAccounts.SingleAsync();
        account.Status = BankVerificationStatus.Verified;
        await h.Db.SaveChangesAsync();
        var result = await h.Payouts.CreateAsync(h.Loan.Id, default);

        Assert.Equal(409, result.Status);
        Assert.Contains("not in your name", result.Error);
        Assert.Empty(h.PayoutGateway.Requests);
    }

    [Fact]
    public async Task Nothing_is_paid_into_another_customers_account()
    {
        var h = await PayoutHarness.CreateAsync();
        var other = await h.AddOtherCustomerAsync();
        await h.Banking.SubmitAsync(other.Id, null, new BankDetailsInput("Test Bank", "250655", "5555666677", BankAccountType.Cheque, "Sipho Dlamini", null), default);

        var result = await h.Payouts.CreateAsync(h.Loan.Id, default);

        Assert.Equal(409, result.Status);
        Assert.Contains("Add your bank account", result.Error);
        Assert.Empty(h.PayoutGateway.Requests);
    }

    [Fact]
    public async Task Nothing_is_paid_when_the_identity_is_not_verified()
    {
        var h = await ReadyAsync();
        h.Db.IdentityVerifications.RemoveRange(h.Db.IdentityVerifications);
        await h.Db.SaveChangesAsync();

        var result = await h.Payouts.CreateAsync(h.Loan.Id, default);

        Assert.Equal(409, result.Status);
        Assert.Contains("identity", result.Error);
    }

    [Fact]
    public async Task Nothing_is_paid_while_a_mandatory_debit_order_is_missing_but_an_optional_one_does_not_hold_it_up()
    {
        var h = await PayoutHarness.CreateAsync();
        await h.SubmitBankAsync();

        var blocked = await h.Payouts.CreateAsync(h.Loan.Id, default);
        Assert.Equal(409, blocked.Status);
        Assert.Contains("debit order", blocked.Error);
        Assert.Empty(h.PayoutGateway.Requests);

        await h.SetParameterAsync(ParameterKeys.PayoutDebitOrderMandatory, "false");
        var allowed = await h.Payouts.CreateAsync(h.Loan.Id, default);
        Assert.True(allowed.Ok, allowed.Error);
        Assert.Equal(PayoutStatus.Paid, allowed.Value!.Status);
    }

    [Fact]
    public async Task A_debit_order_on_a_different_account_does_not_count()
    {
        var h = await ReadyAsync();
        var authority = await h.Db.PaymentAuthorisations.SingleAsync();
        authority.AccountToken = BankDetailRules.Token("Other Bank", "9999999999");
        await h.Db.SaveChangesAsync();

        Assert.Equal(409, (await h.Payouts.CreateAsync(h.Loan.Id, default)).Status);
    }

    [Fact]
    public async Task A_cancelled_debit_order_or_one_without_the_form_27_does_not_count()
    {
        var h = await ReadyAsync();
        var authority = await h.Db.PaymentAuthorisations.SingleAsync();
        authority.Form27SentAt = null;
        await h.Db.SaveChangesAsync();
        Assert.Equal(409, (await h.Payouts.CreateAsync(h.Loan.Id, default)).Status);

        authority.Form27SentAt = DateTime.UtcNow;
        authority.Status = AuthorisationStatus.CancelledByConsumer;
        await h.Db.SaveChangesAsync();
        Assert.Equal(409, (await h.Payouts.CreateAsync(h.Loan.Id, default)).Status);
        Assert.Empty(h.PayoutGateway.Requests);
    }

    [Fact]
    public async Task Nothing_is_paid_until_the_signing_evidence_pack_is_complete()
    {
        var h = await ReadyAsync();
        var agreement = await h.Db.CreditAgreements.SingleAsync();
        agreement.EvidenceJson = null;
        await h.Db.SaveChangesAsync();
        var noEvidence = await h.Payouts.CreateAsync(h.Loan.Id, default);
        Assert.Equal(409, noEvidence.Status);
        Assert.Contains("signing evidence", noEvidence.Error);

        agreement.EvidenceJson = "{\"method\":\"AdvancedElectronic\"}";
        agreement.SignatureReference = null;
        await h.Db.SaveChangesAsync();
        Assert.Equal(409, (await h.Payouts.CreateAsync(h.Loan.Id, default)).Status);

        agreement.SignatureReference = "REF-1";
        h.Db.DeliveryRecords.RemoveRange(h.Db.DeliveryRecords.Where(d => d.DocumentType == Delivery.AgreementCopy));
        await h.Db.SaveChangesAsync();
        var noCopy = await h.Payouts.CreateAsync(h.Loan.Id, default);
        Assert.Equal(409, noCopy.Status);
        Assert.Contains("copy has not been delivered", noCopy.Error);
        Assert.Empty(h.PayoutGateway.Requests);
        Assert.Empty(h.Db.Payouts);
    }

    [Fact]
    public void The_evidence_pack_rule_lists_everything_that_is_missing()
    {
        var empty = new CreditAgreement();

        var missing = PayoutRules.EvidencePackMissing(empty, false);

        Assert.True(missing.Count >= 6);
        Assert.Empty(PayoutRules.EvidencePackMissing(new CreditAgreement
        {
            Status = AgreementStatus.Signed, SignedAt = DateTime.UtcNow, SignedBy = "T", SignatureMethod = SignatureMethod.AdvancedElectronic, SignatureReference = "R",
            EvidenceJson = "{\"a\":1}", DocumentHash = "H", SigningPlace = SigningPlace.Remote
        }, true));
    }

    [Theory]
    [InlineData(LendingMode.Blocked, true, false, PayoutMode.Refuse)]
    [InlineData(LendingMode.Blocked, false, false, PayoutMode.Refuse)]
    [InlineData(LendingMode.Sandbox, true, false, PayoutMode.Simulate)]
    [InlineData(LendingMode.Sandbox, true, true, PayoutMode.Simulate)]
    [InlineData(LendingMode.Sandbox, false, false, PayoutMode.Refuse)]
    [InlineData(LendingMode.Production, true, false, PayoutMode.Refuse)]
    [InlineData(LendingMode.Production, false, true, PayoutMode.Refuse)]
    [InlineData(LendingMode.Production, false, false, PayoutMode.Live)]
    public void The_payout_mode_follows_the_lending_gate_the_provider_and_the_loan(LendingMode mode, bool mock, bool testLoan, PayoutMode expected)
    {
        Assert.Equal(expected, PayoutRules.Decide(mode, mock, testLoan).Mode);
    }

    [Fact]
    public async Task A_payout_is_idempotent_and_a_loan_is_never_paid_twice()
    {
        var h = await ReadyAsync();

        var first = await h.Payouts.CreateAsync(h.Loan.Id, default);
        var second = await h.Payouts.CreateAsync(h.Loan.Id, default);
        var third = await h.Payouts.RetryAsync(first.Value!.Id, default);

        Assert.Equal(first.Value.Id, second.Value!.Id);
        Assert.Single(h.Db.Payouts);
        Assert.Single(h.PayoutGateway.Requests);
        Assert.Equal(409, third.Status);
        Assert.Equal(1, (await h.Db.Payouts.SingleAsync()).AttemptCount);
        Assert.Single(h.Messages.Sent, m => m.Subject == "Your loan has been paid out");
    }

    [Fact]
    public void The_database_allows_only_one_payout_per_loan_and_one_online_payment_per_gateway_reference()
    {
        using var db = TestDb.Create();

        Assert.Contains(db.Model.FindEntityType(typeof(Payout))!.GetIndexes(), i => i.IsUnique && i.Properties.Single().Name == nameof(Payout.LoanId));
        Assert.Contains(db.Model.FindEntityType(typeof(OnlinePayment))!.GetIndexes(), i => i.IsUnique && i.Properties.Single().Name == nameof(OnlinePayment.GatewayReference));
    }

    [Fact]
    public async Task A_failed_payout_is_retried_later_and_raises_one_alert_for_staff()
    {
        var h = await ReadyAsync();
        h.PayoutGateway.Fail = true;

        var result = await h.Payouts.CreateAsync(h.Loan.Id, default);

        var payout = result.Value!;
        Assert.Equal(PayoutStatus.Retrying, payout.Status);
        Assert.Equal(1, payout.AttemptCount);
        Assert.Contains("declined", payout.FailureReason);
        Assert.True(payout.NextAttemptAt > DateTime.UtcNow.AddMinutes(20));
        var task = await h.Db.StaffTasks.SingleAsync();
        Assert.Equal(TaskKind.PayoutFailed, task.Kind);
        Assert.Equal(h.Loan.Id, task.LoanId);
        Assert.Contains(h.Loan.LoanNumber, task.Title);
        Assert.Empty(h.Messages.Sent.Where(m => m.Subject == "Your loan has been paid out"));
        Assert.Contains(await h.Db.AuditLogs.ToListAsync(), a => a.Action == "Payout.Retrying");
    }

    [Fact]
    public async Task A_retry_that_is_not_yet_due_does_nothing_and_one_that_is_due_pays_without_a_second_alert()
    {
        var h = await ReadyAsync();
        h.PayoutGateway.Fail = true;
        var payout = (await h.Payouts.CreateAsync(h.Loan.Id, default)).Value!;
        h.PayoutGateway.Fail = false;

        Assert.Equal(0, await h.Payouts.RunDueAsync(DateTime.UtcNow, default));
        Assert.Single(h.PayoutGateway.Requests);

        Assert.Equal(1, await h.Payouts.RunDueAsync(payout.NextAttemptAt!.Value.AddSeconds(1), default));

        var paid = await h.Db.Payouts.SingleAsync();
        Assert.Equal(PayoutStatus.Paid, paid.Status);
        Assert.Equal(2, paid.AttemptCount);
        Assert.Null(paid.NextAttemptAt);
        Assert.Null(paid.FailureReason);
        Assert.Single(h.Db.StaffTasks);
        Assert.Single(h.Messages.Sent, m => m.Subject == "Your loan has been paid out");
    }

    [Fact]
    public async Task After_the_most_attempts_the_payout_fails_and_staff_are_alerted_again_and_can_retry_it()
    {
        var h = await ReadyAsync();
        await h.SetParameterAsync(ParameterKeys.PayoutMaxAttempts, "2");
        await h.SetParameterAsync(ParameterKeys.PayoutRetryDelayMinutes, "10");
        h.PayoutGateway.Fail = true;

        var payout = (await h.Payouts.CreateAsync(h.Loan.Id, default)).Value!;
        Assert.InRange(payout.NextAttemptAt!.Value, DateTime.UtcNow.AddMinutes(9), DateTime.UtcNow.AddMinutes(11));
        await h.Payouts.RunDueAsync(DateTime.UtcNow.AddHours(1), default);

        var failed = await h.Db.Payouts.SingleAsync();
        Assert.Equal(PayoutStatus.Failed, failed.Status);
        Assert.Equal(2, failed.AttemptCount);
        Assert.Null(failed.NextAttemptAt);
        Assert.Equal(2, h.Db.StaffTasks.Count(t => t.Kind == TaskKind.PayoutFailed));
        Assert.Contains(h.Db.StaffTasks, t => t.Title.Contains("after 2 attempts"));

        // Nothing more is tried on its own.
        Assert.Equal(0, await h.Payouts.RunDueAsync(DateTime.UtcNow.AddDays(1), default));

        h.PayoutGateway.Fail = false;
        var retried = await h.Payouts.RetryAsync(failed.Id, default);
        Assert.True(retried.Ok, retried.Error);
        Assert.Equal(PayoutStatus.Paid, retried.Value!.Status);
        Assert.Equal(3, retried.Value.AttemptCount);
    }

    [Fact]
    public async Task A_payout_that_stops_being_ready_is_not_paid_on_retry()
    {
        var h = await ReadyAsync();
        h.PayoutGateway.Fail = true;
        var payout = (await h.Payouts.CreateAsync(h.Loan.Id, default)).Value!;
        h.PayoutGateway.Fail = false;
        (await h.Db.BankAccounts.SingleAsync()).Status = BankVerificationStatus.Pending;
        await h.Db.SaveChangesAsync();

        await h.Payouts.RunDueAsync(payout.NextAttemptAt!.Value.AddSeconds(1), default);

        Assert.Single(h.PayoutGateway.Requests);
        Assert.Equal(PayoutStatus.Retrying, (await h.Db.Payouts.SingleAsync()).Status);
        Assert.Contains("waiting to be verified", (await h.Db.Payouts.SingleAsync()).FailureReason);
    }

    [Fact]
    public async Task A_retry_follows_an_account_that_was_changed_and_verified_again()
    {
        var h = await ReadyAsync();
        h.PayoutGateway.Fail = true;
        var payout = (await h.Payouts.CreateAsync(h.Loan.Id, default)).Value!;
        h.PayoutGateway.Fail = false;
        await h.SubmitBankAsync(account: "9876543210", stepUp: await h.StepUpAsync());
        // The debit order named the old account, so a new one is needed before the retry can go ahead.
        await h.AgreeToDebitOrderAsync();

        await h.Payouts.RunDueAsync(DateTime.UtcNow.AddHours(2), default);

        var paid = await h.Db.Payouts.SingleAsync();
        Assert.Equal(PayoutStatus.Paid, paid.Status);
        Assert.Equal("****3210", paid.AccountMasked);
        Assert.Equal(h.PayoutGateway.Requests.Last().AccountToken, BankDetailRules.Token("Test Bank", "9876543210"));
        Assert.Equal(payout.Id, paid.Id);
    }

    [Fact]
    public async Task A_provider_that_cannot_be_reached_counts_as_a_failed_attempt()
    {
        var h = await ReadyAsync();
        var throwing = new PayoutService(h.Db, new ThrowingPayoutGateway(), h.Gate, h.S.Parameters, h.Delivery, h.S.User);

        var result = await throwing.CreateAsync(h.Loan.Id, default);

        Assert.Equal(PayoutStatus.Retrying, result.Value!.Status);
        Assert.Contains("could not be reached", result.Value.FailureReason);
    }

    private class ThrowingPayoutGateway : IPayoutGateway
    {
        public bool IsMock => true;
        public string Name => "throws";
        public Task<PayoutGatewayResult> PayAsync(PayoutGatewayRequest request, CancellationToken ct) => throw new HttpRequestException("boom");
    }

    [Fact]
    public async Task A_loan_that_is_not_ready_is_not_released_and_a_website_loan_is_released_by_the_last_step()
    {
        var h = await PayoutHarness.CreateAsync();
        h.S.H.Application.Channel = ApplicationChannel.Website;
        await h.Db.SaveChangesAsync();

        await h.SubmitBankAsync();
        Assert.Empty(h.Db.Payouts);

        await h.AgreeToDebitOrderAsync();

        var payout = await h.Db.Payouts.SingleAsync();
        Assert.Equal(PayoutStatus.Paid, payout.Status);
        Assert.Single(h.PayoutGateway.Requests);
    }

    [Fact]
    public async Task A_loan_made_by_staff_is_never_released_automatically()
    {
        var h = await PayoutHarness.CreateAsync();

        await h.MakeReadyAsync();

        Assert.Empty(h.Db.Payouts);
        Assert.Equal(PayoutStatus.Paid, (await h.Payouts.CreateAsync(h.Loan.Id, default)).Value!.Status);
    }

    [Fact]
    public async Task A_loan_that_is_already_closed_is_not_paid_out()
    {
        var h = await ReadyAsync();
        h.Loan.Status = LoanStatus.Settled;
        await h.Db.SaveChangesAsync();

        var result = await h.Payouts.CreateAsync(h.Loan.Id, default);

        Assert.Equal(409, result.Status);
        Assert.Empty(h.PayoutGateway.Requests);
    }

    [Fact]
    public async Task An_open_duplicate_bank_account_review_holds_the_payout_until_staff_clear_it()
    {
        var h = await ReadyAsync();
        var other = await h.AddOtherCustomerAsync();
        h.Db.DuplicateCandidates.Add(new DuplicateCandidate { CustomerId = h.Customer.Id, OtherCustomerId = other.Id, Reason = DuplicateReason.BankAccount, Detail = "same account" });
        await h.Db.SaveChangesAsync();

        var held = await h.Payouts.CreateAsync(h.Loan.Id, default);
        Assert.Equal(409, held.Status);
        Assert.Contains("staff member is checking", held.Error);

        (await h.Db.DuplicateCandidates.SingleAsync()).Status = DuplicateStatus.Dismissed;
        await h.Db.SaveChangesAsync();
        Assert.Equal(PayoutStatus.Paid, (await h.Payouts.CreateAsync(h.Loan.Id, default)).Value!.Status);
    }

    [Fact]
    public async Task The_consumer_sees_the_steps_still_to_do_and_then_the_payout_and_not_the_internal_reason()
    {
        var h = await PayoutHarness.CreateAsync();
        var before = (await h.Payouts.ConsumerStatusAsync(h.Customer.Id, h.Loan.Id, default)).Value!;
        Assert.Null(before.Status);
        Assert.Contains(before.Steps, s => s.Key == "bank" && !s.Met);
        Assert.Contains(before.Steps, s => s.Key == "authority" && !s.Met);
        Assert.Contains(before.Steps, s => s.Key == "signed" && s.Met);
        Assert.Contains("as soon as", before.Headline);

        await h.MakeReadyAsync();
        h.PayoutGateway.Fail = true;
        await h.Payouts.CreateAsync(h.Loan.Id, default);
        var retrying = (await h.Payouts.ConsumerStatusAsync(h.Customer.Id, h.Loan.Id, default)).Value!;
        Assert.Equal(PayoutStatus.Retrying, retrying.Status);
        Assert.DoesNotContain("declined", retrying.Headline);

        h.PayoutGateway.Fail = false;
        await h.Payouts.RunDueAsync(DateTime.UtcNow.AddDays(1), default);
        var paid = (await h.Payouts.ConsumerStatusAsync(h.Customer.Id, h.Loan.Id, default)).Value!;
        Assert.Equal(PayoutStatus.Paid, paid.Status);
        Assert.Contains("****7890", paid.Headline);
        Assert.True(paid.IsTest);
    }

    [Fact]
    public async Task Another_customer_cannot_see_the_payout_status()
    {
        var h = await PayoutHarness.CreateAsync();
        var other = await h.AddOtherCustomerAsync();

        Assert.Equal(404, (await h.Payouts.ConsumerStatusAsync(other.Id, h.Loan.Id, default)).Status);
    }

    [Fact]
    public async Task Staff_can_list_and_filter_payouts_and_only_finance_can_retry()
    {
        var h = await ReadyAsync();
        h.PayoutGateway.Fail = true;
        var payout = (await h.Payouts.CreateAsync(h.Loan.Id, default)).Value!;

        var all = await h.Payouts.ListAsync(null, default);
        var retrying = await h.Payouts.ListAsync(PayoutStatus.Retrying, default);
        var paid = await h.Payouts.ListAsync(PayoutStatus.Paid, default);

        Assert.Single(all);
        Assert.Single(retrying);
        Assert.Empty(paid);
        Assert.Equal("Thandi Nkosi", all[0].Customer);
        Assert.Equal(3, all[0].MaxAttempts);
        Assert.Equal(404, (await h.Payouts.GetAsync(999, default)).Status);
        Assert.Equal(404, (await h.Payouts.RetryAsync(999, default)).Status);

        var retry = typeof(PayoutsController).GetMethod(nameof(PayoutsController.Retry))!;
        Assert.Contains(Roles.Finance, retry.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single().Roles!);
        Assert.DoesNotContain(Roles.CreditOfficer, retry.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), false)
            .Cast<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().Single().Roles!);
        Assert.NotEqual(0, payout.Id);
    }

    [Fact]
    public void New_parameters_are_seeded_with_unique_keys()
    {
        var keys = DataSeeder.Parameters().Select(p => p.Key).ToList();

        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.Contains(ParameterKeys.PayoutDebitOrderMandatory, keys);
        Assert.Contains(ParameterKeys.PayoutMaxAttempts, keys);
        Assert.Contains(ParameterKeys.PayoutRetryDelayMinutes, keys);
    }
}
