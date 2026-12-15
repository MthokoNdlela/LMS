using LoanManagement.Api.Controllers;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Tests;

public class ReasonTests
{
    [Fact]
    public void Every_reason_code_the_engine_can_return_has_plain_language_text()
    {
        var engineCodes = new[]
        {
            "LENDING_BLOCKED", "NOT_NATURAL_PERSON", "UNDER_AGE", "COURT_ORDER_DECLARED", "DEBT_REVIEW_ACTIVE", "IDENTITY_FAILED",
            "IDENTITY_NOT_VERIFIED", "NO_ASSESSMENT", "PRINCIPAL_ABOVE_LIMIT", "TERM_ABOVE_LIMIT", "AFFORDABILITY_FAIL", "AFFORDABILITY_REFER",
            "OVER_INDEBTED", "INSUFFICIENT_DEBT_INFORMATION", "UNDERSTANDING_FAILED", "DATA_INCOMPLETE", "INCOME_INCONSISTENT",
            "NO_BUREAU_SCORE", "SCORE_BELOW_MINIMUM", "SCORE_BORDERLINE", "ADVERSE_LISTING", "ABOVE_AUTO_APPROVAL_LIMIT", "TOO_MANY_LOANS",
            "SCORE_MODEL_BELOW_CUTOFF", "UNDERSTANDING_NOT_CLEARED", "MANUAL_DECLINE"
        };

        foreach (var code in engineCodes)
        {
            Assert.NotNull(ReasonCatalogue.Find(code));
            Assert.False(string.IsNullOrWhiteSpace(ReasonCatalogue.Plain(code, "en")));
        }
        Assert.Equal(ReasonCatalogue.All.Count, ReasonCatalogue.All.Select(r => r.Code).Distinct().Count());
    }

    [Fact]
    public void An_unknown_language_falls_back_to_english() =>
        Assert.Equal(ReasonCatalogue.Plain("OVER_INDEBTED", "en"), ReasonCatalogue.Plain("OVER_INDEBTED", "zu"));

    private static async Task<(OriginationHarness H, ReasonsController C)> Declined(string? bureauName = "Test Bureau", int bureauScore = 700)
    {
        var h = new OriginationHarness(bureauScore: bureauScore);
        h.Customer.DebtReviewStatus = DebtReviewStatus.UnderReview;
        await h.SubmitAsync();
        var parameters = new RegulatoryParameters(h.Db);
        var user = new TestUser(7, "officer");
        var c = new ReasonsController(h.Db, new FakeAccess(), user, new Templates(h.Db), new BusinessDays(h.Db), parameters, h.Delivery,
            new LendingGate(h.Db, parameters),
            Options.Create(new CompanyOptions { Name = "Test Lender (Pty) Ltd", RegisteredAddress = "10 Church Street, Durban" }),
            Options.Create(new BureauOptions { Name = bureauName ?? "", Address = "1 Bureau Road", Contact = "0800 000 000" })).WithContext();
        return (h, c);
    }

    [Fact]
    public async Task A_request_for_reasons_gets_a_due_date_five_business_days_out_when_no_deadline_is_set()
    {
        var (h, c) = await Declined();

        var result = await c.Create(h.Application.Id, new ReasonRequestRequest { Via = "Phone call" }, default);

        var rr = await h.Db.ReasonRequests.SingleAsync();
        Assert.Equal(new BusinessDayCalendar().AddBusinessDays(TestDb.Today, 5), rr.DueOn);
        Assert.Equal("DEBT_REVIEW_ACTIVE", rr.DominantReasonCode);
        Assert.Equal("Phone call", rr.RequestedVia);
        Assert.NotNull(result.Result);
    }

