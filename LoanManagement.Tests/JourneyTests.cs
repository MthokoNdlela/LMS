using System.Text;
using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public class JourneyRulesTests
{
    [Fact]
    public void The_limits_message_is_clear_for_an_amount_or_a_term_above_the_limit()
    {
        Assert.Contains("R8000.00", ApplicationLimits.Check(8001m, 3, 8000m, 6, 500m, 1));
        Assert.Contains("6 months", ApplicationLimits.Check(2000m, 7, 8000m, 6, 500m, 1));
        Assert.Null(ApplicationLimits.Check(8000m, 6, 8000m, 6, 500m, 1));
        Assert.NotNull(ApplicationLimits.Check(100m, 3, 8000m, 6, 500m, 1));
    }

    [Theory]
    [InlineData(0, 1, true)]
    [InlineData(1, 1, false)]
    [InlineData(1, 2, true)]
    [InlineData(2, 2, false)]
    public void The_cap_on_open_applications_is_configurable(int open, int max, bool allowed)
    {
        Assert.Equal(allowed, ApplicationCaps.Check(open, max) is null);
    }

    [Fact]
    public void Only_submitted_referred_or_approved_applications_without_a_loan_count_as_open()
    {
        Assert.False(ApplicationCaps.IsOpen(ApplicationStatus.Draft, false));
        Assert.True(ApplicationCaps.IsOpen(ApplicationStatus.Submitted, false));
        Assert.True(ApplicationCaps.IsOpen(ApplicationStatus.UnderReview, false));
        Assert.True(ApplicationCaps.IsOpen(ApplicationStatus.Approved, false));
        Assert.False(ApplicationCaps.IsOpen(ApplicationStatus.Approved, true));
        Assert.False(ApplicationCaps.IsOpen(ApplicationStatus.Declined, false));
        Assert.False(ApplicationCaps.IsOpen(ApplicationStatus.Withdrawn, false));
    }

    [Fact]
    public void The_waiting_period_after_a_decline_applies_until_it_ends_or_staff_waive_it()
    {
        var now = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        Assert.NotNull(ReapplicationRule.Check(now.AddDays(-5), 30, now, false));
        Assert.Contains("2026-07-10", ReapplicationRule.Check(now.AddDays(-5), 30, now, false));
        Assert.Null(ReapplicationRule.Check(now.AddDays(-31), 30, now, false));
        Assert.Null(ReapplicationRule.Check(now.AddDays(-5), 30, now, true));
        Assert.Null(ReapplicationRule.Check(null, 30, now, false));
        Assert.Null(ReapplicationRule.Check(now.AddDays(-5), 0, now, false));
    }

    [Fact]
    public void The_page_says_approved_only_when_the_decision_record_and_the_assessment_agree()
    {
        StateInput Input(ApplicationStatus s, bool approved = false, bool assessed = false, bool offer = false, bool expired = false, bool loan = false) =>
            new(s, loan, approved, assessed, offer, expired);

        Assert.Equal(ApplicationState.BeingAssessed, ApplicationStates.Derive(Input(ApplicationStatus.Approved)));
        Assert.Equal(ApplicationState.BeingAssessed, ApplicationStates.Derive(Input(ApplicationStatus.Approved, approved: true)));
        Assert.Equal(ApplicationState.BeingAssessed, ApplicationStates.Derive(Input(ApplicationStatus.Approved, assessed: true)));
        Assert.Equal(ApplicationState.Approved, ApplicationStates.Derive(Input(ApplicationStatus.Approved, true, true)));
        Assert.Equal(ApplicationState.Expired, ApplicationStates.Derive(Input(ApplicationStatus.Approved, true, true, expired: true)));
        Assert.Equal(ApplicationState.Received, ApplicationStates.Derive(Input(ApplicationStatus.Submitted)));
        Assert.Equal(ApplicationState.Referred, ApplicationStates.Derive(Input(ApplicationStatus.UnderReview)));
        Assert.Equal(ApplicationState.Declined, ApplicationStates.Derive(Input(ApplicationStatus.Declined)));
        Assert.Equal(ApplicationState.OfferedLowerAmount, ApplicationStates.Derive(Input(ApplicationStatus.Declined, offer: true)));
        Assert.Equal(ApplicationState.Withdrawn, ApplicationStates.Derive(Input(ApplicationStatus.Withdrawn)));
        Assert.Equal(ApplicationState.Signed, ApplicationStates.Derive(Input(ApplicationStatus.Approved, true, true, loan: true)));
    }

    [Fact]
    public void No_message_before_the_final_decision_calls_the_application_approved()
    {
        foreach (var state in Enum.GetValues<ApplicationState>().Where(s => s is not (ApplicationState.Approved or ApplicationState.Signed)))
        {
            var text = OutcomeMessages.For(state, 2);
            Assert.DoesNotContain("approved", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("approve ", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void A_decline_message_gives_no_reason_and_points_to_the_written_reason()
    {
        var text = OutcomeMessages.For(ApplicationState.Declined, null);
        Assert.Contains("in writing", text);
        foreach (var word in new[] { "affordable", "income", "credit score", "debt review", "bureau" })
            Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_referred_message_gives_the_expected_response_time()
    {
        Assert.Contains("2 business days", OutcomeMessages.For(ApplicationState.Referred, 2));
        Assert.Contains("1 business day.", OutcomeMessages.For(ApplicationState.Referred, 1));
    }

    [Fact]
    public void A_lower_offer_is_the_largest_affordable_step_of_ten_rand()
    {
        // Affordable up to R1 234: the largest multiple of R10 is R1 230.
        Assert.Equal(1230m, LowerOfferCalculator.Largest(2000m, 500m, p => p <= 1234m));
        Assert.Equal(500m, LowerOfferCalculator.Largest(2000m, 500m, p => p <= 500m));
        Assert.Equal(1990m, LowerOfferCalculator.Largest(2000m, 500m, p => true));
        Assert.Null(LowerOfferCalculator.Largest(2000m, 500m, p => p < 500m));
        Assert.Null(LowerOfferCalculator.Largest(500m, 500m, p => true));
    }

    [Fact]
    public void The_largest_instalment_keeps_the_stress_case_affordable()
    {
        Assert.Equal(909.09m, LowerOfferCalculator.MaxInstalment(1000m, 10m));
        Assert.Equal(0m, LowerOfferCalculator.MaxInstalment(-5m, 10m));
    }

    [Theory]
    [InlineData("%PDF-1.7 rest", "application/pdf")]
    [InlineData("\u0089PNG\r\n\u001a\n....", "image/png")]
    [InlineData("\u00ff\u00d8\u00ff\u00e0....", "image/jpeg")]
    [InlineData("plain text", "")]
    [InlineData("MZ executable", "")]
    public void The_file_type_is_read_from_the_first_bytes(string content, string expected)
    {
        var sniffed = UploadedFiles.Sniff(Encoding.Latin1.GetBytes(content));
        Assert.Equal(expected, sniffed ?? "");
    }

    [Theory]
    [InlineData("a.pdf", "application/pdf", true)]
    [InlineData("a.PNG", "image/png", true)]
    [InlineData("a.jpeg", "image/jpeg", true)]
    [InlineData("a.png", "application/pdf", false)]
    [InlineData("a.exe", "image/jpeg", false)]
    public void The_file_name_must_match_the_file_type(string name, string type, bool ok)
    {
        Assert.Equal(ok, UploadedFiles.ExtensionMatches(name, type));
    }

    [Fact]
    public void A_file_name_loses_folders_and_odd_characters()
    {
        Assert.Equal("evil.pdf", UploadedFiles.SafeName("..\\..\\evil.pdf"));
        Assert.Equal("a_b_.pdf", UploadedFiles.SafeName("a<b>.pdf"));
        Assert.Equal("document", UploadedFiles.SafeName(""));
    }

    [Fact]
    public void The_agreement_is_split_into_its_headed_sections()
    {
        var sections = AgreementSections.Split(DefaultTemplates.Agreement.Replace("{{", "").Replace("}}", ""));
        Assert.Contains(sections, s => s.Title == "THE LOAN");
        Assert.Contains(sections, s => s.Title == "YOUR RIGHTS");
        Assert.True(sections.Count >= 6);
    }
}

public class DraftAndSubmitTests
{
    [Fact]
    public async Task An_amount_above_the_limit_is_blocked_with_a_clear_message()
    {
        var j = await JourneyHarness.CreateAsync();

        var amount = await j.Journey.StartAsync(j.Customer.Id, 8001m, 3, null, j.Ctx, default);
        var term = await j.Journey.StartAsync(j.Customer.Id, 2000m, 7, null, j.Ctx, default);
        var cost = await j.Journey.CostAsync(j.Customer.Id, 9000m, 3, default);

        Assert.Equal(422, amount.Status);
        Assert.Contains("R8000.00", amount.Error);
        Assert.Equal(422, term.Status);
        Assert.Contains("6 months", term.Error);
        Assert.Equal(422, cost.Status);
        Assert.Empty(j.Apps);
    }

    [Fact]
    public async Task The_cost_summary_is_the_price_the_quotation_will_carry()
    {
        var j = await JourneyHarness.CreateAsync();

        var cost = (await j.Journey.CostAsync(j.Customer.Id, 2000m, 3, default)).Value!;
        var app = await j.SubmitAsync();
        Assert.Equal(ApplicationStatus.Approved, app.Status);
        var quote = (await j.Web.RequestQuotationAsync(j.Customer.Id, app.Id, default)).Value!;

        Assert.True(cost.IsFirstLoanOfYear);
        Assert.Equal(quote.MonthlyRatePercent, cost.MonthlyRatePercent);
        Assert.Equal(quote.InitiationFee, cost.InitiationFee);
        Assert.Equal(quote.TotalCostOfCredit, cost.TotalCostOfCredit);
        Assert.Equal(quote.TotalRepayable, cost.TotalRepayable);
        Assert.Equal(quote.FirstInstalment, cost.FirstInstalment);
        Assert.Equal(3, cost.Schedule.Count);
    }

    [Fact]
    public async Task A_customer_who_has_had_a_loan_this_year_sees_the_lower_later_loan_rate()
    {
        var j = await JourneyHarness.CreateAsync();
        var earlier = new LoanApplication
        {
            ApplicationNumber = "OLD-1", Customer = j.Customer, LoanProductId = j.Db.LoanProducts.First(p => p.IsActive).Id, RequestedAmount = 500m, TermMonths = 1,
            Status = ApplicationStatus.Approved
        };
        j.Db.LoanApplications.Add(earlier);
        j.Db.AffordabilityAssessments.Add(new AffordabilityAssessment { LoanApplication = earlier });
        j.Db.Loans.Add(new Loan
        {
            LoanNumber = "LN-OLD", LoanApplication = earlier, Customer = j.Customer, LoanProductId = earlier.LoanProductId, PrincipalAmount = 500m, TermMonths = 1,
            DisbursementDate = TestDb.Today.AddDays(-1), Status = LoanStatus.Settled
        });
        await j.Db.SaveChangesAsync();

        var cost = (await j.Journey.CostAsync(j.Customer.Id, 2000m, 3, default)).Value!;

        Assert.False(cost.IsFirstLoanOfYear);
        Assert.Equal(3m, cost.MonthlyRatePercent);
    }

    [Fact]
    public async Task The_draft_is_saved_per_step_and_resumed_instead_of_copied()
    {
        var j = await JourneyHarness.CreateAsync();
        var first = await j.Journey.StartAsync(j.Customer.Id, 1500m, 2, null, j.Ctx, default);
        Assert.True(first.Ok, first.Error);
        await j.Journey.SavePersonalAsync(j.Customer.Id, first.Value!.Id, new PersonalInput(EmploymentStatus.Employed, "Acme", "1 Main Road", null, "Durban", "4001"), default);

        var again = await j.Journey.StartAsync(j.Customer.Id, 1800m, 3, null, j.Ctx, default);
        var current = await j.Journey.CurrentDraftAsync(j.Customer.Id, default);
        var view = (await j.Journey.DraftViewAsync(j.Customer.Id, first.Value.Id, default)).Value!;

        Assert.Equal(first.Value.Id, again.Value!.Id);
        Assert.Equal(first.Value.Id, current!.Id);
        Assert.Equal(1, await j.Apps.CountAsync());
        Assert.Equal(1800m, view.Amount);
        Assert.Equal("1 Main Road", view.Personal.AddressLine1);
        Assert.Equal(2, view.LastStep);
        Assert.Equal(ApplicationChannel.Website, current.Channel);
        Assert.Contains(view.Missing, m => m.Step == 3);
        Assert.Contains(view.Missing, m => m.Step == 4);
        Assert.Contains(view.Missing, m => m.Step == 5);
    }

    [Fact]
    public async Task The_personal_step_checks_each_answer()
    {
        var j = await JourneyHarness.CreateAsync();
        var id = (await j.Journey.StartAsync(j.Customer.Id, 1500m, 2, null, j.Ctx, default)).Value!.Id;

        Task<ServiceResult<LoanApplication>> Save(string? line, string? city, string? code, string? employer = "Acme") =>
            j.Journey.SavePersonalAsync(j.Customer.Id, id, new PersonalInput(EmploymentStatus.Employed, employer, line, null, city, code), default);

        Assert.Equal(422, (await Save("", "Durban", "4001")).Status);
        Assert.Equal(422, (await Save("1 Main", "", "4001")).Status);
        Assert.Equal(422, (await Save("1 Main", "Durban", "40")).Status);
        Assert.Equal(422, (await Save("1 Main", "Durban", "4001", "")).Status);
        Assert.True((await Save("1 Main", "Durban", "4001")).Ok);
    }

    [Fact]
    public async Task The_finance_step_checks_the_amounts()
    {
        var j = await JourneyHarness.CreateAsync();
        var id = (await j.Journey.StartAsync(j.Customer.Id, 1500m, 2, null, j.Ctx, default)).Value!.Id;

        Task<ServiceResult<LoanApplication>> Save(decimal gross, decimal deductions, decimal[]? periods = null) =>
            j.Journey.SaveFinancesAsync(j.Customer.Id, id, new FinancesInput(IncomeType.Salaried, gross, periods, deductions, 3000m, 0m, false, false, null, null), default);

        Assert.Equal(422, (await Save(0m, 0m)).Status);
        Assert.Equal(422, (await Save(5000m, 6000m)).Status);
        Assert.Equal(422, (await Save(5000m, 500m, [4000m, 5000m])).Status);
        Assert.True((await Save(5000m, 500m, [4000m, 5000m, 6000m])).Ok);
    }

    [Fact]
    public async Task The_declarations_start_empty_and_are_stored_with_their_version_and_time()
    {
        var j = await JourneyHarness.CreateAsync();
        var id = (await j.Journey.StartAsync(j.Customer.Id, 1500m, 2, null, j.Ctx, default)).Value!.Id;
        var empty = (await j.Journey.DraftViewAsync(j.Customer.Id, id, default)).Value!;
        Assert.Null(empty.Declarations.Adult);
        Assert.Null(empty.Declarations.CourtOrder);
        Assert.Null(empty.Declarations.DebtReview);
        Assert.False(empty.Declarations.TruthConfirmed);

        Task<ServiceResult<LoanApplication>> Save(bool? adult, bool? court, bool? review, bool truth) =>
            j.Journey.SaveDeclarationsAsync(j.Customer.Id, id, new DeclarationsInput(adult, court, review, truth), default);

        Assert.Equal(422, (await Save(null, false, false, true)).Status);
        Assert.Equal(422, (await Save(true, null, false, true)).Status);
        Assert.Equal(422, (await Save(true, false, null, true)).Status);
        Assert.Equal(422, (await Save(false, false, false, true)).Status);
        Assert.Equal(422, (await Save(true, false, false, false)).Status);

        var saved = await Save(true, false, false, true);
        Assert.True(saved.Ok, saved.Error);
        var app = await j.Apps.SingleAsync();
        Assert.Equal(JourneyWording.DeclarationVersion, app.DeclarationVersion);
        Assert.NotNull(app.DeclarationsAt);
        Assert.NotNull(app.TruthConfirmedAt);
        Assert.True(app.DeclaredAdultCapacity);
        Assert.False(app.DeclaredCourtOrder);
    }

    [Fact]
    public async Task An_application_cannot_be_sent_until_mobile_and_email_are_verified()
    {
        var j = await JourneyHarness.CreateAsync(verified: false);
        var app = await j.FillAsync();

        var result = await j.Journey.SubmitAsync(j.Customer.Id, app.Id, "k", j.Ctx, default);

        Assert.False(result.Ok);
        Assert.Equal(422, result.Status);
        Assert.Contains("Verify your cell phone number", result.Error);
        Assert.Contains("Verify your email address", result.Error);
        Assert.Equal(ApplicationStatus.Draft, (await j.Apps.SingleAsync()).Status);
    }

    [Fact]
    public async Task An_application_without_income_evidence_cannot_be_sent()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.FillAsync(upload: false);

        var result = await j.Journey.SubmitAsync(j.Customer.Id, app.Id, "k", j.Ctx, default);

        Assert.Equal(422, result.Status);
        Assert.Contains("proof of your income", result.Error);
    }

    [Fact]
    public async Task A_sent_application_keeps_the_channel_address_device_and_times()
    {
        var j = await JourneyHarness.CreateAsync();

        var app = await j.SubmitAsync();

        var stored = await j.Apps.SingleAsync();
        Assert.Equal(ApplicationChannel.Website, stored.Channel);
        Assert.Equal("10.0.0.7", stored.IpAddress);
        Assert.Equal("TestBrowser/1.0", stored.UserAgent);
        Assert.NotNull(stored.SubmittedAt);
        Assert.NotNull(stored.LastSavedAt);
        Assert.Equal("k1", stored.SubmissionKey);
        Assert.Equal(JourneyWording.DeclarationVersion, stored.DeclarationVersion);
        Assert.Equal(ApplicationStatus.Approved, app.Status);
        Assert.NotEmpty(j.Db.DocumentUploadAttempts);
    }

    [Fact]
    public async Task Sending_the_same_request_twice_changes_nothing_and_a_double_submit_is_refused()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync("same-key");
        var decisions = await j.Db.DecisionRecords.CountAsync();

        var replay = await j.Journey.SubmitAsync(j.Customer.Id, app.Id, "same-key", j.Ctx, default);
        var other = await j.Journey.SubmitAsync(j.Customer.Id, app.Id, "another-key", j.Ctx, default);
        var none = await j.Journey.SubmitAsync(j.Customer.Id, app.Id, null, j.Ctx, default);

        Assert.True(replay.Ok);
        Assert.Equal(decisions, await j.Db.DecisionRecords.CountAsync());
        Assert.Equal(1, await j.Db.AffordabilityAssessments.CountAsync(a => a.LoanApplicationId == app.Id));
        Assert.Equal(409, other.Status);
        Assert.Contains("already been sent", other.Error);
        Assert.Equal(409, none.Status);
    }

    [Fact]
    public async Task One_open_application_at_a_time_by_default_and_the_cap_is_a_parameter()
    {
        var j = await JourneyHarness.CreateAsync();
        await j.SubmitAsync("a");

        var second = await j.Journey.StartAsync(j.Customer.Id, 1000m, 2, null, j.Ctx, default);
        Assert.Equal(409, second.Status);
        Assert.Contains("already have an application in progress", second.Error);

        await j.SetParameterAsync(ParameterKeys.JourneyMaxOpenApplications, "2");
        var allowed = await j.Journey.StartAsync(j.Customer.Id, 1000m, 2, null, j.Ctx, default);
        Assert.True(allowed.Ok, allowed.Error);
        Assert.Equal(2, await j.Apps.CountAsync());
    }

    [Fact]
    public async Task A_draft_that_is_abandoned_never_creates_a_fee_a_quotation_or_a_loan()
    {
        var j = await JourneyHarness.CreateAsync();

        var draft = await j.FillAsync();
        var view = (await j.Journey.DraftViewAsync(j.Customer.Id, draft.Id, default)).Value!;

        Assert.Empty(view.Missing);
        Assert.Equal(ApplicationStatus.Draft, (await j.Apps.SingleAsync()).Status);
        Assert.Empty(j.Db.Quotations);
        Assert.Empty(j.Db.Loans);
        Assert.Empty(j.Db.CreditAgreements);
        Assert.Empty(j.Db.RepaymentSchedules);
        Assert.Empty(j.Db.DecisionRecords);
        Assert.Empty(j.Db.AffordabilityAssessments);
    }

    [Fact]
    public async Task After_a_decline_the_applicant_waits_and_a_staff_waiver_lifts_the_wait_once()
    {
        var j = await JourneyHarness.CreateAsync();
        var declined = await j.SubmitAsync("d", debtReview: true);
        Assert.Equal(ApplicationStatus.Declined, declined.Status);

        var blocked = await j.Journey.StartAsync(j.Customer.Id, 1000m, 2, null, j.Ctx, default);
        Assert.Equal(409, blocked.Status);
        Assert.Contains("apply again from", blocked.Error);

        var weak = await j.Journey.WaiveReapplicationAsync(j.Customer.Id, "short", default);
        Assert.Equal(422, weak.Status);
        var waiver = await j.Journey.WaiveReapplicationAsync(j.Customer.Id, "Debt review was cleared; Form 19 on file.", default);
        Assert.True(waiver.Ok, waiver.Error);
        Assert.Equal(409, (await j.Journey.WaiveReapplicationAsync(j.Customer.Id, "A second waiver for the same person.", default)).Status);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "ReapplicationWaiver.Granted");

        var allowed = await j.Journey.StartAsync(j.Customer.Id, 1000m, 2, null, j.Ctx, default);
        Assert.True(allowed.Ok, allowed.Error);
        var used = await j.Db.ReapplicationWaivers.SingleAsync();
        Assert.NotNull(used.UsedAt);
        Assert.Equal(allowed.Value!.Id, used.UsedApplicationId);
    }

    [Fact]
    public async Task The_waiting_period_is_a_parameter()
    {
        var j = await JourneyHarness.CreateAsync();
        await j.SubmitAsync("d", debtReview: true);
        await j.SetParameterAsync(ParameterKeys.JourneyReapplyWaitDays, "0");

        var allowed = await j.Journey.StartAsync(j.Customer.Id, 1000m, 2, null, j.Ctx, default);

        Assert.True(allowed.Ok, allowed.Error);
    }

    [Fact]
    public async Task A_waiver_needs_a_customer_that_exists()
    {
        var j = await JourneyHarness.CreateAsync();

        Assert.Equal(404, (await j.Journey.WaiveReapplicationAsync(9999, "A long enough reason here.", default)).Status);
    }
}

public class CrossCustomerTests
{
    [Fact]
    public async Task Another_customer_cannot_see_save_send_withdraw_or_ask_about_the_application()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.FillAsync();
        var other = await j.C.RegisterAsync("other@example.com", "083 765 4321", ConsumerHarness.MakeId("850505", 4321));
        var otherId = other.CustomerId!.Value;

        Assert.Equal(404, (await j.Journey.DraftViewAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Journey.StatusAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Journey.SaveAmountAsync(otherId, app.Id, 1000m, 2, null, j.Ctx, default)).Status);
        Assert.Equal(404, (await j.Journey.SavePersonalAsync(otherId, app.Id, new PersonalInput(EmploymentStatus.Employed, "X", "1 A", null, "B", "4001"), default)).Status);
        Assert.Equal(404, (await j.Journey.SaveFinancesAsync(otherId, app.Id, new FinancesInput(IncomeType.Salaried, 1000m, null, 0m, 0m, null, false, false, null, null), default)).Status);
        Assert.Equal(404, (await j.Journey.SaveDeclarationsAsync(otherId, app.Id, new DeclarationsInput(true, false, false, true), default)).Status);
        Assert.Equal(404, (await j.Journey.SubmitAsync(otherId, app.Id, "k", j.Ctx, default)).Status);
        Assert.Equal(404, (await j.Journey.WithdrawAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Journey.RequestReasonsAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Journey.RecordOutcomeViewAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Journey.RespondToOfferAsync(otherId, app.Id, true, default)).Status);
        Assert.Equal(404, (await j.Web.QuotationAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Web.RequestQuotationAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Web.MarkQuotationOpenedAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Web.AcceptQuotationAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Web.InsuranceScreenAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Web.ChooseInsuranceAsync(otherId, app.Id, new InsuranceInput(InsuranceChoiceKind.Declined, null, null, null, null, null, false), default)).Status);
        Assert.Equal(404, (await j.Web.MarketingScreenAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Web.SaveMarketingAsync(otherId, app.Id, false, false, false, false, default)).Status);
        Assert.Equal(404, (await j.Web.AgreementScreenAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Web.MarkAgreementViewedAsync(otherId, app.Id, 9, default)).Status);
        Assert.Equal(404, (await j.Web.QuotationDownloadAsync(otherId, app.Id, default)).Status);
        Assert.Equal(404, (await j.Web.AgreementDownloadAsync(otherId, app.Id, default)).Status);
        Assert.Equal(ApplicationStatus.Draft, (await j.Apps.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task The_old_application_form_endpoints_are_closed_to_applicants_but_open_to_staff()
    {
        var j = await JourneyHarness.CreateAsync();
        var gate = new LendingGate(j.Db, j.Parameters);
        var applicant = new LoanApplicationsController(j.Db, j.Who, new FakeAccess(false, j.Customer.Id), gate, j.H.Origination).WithContext();
        var request = new LoanApplicationRequest
        {
            CustomerId = j.Customer.Id, LoanProductId = j.Db.LoanProducts.First(p => p.IsActive).Id, RequestedAmount = 1000m, TermMonths = 2
        };

        Assert.Equal(409, (await applicant.Create(request, default)).Result.Status());
        Assert.Equal(409, (await applicant.Update(1, request, default)).Result.Status());
        Assert.Equal(409, (await applicant.Submit(1, default)).Result.Status());
        Assert.Empty(j.Apps);
    }
}

public class JourneyModelTests
{
    [Fact]
    public void The_sql_server_model_builds_with_the_new_tables_and_a_varbinary_content_column()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer("Server=(local);Database=never_opened;Trusted_Connection=True").Options;
        using var db = new AppDbContext(options, new TestUser());

        var types = db.Model.GetEntityTypes().Select(t => t.ClrType).ToHashSet();

        foreach (var type in new[]
        {
            typeof(CustomerDocumentContent), typeof(DocumentUploadAttempt), typeof(ReapplicationWaiver), typeof(OutcomeView), typeof(LowerAmountOffer),
            typeof(InsuranceChoice), typeof(JourneyStepRecord)
        })
            Assert.Contains(type, types);
        Assert.Equal("varbinary(max)", db.Model.FindEntityType(typeof(CustomerDocumentContent))!.FindProperty(nameof(CustomerDocumentContent.Content))!.GetColumnType());
        Assert.NotNull(db.Model.FindEntityType(typeof(LoanApplication))!.FindProperty(nameof(LoanApplication.IpAddress)));
        Assert.NotNull(db.Model.FindEntityType(typeof(Quotation))!.FindProperty(nameof(Quotation.ConsumerAcceptedAt)));
    }

    [Fact]
    public void The_new_parameters_exist_once_with_the_defaults_the_brief_asks_for()
    {
        var all = DataSeeder.Parameters().ToList();

        Assert.Equal("1", all.Single(p => p.Key == ParameterKeys.JourneyMaxOpenApplications).Value);
        Assert.Equal("30", all.Single(p => p.Key == ParameterKeys.JourneyReapplyWaitDays).Value);
        Assert.Equal("4", all.Single(p => p.Key == ParameterKeys.PolicyComprehensionQuestionCount).Value);
        Assert.Equal(all.Count, all.Select(p => p.Key).Distinct().Count());
    }
}