    [Fact]
    public async Task Reasons_cannot_be_requested_for_an_application_that_was_not_declined_or_twice_at_once()
    {
        var approved = new OriginationHarness();
        await approved.SubmitAsync();
        var parameters = new RegulatoryParameters(approved.Db);
        var c1 = new ReasonsController(approved.Db, new FakeAccess(), new TestUser(7, "o"), new Templates(approved.Db), new BusinessDays(approved.Db),
            parameters, approved.Delivery, new LendingGate(approved.Db, parameters), Options.Create(new CompanyOptions()), Options.Create(new BureauOptions())).WithContext();
        Assert.Equal(StatusCodes.Status409Conflict, (await c1.Create(approved.Application.Id, new ReasonRequestRequest(), default)).Result.Status());

        var (h, c) = await Declined();
        await c.Create(h.Application.Id, new ReasonRequestRequest(), default);
        Assert.Equal(StatusCodes.Status409Conflict, (await c.Create(h.Application.Id, new ReasonRequestRequest(), default)).Result.Status());
    }

    [Fact]
    public async Task The_letter_is_made_from_the_template_and_delivery_is_recorded_with_proof()
    {
        var (h, c) = await Declined();
        await c.Create(h.Application.Id, new ReasonRequestRequest(), default);
        var id = (await h.Db.ReasonRequests.SingleAsync()).Id;

        await c.GenerateLetter(id, default);
        var letter = await h.Db.ReasonRequests.SingleAsync();
        Assert.Equal(ReasonRequestStatus.LetterReady, letter.Status);
        Assert.Contains("under debt review", letter.LetterText);
        Assert.Contains("NCRCP9999", letter.LetterText);
        Assert.Contains("Thandi Nkosi", letter.LetterText);

        await c.Deliver(id, new DeliverReasonRequest(), default);
        var delivered = await h.Db.ReasonRequests.SingleAsync();
        Assert.Equal(ReasonRequestStatus.Delivered, delivered.Status);
        Assert.False(string.IsNullOrWhiteSpace(delivered.DeliveryProof));
        Assert.Contains(await h.Db.DeliveryRecords.ToListAsync(), d => d.DocumentType == "ReasonLetter" && d.DocumentHash == delivered.LetterHash);
    }

    [Fact]
    public async Task A_letter_cannot_be_delivered_before_it_is_generated()
    {
        var (h, c) = await Declined();
        await c.Create(h.Application.Id, new ReasonRequestRequest(), default);

        var result = await c.Deliver((await h.Db.ReasonRequests.SingleAsync()).Id, new DeliverReasonRequest(), default);

        Assert.Equal(StatusCodes.Status409Conflict, result.Result.Status());
    }

    [Fact]
    public async Task A_refusal_that_relied_on_an_adverse_bureau_result_names_the_bureau()
    {
        var (h, c) = await Declined(bureauScore: 500);
        h.Customer.DebtReviewStatus = DebtReviewStatus.None;
        h.Application.Status = ApplicationStatus.Draft;
        await h.Db.SaveChangesAsync();
        await h.SubmitAsync();
        Assert.Equal("SCORE_BELOW_MINIMUM", h.Application.DecisionReasonCode);

        await c.Create(h.Application.Id, new ReasonRequestRequest(), default);
        await c.GenerateLetter((await h.Db.ReasonRequests.SingleAsync()).Id, default);

        var text = (await h.Db.ReasonRequests.SingleAsync()).LetterText!;
        Assert.Contains("credit bureau", text);
        Assert.Contains("Test Bureau", text);
        Assert.Contains("0800 000 000", text);
    }

    [Fact]
    public async Task A_bureau_based_letter_cannot_be_made_without_the_bureau_details()
    {
        var (h, _) = await Declined(bureauName: null, bureauScore: 500);
        var app = h.Application;

        var template = await new Templates(h.Db).ResolveAsync(TemplateType.ReasonLetter, "en", false, default);
        Assert.Throws<DocumentFieldMissingException>(() => DocumentGenerator.ReasonLetter(
            app, h.Customer, new CompanyOptions { Name = "L", RegisteredAddress = "A" }, new BureauOptions(), "NCR1", false, true,
            "ADVERSE_LISTING", "en", template!));
    }

    [Fact]
    public async Task The_report_shows_overdue_requests_and_the_time_taken()
    {
        var (h, c) = await Declined();
        await c.Create(h.Application.Id, new ReasonRequestRequest(), default);
        var rr = await h.Db.ReasonRequests.SingleAsync();
        rr.DueOn = TestDb.Today.AddDays(-1);
        await h.Db.SaveChangesAsync();

        var report = (await c.Report(default)).Value!;

        Assert.Equal(1, report.Total);
        Assert.Equal(1, report.Overdue);
        Assert.Null(report.AverageDaysTaken);
    }
}

public class ReplacementTests
{
    private static async Task<(OriginationHarness H, Loan First)> WithFirstLoan()
    {
        var h = new OriginationHarness();
        var agreement = await h.ApprovedToAgreementAsync();
        var signed = await h.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "d", "1.2.3.4", false, "Thandi Nkosi"), default);
        Assert.True(signed.Ok, signed.Error);
        return (h, signed.Value!);
    }

    private static async Task<LoanApplication> TopUpApplication(OriginationHarness h, Loan first, decimal amount = 3000m, ReplacementKind kind = ReplacementKind.TopUp)
    {
        var app = new LoanApplication
        {
            ApplicationNumber = "APP-000002", Customer = h.Customer, LoanProduct = h.Product, RequestedAmount = amount, TermMonths = 3,
            Status = ApplicationStatus.Submitted, IncomeType = IncomeType.Salaried, GrossMonthlyIncome = 15_000m, StatutoryDeductions = 2_000m,
            DeclaredExpenses = 4_000m, DeclaredObligations = 500m, DeclaredCourtOrder = false, DeclaredDebtReview = false,
            DeclarationsAt = DateTime.UtcNow, TruthConfirmedAt = DateTime.UtcNow, ReplacesLoanId = first.Id, ReplacementKind = kind
        };
        h.Db.LoanApplications.Add(app);
        await h.Db.SaveChangesAsync();
        return app;
    }

    [Fact]
    public void The_settlement_value_is_principal_owed_plus_interest_and_fees_already_due()
    {
        var today = new DateOnly(2025, 3, 15);
        var schedule = new List<RepaymentSchedule>
        {
            new() { DueDate = new DateOnly(2025, 2, 15), PrincipalDue = 500, InterestDue = 100, FeesDue = 60, PrincipalPaid = 500, InterestPaid = 100, FeesPaid = 20 },
            new() { DueDate = new DateOnly(2025, 3, 15), PrincipalDue = 500, InterestDue = 80, FeesDue = 60 },
            new() { DueDate = new DateOnly(2025, 4, 15), PrincipalDue = 500, InterestDue = 50, FeesDue = 60 }
        };

        var result = SettlementCalculator.Calculate(schedule, today);

        Assert.Equal(1000m, result.Principal);
        Assert.Equal(40m + 140m, result.InterestAndFeesDue);
        Assert.Equal(1180m, result.Value);
        Assert.Equal(110m, result.UnearnedWaived);
    }

    [Fact]
    public async Task A_top_up_is_a_new_application_that_goes_through_the_full_pipeline_and_pays_no_initiation_fee()
    {
        var (h, first) = await WithFirstLoan();
        var app = await TopUpApplication(h, first);

        var run = await h.Origination.AssessAndDecideAsync(app, InsuranceCover.None, null, default);
        await h.Db.SaveChangesAsync();

        Assert.Equal(DecisionOutcome.Approved, run.Result.Outcome);
        Assert.Equal(0m, run.Pricing.InitiationFee);
        // The replaced loan is not counted as an existing obligation or a concurrent loan.
        Assert.DoesNotContain(run.Result.Rules, r => r.ReasonCode == "TOO_MANY_LOANS");
        Assert.Equal(1, await h.Db.AffordabilityAssessments.CountAsync(a => a.LoanApplicationId == app.Id));
    }

    [Fact]
    public async Task The_replacement_quotation_shows_the_settlement_separately_and_charges_a_later_loan_rate()
    {
        var (h, first) = await WithFirstLoan();
        var app = await TopUpApplication(h, first);
        await h.Origination.AssessAndDecideAsync(app, InsuranceCover.None, null, default);
        await h.Db.SaveChangesAsync();

        var quote = (await h.Contracting.CreateQuotationAsync(app, InsuranceCover.None, default)).Value!;

        Assert.Equal(first.Id, quote.ReplacedLoanId);
        // The initiation fee is owed from the day the agreement is made, so it is part of an early settlement.
        Assert.Equal(2265m, quote.SettlementValue);
        Assert.Equal(735m, quote.NetProceeds);
        Assert.Equal(0m, quote.InitiationFee);
        Assert.False(quote.IsFirstLoanOfYear);
        Assert.Equal(3m, quote.MonthlyRatePercent);
        Assert.True(quote.DocumentText.Contains("Settlement of the earlier loan: R2265.00"), quote.DocumentText);
    }

    [Fact]
    public async Task The_old_loan_is_closed_only_when_the_new_loan_is_created()
    {
        var (h, first) = await WithFirstLoan();
        var app = await TopUpApplication(h, first);
        await h.Origination.AssessAndDecideAsync(app, InsuranceCover.None, null, default);
        await h.Db.SaveChangesAsync();
        await h.Contracting.CreateQuotationAsync(app, InsuranceCover.None, default);
        var check = (await h.Contracting.StartUnderstandingAsync(app, default)).Value!;
        await h.Contracting.SubmitAnswersAsync(app, OriginationHarness.CorrectAnswers(check), default);
        var agreement = (await h.Contracting.CreateAgreementAsync(app, default)).Value!;

        // Before signing nothing has changed.
        Assert.Equal(LoanStatus.Active, (await h.Db.Loans.SingleAsync(l => l.Id == first.Id)).Status);

        var signed = await h.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "d", "1.2.3.4", false, "Thandi Nkosi"), default);

        Assert.True(signed.Ok, signed.Error);
        var old = await h.Db.Loans.Include(l => l.Schedule).SingleAsync(l => l.Id == first.Id);
        Assert.Equal(LoanStatus.Settled, old.Status);
        Assert.Equal(0m, old.TotalOutstanding);
        Assert.Equal(first.Id, signed.Value!.ReplacesLoanId);
        var payment = await h.Db.Payments.SingleAsync(p => p.LoanId == first.Id);
        Assert.Equal(PaymentMethod.Refinance, payment.Method);
        Assert.Equal(2265m, payment.Amount);
        Assert.Equal(3000m, signed.Value.PrincipalAmount);
    }

    [Fact]
    public async Task A_replacement_smaller_than_the_settlement_is_refused()
    {
        var (h, first) = await WithFirstLoan();
        var app = await TopUpApplication(h, first, amount: 1500m);
        await h.Origination.AssessAndDecideAsync(app, InsuranceCover.None, null, default);
        await h.Db.SaveChangesAsync();

        var quote = await h.Contracting.CreateQuotationAsync(app, InsuranceCover.None, default);

        Assert.False(quote.Ok);
        Assert.Contains("settle", quote.Error!);
    }

    [Fact]
    public async Task The_kinds_of_replacement_that_carry_no_initiation_fee_are_configurable()
    {
        var (h, first) = await WithFirstLoan();
        var app = await TopUpApplication(h, first, kind: ReplacementKind.Consolidation);
        Assert.True(await h.Origination.IsFeeFreeReplacementAsync(app, TestDb.Today, default));

        var kinds = await h.Db.RegulatoryParameters.SingleAsync(p => p.Key == ParameterKeys.ReplacementKindsCaught);
        kinds.Value = "TopUp";
        await h.Db.SaveChangesAsync();

        Assert.False(await h.Origination.IsFeeFreeReplacementAsync(app, TestDb.Today, default));
        app.ReplacementKind = ReplacementKind.TopUp;
        Assert.True(await h.Origination.IsFeeFreeReplacementAsync(app, TestDb.Today, default));

        var off = await h.Db.RegulatoryParameters.SingleAsync(p => p.Key == ParameterKeys.ReplacementNoInitiationFee);
        off.Value = "false";
        await h.Db.SaveChangesAsync();
        Assert.False(await h.Origination.IsFeeFreeReplacementAsync(app, TestDb.Today, default));
    }

    [Fact]
    public async Task The_principal_of_an_existing_loan_cannot_be_increased_directly()
    {
        var (h, first) = await WithFirstLoan();
        var loan = await h.Db.Loans.SingleAsync(l => l.Id == first.Id);

        loan.PrincipalAmount += 500m;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => h.Db.SaveChangesAsync());
        Assert.Contains("replacement application", ex.Message);
    }

    [Fact]
    public async Task The_principal_of_a_loan_can_still_be_reduced_or_left_alone()
    {
        var (h, first) = await WithFirstLoan();
        var loan = await h.Db.Loans.SingleAsync(l => l.Id == first.Id);
        loan.PrincipalAmount -= 100m;

        await h.Db.SaveChangesAsync();

        Assert.Equal(1900m, (await h.Db.Loans.SingleAsync(l => l.Id == first.Id)).PrincipalAmount);
    }
}

public class DeliveryTests
{
    [Fact]
    public async Task Issuing_a_quotation_records_proof_of_delivery_in_the_register()
    {
        var h = new OriginationHarness();
        h.Customer.PreferredDelivery = DeliveryChannel.Email;
        await h.SubmitAsync();

        var quote = (await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.None, default)).Value!;

        var record = await h.Db.DeliveryRecords.SingleAsync();
        Assert.Equal("Quotation", record.DocumentType);
        Assert.Equal(quote.DocumentHash, record.DocumentHash);
        Assert.Equal(DeliveryChannel.Email, record.Channel);
        Assert.StartsWith("MOCK-EMAIL", record.Proof);
        Assert.Equal(record.Proof, quote.DeliveryProof);
    }

    [Fact]
    public async Task A_web_page_delivery_is_logged_without_sending_anything()
    {
        var h = new OriginationHarness();
        h.Customer.PreferredDelivery = DeliveryChannel.WebPage;
        await h.SubmitAsync();

        await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.None, default);

        Assert.Contains("printable web page", (await h.Db.DeliveryRecords.SingleAsync()).Proof);
    }

    [Fact]
    public async Task Signing_records_the_notice_address_and_sends_the_agreement_copy()
    {
        var h = new OriginationHarness();
        var agreement = await h.ApprovedToAgreementAsync();

        await h.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "d", "1.2.3.4", false, "Thandi Nkosi"), default);

        var address = await h.Delivery.CurrentNoticeAddressAsync(h.Customer.Id, default);
        Assert.Equal(AddressSource.Agreement, address!.Source);
        Assert.Contains("1 Main Road", address.Address);
        Assert.Contains(await h.Db.DeliveryRecords.ToListAsync(), d => d.DocumentType == Delivery.AgreementCopy && !d.IsReplacementCopy);
    }

    [Fact]
    public async Task The_address_the_consumer_most_recently_gave_is_the_address_for_notices()
    {
        var h = new OriginationHarness();
        await h.ApprovedToAgreementAsync();
        h.Db.NoticeAddresses.Add(new NoticeAddress { Customer = h.Customer, Address = "5 New Street", Source = AddressSource.WrittenRequest, RecordedAt = DateTime.UtcNow.AddMinutes(5), RecordedBy = "staff" });
        await h.Db.SaveChangesAsync();

        Assert.Equal("5 New Street", (await h.Delivery.CurrentNoticeAddressAsync(h.Customer.Id, default))!.Address);
    }

    [Fact]
    public async Task One_free_replacement_copy_is_allowed_within_a_year_and_a_second_is_refused()
    {
        var h = new OriginationHarness();
        var agreement = await h.ApprovedToAgreementAsync();
        await h.Contracting.SignAsync(agreement, new SignRequest("AdvancedElectronic", null, "d", "1.2.3.4", false, "Thandi Nkosi"), default);
        var signed = await h.Db.CreditAgreements.Include(a => a.LoanApplication).ThenInclude(a => a.Customer).SingleAsync();

        var first = await h.Delivery.SendReplacementAgreementCopyAsync(signed, default);
        await h.Db.SaveChangesAsync();
        var second = await h.Delivery.SendReplacementAgreementCopyAsync(signed, default);

        Assert.True(first.Allowed);
        Assert.True(first.Record!.IsReplacementCopy);
        Assert.False(second.Allowed);
        Assert.Contains("fee the regulations permit", second.Reason!);
    }

    [Fact]
    public async Task An_unsigned_agreement_cannot_be_copied()
    {
        var h = new OriginationHarness();
        var agreement = await h.ApprovedToAgreementAsync();

        Assert.False((await h.Delivery.SendReplacementAgreementCopyAsync(agreement, default)).Allowed);
    }
}
