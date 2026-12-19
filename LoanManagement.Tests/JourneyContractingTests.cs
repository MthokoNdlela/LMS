using System.Reflection;
using System.Text;
using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

public static class WebFlow
{
    public static async Task PassUnderstandingAsync(JourneyHarness j, LoanApplication app)
    {
        var check = await j.H.Contracting.StartUnderstandingAsync(app, default);
        Assert.True(check.Ok, check.Error);
        var graded = await j.H.Contracting.SubmitAnswersAsync(app, OriginationHarness.CorrectAnswers(check.Value!), default);
        Assert.True(graded.Value!.Passed);
    }

    // Every screen before the agreement, in order, then the agreement itself, opened in full.
    public static async Task<CreditAgreement> ReadyToSignAsync(JourneyHarness j, LoanApplication app, InsuranceInput? insurance = null)
    {
        await j.QuotedAndAcceptedAsync(app, insurance);
        await PassUnderstandingAsync(j, app);
        Assert.True((await j.Web.SaveMarketingAsync(j.Customer.Id, app.Id, false, false, false, false, default)).Ok);
        j.Customer.Section129Delivery = Section129Delivery.RegisteredMail;
        await j.Db.SaveChangesAsync();

        var created = await j.H.Contracting.CreateAgreementAsync(app, default);
        Assert.True(created.Ok, created.Error);
        var screen = await j.Web.AgreementScreenAsync(j.Customer.Id, app.Id, default);
        Assert.True(screen.Ok, screen.Error);
        Assert.True((await j.Web.MarkAgreementViewedAsync(j.Customer.Id, app.Id, screen.Value!.Sections.Count, default)).Ok);
        return created.Value!;
    }
}

public class QuotationScreenTests
{
    private static async Task<(JourneyHarness J, LoanApplication App, Quotation Quote)> QuotedAsync()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();
        var quote = (await j.Web.RequestQuotationAsync(j.Customer.Id, app.Id, default)).Value!;
        return (j, app, quote);
    }

    [Fact]
    public async Task The_quotation_shows_the_summary_number_expiry_five_business_days_ahead_and_proof_of_delivery()
    {
        var (j, _, quote) = await QuotedAsync();
        var app = quote.LoanApplication;

        var screen = (await j.Web.QuotationAsync(j.Customer.Id, app.Id, default)).Value!;

        Assert.Equal(quote.QuotationNumber, screen.QuotationNumber);
        Assert.Equal(2000m, screen.Principal);
        Assert.Equal(3, screen.TermMonths);
        Assert.Equal(5m, screen.MonthlyRatePercent);
        Assert.Equal(quote.TotalRepayable, screen.TotalRepayable);
        Assert.Equal(quote.TotalCostOfCredit, screen.TotalCostOfCredit);
        Assert.Equal(3, screen.Schedule.Count);
        Assert.Equal(await new BusinessDays(j.Db).AddAsync(TestDb.Today, 5, default), screen.ExpiresOn);
        Assert.Equal(screen.ExpiresOn.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), screen.ExpiresAtUtc);
        Assert.False(screen.Expired);
        Assert.Contains("PRE-AGREEMENT STATEMENT AND QUOTATION", screen.DocumentText);
        Assert.NotNull(screen.DeliveredAt);
        Assert.Equal(j.Customer.PreferredDelivery, screen.DeliveredVia);
        Assert.Contains(j.Db.DeliveryRecords, d => d.DocumentType == "Quotation" && d.DocumentId == quote.Id);
    }

    [Fact]
    public async Task A_downloadable_print_friendly_copy_is_given_and_logged()
    {
        var (j, app, quote) = await QuotedAsync();

        var download = await j.Web.QuotationDownloadAsync(j.Customer.Id, app.Id, default);

        Assert.True(download.Ok);
        Assert.Equal($"{quote.QuotationNumber}.html", download.Value.FileName);
        Assert.StartsWith("<!DOCTYPE html>", download.Value.Html);
        Assert.Contains(quote.QuotationNumber, download.Value.Html);
        Assert.Contains(quote.DocumentHash, download.Value.Html);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "Quotation.Viewed" && a.EntityId == quote.Id);
    }

    [Fact]
    public async Task The_price_shown_is_always_the_locked_quotation_even_if_the_product_price_changes()
    {
        var (j, app, quote) = await QuotedAsync();
        var before = (await j.Web.QuotationAsync(j.Customer.Id, app.Id, default)).Value!;

        j.H.Product.FirstLoanMonthlyRatePercent = 20m;
        j.H.Product.MonthlyServiceFee = 55m;
        await j.Db.SaveChangesAsync();
        var after = (await j.Web.QuotationAsync(j.Customer.Id, app.Id, default)).Value!;

        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.MonthlyRatePercent, after.MonthlyRatePercent);
        Assert.Equal(before.ServiceFeePerMonth, after.ServiceFeePerMonth);
        Assert.Equal(before.TotalRepayable, after.TotalRepayable);
        Assert.Equal(before.FirstInstalment, after.FirstInstalment);
        Assert.True(before.Schedule.SequenceEqual(after.Schedule));

        // Asking again does not replace a price that is still locked.
        var again = await j.Web.RequestQuotationAsync(j.Customer.Id, app.Id, default);
        Assert.Equal(409, again.Status);
        var viaService = await j.H.Contracting.CreateQuotationAsync(app, InsuranceCover.None, default);
        Assert.Equal(quote.Id, viaService.Value!.Id);
        Assert.Equal(1, await j.Db.Quotations.CountAsync());
    }

    [Fact]
    public async Task A_quotation_whose_price_was_tampered_with_is_not_shown_or_accepted()
    {
        var (j, app, quote) = await QuotedAsync();
        await j.Web.MarkQuotationOpenedAsync(j.Customer.Id, app.Id, default);
        await j.Web.MarkQuotationViewedAsync(j.Customer.Id, app.Id, default);

        quote.TotalRepayable += 50m;
        await j.Db.SaveChangesAsync();

        var shown = await j.Web.QuotationAsync(j.Customer.Id, app.Id, default);
        var accepted = await j.Web.AcceptQuotationAsync(j.Customer.Id, app.Id, default);
        Assert.Equal(409, shown.Status);
        Assert.False(accepted.Ok);
        Assert.Null(quote.ConsumerAcceptedAt);
    }

    [Fact]
    public async Task Opened_viewed_in_full_and_accepted_are_recorded_in_order()
    {
        var (j, app, quote) = await QuotedAsync();

        Assert.Equal(422, (await j.Web.MarkQuotationViewedAsync(j.Customer.Id, app.Id, default)).Status);
        Assert.Equal(422, (await j.Web.AcceptQuotationAsync(j.Customer.Id, app.Id, default)).Status);

        Assert.True((await j.Web.MarkQuotationOpenedAsync(j.Customer.Id, app.Id, default)).Ok);
        Assert.NotNull(quote.OpenedAt);
        Assert.Null(quote.ViewedInFullAt);
        Assert.Equal(422, (await j.Web.AcceptQuotationAsync(j.Customer.Id, app.Id, default)).Status);

        Assert.True((await j.Web.MarkQuotationViewedAsync(j.Customer.Id, app.Id, default)).Ok);
        Assert.NotNull(quote.ViewedInFullAt);
        Assert.True((await j.Web.AcceptQuotationAsync(j.Customer.Id, app.Id, default)).Ok);
        Assert.NotNull(quote.ConsumerAcceptedAt);
        Assert.True(quote.OpenedAt <= quote.ViewedInFullAt && quote.ViewedInFullAt <= quote.ConsumerAcceptedAt);
        foreach (var action in new[] { "Quotation.Opened", "Quotation.ViewedInFull", "Quotation.AcceptedByConsumer" })
            Assert.Contains(j.Db.AuditLogs, a => a.Action == action);
    }

    [Fact]
    public async Task Accepting_the_quotation_does_not_conclude_the_agreement()
    {
        var (j, app, quote) = await QuotedAsync();
        await j.QuotedAndAcceptedAsync(app);

        Assert.NotNull(quote.ConsumerAcceptedAt);
        Assert.Equal(QuotationStatus.Open, quote.Status);
        Assert.Null(quote.AcceptedAt);
        Assert.Empty(j.Db.CreditAgreements);
        Assert.Empty(j.Db.Loans.Where(l => l.CustomerId == j.Customer.Id));
        Assert.Null(app.Loan);
        var status = await j.StatusAsync(app.Id);
        Assert.Equal(ApplicationState.Approved, status.State);
        Assert.True(status.Progress!.QuotationAccepted);
        Assert.Equal("understanding", status.Progress.NextStep);
    }

    [Fact]
    public async Task An_expired_quotation_is_shown_as_expired_and_a_new_one_runs_the_checks_again()
    {
        var (j, app, quote) = await QuotedAsync();
        quote.ExpiresOn = TestDb.Today.AddDays(-1);
        await j.Db.SaveChangesAsync();
        var assessments = await j.Db.AffordabilityAssessments.CountAsync(a => a.LoanApplicationId == app.Id);

        var screen = (await j.Web.QuotationAsync(j.Customer.Id, app.Id, default)).Value!;
        var status = await j.StatusAsync(app.Id);

        Assert.True(screen.Expired);
        Assert.Equal(QuotationStatus.Expired, screen.Status);
        Assert.Equal(ApplicationState.Expired, status.State);
        Assert.False((await j.Web.MarkQuotationViewedAsync(j.Customer.Id, app.Id, default)).Ok);
        Assert.False((await j.Web.AcceptQuotationAsync(j.Customer.Id, app.Id, default)).Ok);

        var renewed = await j.Web.RequestQuotationAsync(j.Customer.Id, app.Id, default);

        Assert.True(renewed.Ok, renewed.Error);
        Assert.NotEqual(quote.Id, renewed.Value!.Id);
        Assert.NotEqual(quote.QuotationNumber, renewed.Value.QuotationNumber);
        Assert.Equal(QuotationStatus.Expired, quote.Status);
        Assert.Equal(assessments + 1, await j.Db.AffordabilityAssessments.CountAsync(a => a.LoanApplicationId == app.Id));
        Assert.Equal(ApplicationState.Approved, (await j.StatusAsync(app.Id)).State);
    }

    [Fact]
    public async Task Quotation_figures_cannot_be_edited_after_issue()
    {
        var (j, _, quote) = await QuotedAsync();

        quote.DocumentText += " extra";
        await Assert.ThrowsAsync<InvalidOperationException>(() => j.Db.SaveChangesAsync());
        j.Db.ChangeTracker.Clear();

        var again = await j.Db.Quotations.FirstAsync();
        again.PriceHash = "0000";
        await Assert.ThrowsAsync<InvalidOperationException>(() => j.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task The_price_hash_covers_every_quoted_figure()
    {
        var (_, _, quote) = await QuotedAsync();
        var original = QuotationPrice.Hash(quote);
        Assert.Equal(original, quote.PriceHash);

        foreach (var change in new Action<Quotation>[]
        {
            q => q.Principal += 1m, q => q.MonthlyRatePercent += 0.5m, q => q.InitiationFee += 1m, q => q.ServiceFeePerMonth += 1m,
            q => q.TotalInterest += 1m, q => q.TotalCostOfCredit += 1m, q => q.TotalRepayable += 1m, q => q.FirstInstalment += 1m,
            q => q.InsurancePremiumPerMonth += 1m, q => q.VatOnFees += 1m, q => q.ScheduleJson += " "
        })
        {
            var copy = new Quotation
            {
                Principal = quote.Principal, TermMonths = quote.TermMonths, MonthlyRatePercent = quote.MonthlyRatePercent, InitiationFee = quote.InitiationFee,
                ServiceFeePerMonth = quote.ServiceFeePerMonth, Insurance = quote.Insurance, InsurancePremiumPerMonth = quote.InsurancePremiumPerMonth,
                VatOnFees = quote.VatOnFees, TotalInterest = quote.TotalInterest, TotalCostOfCredit = quote.TotalCostOfCredit,
                TotalRepayable = quote.TotalRepayable, FirstInstalment = quote.FirstInstalment, ScheduleJson = quote.ScheduleJson
            };
            change(copy);
            Assert.NotEqual(original, QuotationPrice.Hash(copy));
        }
    }
}

public class WebsiteStepEnforcementTests
{
    [Fact]
    public async Task The_agreement_cannot_be_made_until_acceptance_insurance_and_marketing_are_done()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();
        await j.Web.RequestQuotationAsync(j.Customer.Id, app.Id, default);
        await WebFlow.PassUnderstandingAsync(j, app);

        var none = await j.H.Contracting.CreateAgreementAsync(app, default);
        Assert.Equal(422, none.Status);
        Assert.Contains("Accept the quotation.", none.Error);
        Assert.Contains("Choose your insurance option.", none.Error);
        Assert.Contains("Choose your marketing options.", none.Error);

        await j.Web.MarkQuotationOpenedAsync(j.Customer.Id, app.Id, default);
        await j.Web.MarkQuotationViewedAsync(j.Customer.Id, app.Id, default);
        await j.Web.AcceptQuotationAsync(j.Customer.Id, app.Id, default);
        var noInsurance = await j.H.Contracting.CreateAgreementAsync(app, default);
        Assert.DoesNotContain("Accept the quotation.", noInsurance.Error);
        Assert.Contains("insurance option", noInsurance.Error);
        Assert.Contains("marketing options", noInsurance.Error);

        await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, new InsuranceInput(InsuranceChoiceKind.Declined, null, null, null, null, null, false), default);
        var noMarketing = await j.H.Contracting.CreateAgreementAsync(app, default);
        Assert.DoesNotContain("insurance option", noMarketing.Error);
        Assert.Contains("marketing options", noMarketing.Error);

        await j.Web.SaveMarketingAsync(j.Customer.Id, app.Id, false, false, false, false, default);
        var done = await j.H.Contracting.CreateAgreementAsync(app, default);
        Assert.True(done.Ok, done.Error);
        Assert.Equal(1, await j.Db.CreditAgreements.CountAsync());
    }

    [Fact]
    public async Task The_understanding_step_cannot_be_skipped_even_when_everything_else_is_done()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();
        await j.QuotedAndAcceptedAsync(app);
        await j.Web.SaveMarketingAsync(j.Customer.Id, app.Id, false, false, false, false, default);

        var result = await j.H.Contracting.CreateAgreementAsync(app, default);

        Assert.False(result.Ok);
        Assert.Contains("understanding step", result.Error);
    }

    [Fact]
    public async Task An_applicant_who_calls_the_agreement_endpoint_directly_cannot_skip_a_screen()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();
        await j.Web.RequestQuotationAsync(j.Customer.Id, app.Id, default);
        await WebFlow.PassUnderstandingAsync(j, app);
        var controller = new ContractingController(j.Db, new FakeAccess(false, j.Customer.Id), j.H.Contracting).WithContext();

        var result = await controller.CreateAgreement(app.Id, default);

        Assert.Equal(422, result.Result.Status());
        Assert.Empty(j.Db.CreditAgreements);
    }

    [Fact]
    public async Task Choosing_a_different_insurance_option_after_the_agreement_screens_needs_a_new_choice_on_the_new_quotation()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();
        await j.QuotedAndAcceptedAsync(app);

        var lender = await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, new InsuranceInput(InsuranceChoiceKind.LenderPolicy, InsuranceCover.Life, null, null, null, null, false), default);
        await WebFlow.PassUnderstandingAsync(j, app);

        Assert.True(lender.Value!.NewQuotationIssued);
        var newest = await j.Db.Quotations.SingleAsync(q => q.Status == QuotationStatus.Open);
        Assert.Null(newest.ConsumerAcceptedAt);
        Assert.Contains("Accept the quotation.", (await j.H.Contracting.CreateAgreementAsync(app, default)).Error);
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(4, 4)]
    [InlineData(5, 5)]
    [InlineData(9, 5)]
    [InlineData(1, 3)]
    public async Task The_number_of_understanding_questions_is_a_parameter_between_three_and_five(int configured, int expected)
    {
        var j = await JourneyHarness.CreateAsync();
        await j.SetParameterAsync(ParameterKeys.PolicyComprehensionQuestionCount, configured.ToString());
        var app = await j.SubmitAsync();
        await j.Web.RequestQuotationAsync(j.Customer.Id, app.Id, default);

        var check = (await j.H.Contracting.StartUnderstandingAsync(app, default)).Value!;

        Assert.Equal(expected, check.QuestionCount);
        Assert.Equal(expected, Contracting.QuestionsFor(check).Count);
        var quote = await j.Db.Quotations.SingleAsync();
        Assert.Contains($"R{quote.FirstInstalment:0.00}", check.QuestionsJson);
        Assert.Contains($"R{quote.TotalRepayable:0.00}", check.QuestionsJson);
    }

    [Fact]
    public async Task A_failed_understanding_check_goes_to_the_staff_queue_with_answers_and_time_recorded()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();
        await j.QuotedAndAcceptedAsync(app);
        var check = (await j.H.Contracting.StartUnderstandingAsync(app, default)).Value!;

        var graded = await j.H.Contracting.SubmitAnswersAsync(app, Enumerable.Repeat(-1, check.QuestionCount).ToArray(), default);

        Assert.False(graded.Value!.Passed);
        Assert.Equal(0, graded.Value.CorrectCount);
        Assert.NotNull(graded.Value.AnswersJson);
        Assert.NotNull(graded.Value.TimeTakenSeconds);
        Assert.Equal(ApplicationStatus.UnderReview, app.Status);
        var queue = await j.Web.UnderstandingQueueAsync(default);
        var item = Assert.Single(queue, q => q.ApplicationId == app.Id);
        Assert.Equal(app.ApplicationNumber, item.ApplicationNumber);
        Assert.Equal(ApplicationState.Referred, (await j.StatusAsync(app.Id)).State);
        Assert.False((await j.H.Contracting.CreateAgreementAsync(app, default)).Ok);
    }

    [Fact]
    public async Task The_staff_endpoints_need_staff_roles_and_the_journey_is_for_applicants_only()
    {
        Assert.Equal(Roles.Applicant, typeof(JourneyController).GetCustomAttributes<AuthorizeAttribute>(false).Single().Roles);
        Assert.Equal(Roles.Credit, typeof(JourneyStaffController).GetMethod(nameof(JourneyStaffController.Waive))!.GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        Assert.Equal(Roles.Staff, typeof(JourneyStaffController).GetMethod(nameof(JourneyStaffController.UnderstandingQueue))!.GetCustomAttribute<AuthorizeAttribute>()!.Roles);
        await Task.CompletedTask;
    }
}

public class InsuranceAndMarketingTests
{
    private static async Task<(JourneyHarness J, LoanApplication App, Quotation Quote)> QuotedAsync()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();
        var quote = (await j.Web.RequestQuotationAsync(j.Customer.Id, app.Id, default)).Value!;
        return (j, app, quote);
    }

    private static InsuranceInput Pick(InsuranceChoiceKind? kind, InsuranceCover? cover = null) => new(kind, cover, null, null, null, null, false);

    [Fact]
    public async Task The_insurance_screen_shows_form_21_with_premium_and_commission_and_no_choice_made()
    {
        var (j, app, quote) = await QuotedAsync();
        await j.SetParameterAsync(ParameterKeys.InsuranceLenderCommissionPercent, "10");

        var screen = (await j.Web.InsuranceScreenAsync(j.Customer.Id, app.Id, default)).Value!;

        Assert.Null(screen.Current);
        Assert.True(screen.LenderPolicyOffered);
        Assert.Equal(2, screen.LenderOptions.Count);
        var life = screen.LenderOptions.Single(o => o.Cover == InsuranceCover.Life);
        Assert.True(life.PremiumPerMonth > 0m);
        Assert.Equal(PricingEngine.Round(life.PremiumPerMonth * 0.10m), life.CommissionPerMonth);
        Assert.Contains("FORM 21", life.Form21Text);
        Assert.Contains($"{Fmt.R(life.PremiumPerMonth)} a month", life.Form21Text);
        Assert.Contains($"{Fmt.R(life.CommissionPerMonth)} a month", life.Form21Text);
        Assert.Contains("No cover is chosen for you", life.Form21Text);
        Assert.Empty(j.Db.InsuranceChoices);
        Assert.Equal(InsuranceCover.None, quote.Insurance);
    }

    [Fact]
    public async Task No_option_is_chosen_unless_the_consumer_picks_one()
    {
        var (j, app, _) = await QuotedAsync();

        var result = await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Pick(null), default);
        var undefined = await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Pick((InsuranceChoiceKind)99), default);
        var noCover = await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Pick(InsuranceChoiceKind.LenderPolicy), default);

        Assert.Equal(422, result.Status);
        Assert.Equal(422, undefined.Status);
        Assert.Equal(422, noCover.Status);
        Assert.Empty(j.Db.InsuranceChoices);
    }

    [Fact]
    public async Task Declining_cover_is_stored_with_form_21_and_leaves_the_quotation_alone()
    {
        var (j, app, quote) = await QuotedAsync();

        var result = await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Pick(InsuranceChoiceKind.Declined), default);

        Assert.True(result.Ok, result.Error);
        Assert.False(result.Value!.NewQuotationIssued);
        var choice = await j.Db.InsuranceChoices.SingleAsync();
        Assert.Equal(quote.Id, choice.QuotationId);
        Assert.Equal(InsuranceChoiceKind.Declined, choice.Choice);
        Assert.Equal(InsuranceCover.None, choice.Cover);
        Assert.Contains("FORM 21", choice.Form21Text);
        Assert.Equal(DocumentGenerator.Hash(choice.Form21Text), choice.Form21Hash);
        Assert.Equal(JourneyWording.InsuranceVersion, choice.WordingVersion);
        Assert.Null(choice.Form22Text);
        Assert.Equal(1, await j.Db.Quotations.CountAsync());
    }

    [Fact]
    public async Task Choosing_the_lenders_policy_issues_a_new_quotation_that_shows_the_premium()
    {
        var (j, app, first) = await QuotedAsync();
        var premium = (await j.Web.InsuranceScreenAsync(j.Customer.Id, app.Id, default)).Value!.LenderOptions.Single(o => o.Cover == InsuranceCover.Life).PremiumPerMonth;

        var result = await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Pick(InsuranceChoiceKind.LenderPolicy, InsuranceCover.Life), default);

        Assert.True(result.Value!.NewQuotationIssued);
        Assert.NotEqual(first.Id, result.Value.QuotationId);
        Assert.Equal(QuotationStatus.Superseded, first.Status);
        var second = await j.Db.Quotations.SingleAsync(q => q.Id == result.Value.QuotationId);
        Assert.Equal(InsuranceCover.Life, second.Insurance);
        Assert.Equal(premium, second.InsurancePremiumPerMonth);
        Assert.True(second.TotalRepayable > first.TotalRepayable);
        Assert.Contains("Credit life insurance", second.DocumentText);
        var choice = await j.Db.InsuranceChoices.SingleAsync();
        Assert.Equal(second.Id, choice.QuotationId);
        Assert.Equal(premium, choice.PremiumPerMonth);

        // Changing their mind brings back a quotation without cover.
        var declined = await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Pick(InsuranceChoiceKind.Declined), default);
        Assert.True(declined.Value!.NewQuotationIssued);
        Assert.Equal(InsuranceCover.None, (await j.Db.Quotations.SingleAsync(q => q.Id == declined.Value.QuotationId)).Insurance);
    }

    [Fact]
    public async Task The_lenders_policy_is_not_offered_when_the_product_has_no_credit_life()
    {
        var (j, app, _) = await QuotedAsync();
        j.H.Product.CreditLifeOffered = false;
        await j.Db.SaveChangesAsync();

        var screen = (await j.Web.InsuranceScreenAsync(j.Customer.Id, app.Id, default)).Value!;
        var chosen = await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Pick(InsuranceChoiceKind.LenderPolicy, InsuranceCover.Life), default);

        Assert.False(screen.LenderPolicyOffered);
        Assert.Empty(screen.LenderOptions);
        Assert.Equal(422, chosen.Status);
        Assert.True((await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Pick(InsuranceChoiceKind.Declined), default)).Ok);
    }

    [Fact]
    public async Task An_own_policy_needs_its_details_and_produces_forms_22_and_23()
    {
        var (j, app, quote) = await QuotedAsync();
        InsuranceInput Own(string? insurer = "Old Mutual", string? number = "P-12345", decimal? cover = 2500m, decimal? premium = 45m, bool confirmed = true) =>
            new(InsuranceChoiceKind.OwnPolicy, null, insurer, number, cover, premium, confirmed);

        Assert.Equal(422, (await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Own(insurer: ""), default)).Status);
        Assert.Equal(422, (await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Own(number: " "), default)).Status);
        Assert.Equal(422, (await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Own(cover: 1500m), default)).Status);
        Assert.Equal(422, (await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Own(premium: null), default)).Status);
        Assert.Equal(422, (await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Own(confirmed: false), default)).Status);
        Assert.Empty(j.Db.InsuranceChoices);

        var ok = await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Own(), default);

        Assert.True(ok.Ok, ok.Error);
        Assert.False(ok.Value!.NewQuotationIssued);
        var choice = await j.Db.InsuranceChoices.SingleAsync();
        Assert.Equal(InsuranceChoiceKind.OwnPolicy, choice.Choice);
        Assert.Contains("FORM 22", choice.Form22Text);
        Assert.Contains("Old Mutual", choice.Form22Text);
        Assert.Contains("P-12345", choice.Form22Text);
        Assert.Contains("R2500.00", choice.Form22Text);
        Assert.Contains("FORM 23", choice.Form23Text);
        Assert.Contains("P-12345", choice.Form23Text);
        Assert.Equal(DocumentGenerator.Hash(choice.Form22Text + "\n" + choice.Form23Text), choice.FormsHash);
        Assert.Equal(InsuranceCover.None, quote.Insurance);
        var screen = (await j.Web.InsuranceScreenAsync(j.Customer.Id, app.Id, default)).Value!;
        Assert.Equal(InsuranceChoiceKind.OwnPolicy, screen.Current!.Choice);
    }

    [Fact]
    public async Task The_marketing_screen_starts_unticked_and_the_choices_go_to_the_register_with_the_wording_version()
    {
        var (j, app, _) = await QuotedAsync();

        var screen = (await j.Web.MarketingScreenAsync(j.Customer.Id, app.Id, default)).Value!;
        Assert.False(screen.Completed);
        Assert.False(screen.Telemarketing || screen.ListSharing || screen.MassMessages || screen.LimitIncreases);
        Assert.Equal(4, screen.Options.Count);
        Assert.Empty(j.Db.MarketingPreferences);

        var saved = await j.Web.SaveMarketingAsync(j.Customer.Id, app.Id, true, false, true, false, default);

        Assert.True(saved.Ok, saved.Error);
        Assert.True(saved.Value!.Completed);
        var pref = await j.Db.MarketingPreferences.SingleAsync();
        Assert.Equal(j.Customer.Id, pref.CustomerId);
        Assert.True(pref.OptOutTelemarketing);
        Assert.False(pref.OptOutListSharing);
        Assert.True(pref.OptOutMassMessages);
        Assert.False(pref.DeclineLimitIncreases);
        Assert.Equal("v1", pref.TextVersion);
        Assert.Equal("Website", pref.Channel);
        var step = await j.Db.JourneyStepRecords.SingleAsync();
        Assert.Equal(JourneyStep.Marketing, step.Step);
        Assert.Equal(app.Id, step.LoanApplicationId);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "Journey.MarketingCompleted");
    }

    [Fact]
    public async Task The_marketing_wording_version_is_recorded_from_the_parameter()
    {
        var (j, app, _) = await QuotedAsync();
        await j.SetParameterAsync(ParameterKeys.MarketingTextVersion, "v7");

        await j.Web.SaveMarketingAsync(j.Customer.Id, app.Id, false, false, false, false, default);

        Assert.Equal("v7", (await j.Db.MarketingPreferences.SingleAsync()).TextVersion);
    }

    [Fact]
    public async Task A_marketing_record_and_a_step_record_cannot_be_changed()
    {
        var (j, app, _) = await QuotedAsync();
        await j.Web.SaveMarketingAsync(j.Customer.Id, app.Id, false, false, false, false, default);
        await j.Web.ChooseInsuranceAsync(j.Customer.Id, app.Id, Pick(InsuranceChoiceKind.Declined), default);

        (await j.Db.JourneyStepRecords.SingleAsync()).Detail = "edited";
        await Assert.ThrowsAsync<InvalidOperationException>(() => j.Db.SaveChangesAsync());
        j.Db.ChangeTracker.Clear();

        (await j.Db.InsuranceChoices.SingleAsync()).Cover = InsuranceCover.Life;
        await Assert.ThrowsAsync<InvalidOperationException>(() => j.Db.SaveChangesAsync());
    }
}

public class AgreementReviewAndSigningTests
{
    private static async Task<(JourneyHarness J, LoanApplication App)> ReadyAsync(bool viewed = true)
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();
        await j.QuotedAndAcceptedAsync(app);
        await WebFlow.PassUnderstandingAsync(j, app);
        await j.Web.SaveMarketingAsync(j.Customer.Id, app.Id, false, false, false, false, default);
        j.Customer.Section129Delivery = Section129Delivery.RegisteredMail;
        await j.Db.SaveChangesAsync();
        Assert.True((await j.H.Contracting.CreateAgreementAsync(app, default)).Ok);
        if (viewed)
        {
            var sections = (await j.Web.AgreementScreenAsync(j.Customer.Id, app.Id, default)).Value!.Sections.Count;
            Assert.True((await j.Web.MarkAgreementViewedAsync(j.Customer.Id, app.Id, sections, default)).Ok);
        }
        return (j, app);
    }

    private static Task<ServiceResult<Loan>> Sign(JourneyHarness j, CreditAgreement agreement, string method = "AdvancedElectronic", string? token = null, int? userId = null) =>
        j.H.Contracting.SignAsync(agreement, new SignRequest(method, null, "browser", "1.2.3.4", false, "Sipho Dlamini", UserId: userId ?? j.User.Id, StepUpToken: token), default);

    [Fact]
    public async Task The_agreement_screen_shows_key_terms_equal_to_the_quotation_above_the_full_text_in_sections()
    {
        var (j, app) = await ReadyAsync(viewed: false);
        var quote = await j.Db.Quotations.SingleAsync(q => q.Status == QuotationStatus.Open);

        var screen = (await j.Web.AgreementScreenAsync(j.Customer.Id, app.Id, default)).Value!;

        Assert.Equal(quote.Principal, screen.KeyTerms.Principal);
        Assert.Equal(quote.MonthlyRatePercent, screen.KeyTerms.MonthlyRatePercent);
        Assert.Equal(quote.InitiationFee, screen.KeyTerms.InitiationFee);
        Assert.Equal(quote.ServiceFeePerMonth, screen.KeyTerms.ServiceFeePerMonth);
        Assert.Equal(quote.FirstInstalment, screen.KeyTerms.FirstInstalment);
        Assert.Equal(quote.TotalRepayable, screen.KeyTerms.TotalRepayable);
        Assert.Equal(quote.TotalCostOfCredit, screen.KeyTerms.TotalCostOfCredit);
        Assert.Equal(quote.QuotationNumber, screen.KeyTerms.QuotationNumber);
        Assert.Contains("CREDIT AGREEMENT", screen.FullText);
        Assert.True(screen.Sections.Count >= 6);
        Assert.Null(screen.ViewedInFullAt);
        Assert.Contains("advanced electronic signature", screen.SignatureNote);
        Assert.Empty(AgreementConsistency.Check(quote, await j.Db.CreditAgreements.SingleAsync()));
    }

    [Fact]
    public async Task Viewed_in_full_is_recorded_on_the_server_only_when_every_section_was_opened()
    {
        var (j, app) = await ReadyAsync(viewed: false);
        var total = (await j.Web.AgreementScreenAsync(j.Customer.Id, app.Id, default)).Value!.Sections.Count;
        var agreement = await j.Db.CreditAgreements.SingleAsync();

        var partial = await j.Web.MarkAgreementViewedAsync(j.Customer.Id, app.Id, total - 1, default);
        Assert.Equal(422, partial.Status);
        Assert.Null(agreement.ViewedInFullAt);

        Assert.True((await j.Web.MarkAgreementViewedAsync(j.Customer.Id, app.Id, total, default)).Ok);
        Assert.NotNull(agreement.ViewedInFullAt);
        Assert.Equal(total, agreement.SectionsViewed);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "CreditAgreement.ViewedInFull");
    }

    [Fact]
    public async Task Signing_is_refused_until_the_whole_agreement_has_been_opened_and_the_code_is_not_used_up()
    {
        var (j, app) = await ReadyAsync(viewed: false);
        var agreement = await j.Db.CreditAgreements.SingleAsync();
        var token = await j.C.StepUpTokenAsync(j.User);

        var refused = await Sign(j, agreement, token: token);
        Assert.Equal(422, refused.Status);
        Assert.Contains("every section", refused.Error);

        var total = (await j.Web.AgreementScreenAsync(j.Customer.Id, app.Id, default)).Value!.Sections.Count;
        await j.Web.MarkAgreementViewedAsync(j.Customer.Id, app.Id, total, default);
        var signed = await Sign(j, agreement, token: token);
        Assert.True(signed.Ok, signed.Error);
    }

    [Fact]
    public async Task A_website_agreement_cannot_be_signed_without_a_valid_one_time_code()
    {
        var (j, _) = await ReadyAsync();
        var agreement = await j.Db.CreditAgreements.SingleAsync();
        var other = await j.C.RegisterAsync("other@example.com", "083 765 4321", ConsumerHarness.MakeId("850505", 4321));
        await j.C.VerifyBothAsync(other);
        var othersToken = await j.C.StepUpTokenAsync(other);

        Assert.Equal(403, (await Sign(j, agreement)).Status);
        Assert.Equal(403, (await Sign(j, agreement, token: "")).Status);
        Assert.Equal(403, (await Sign(j, agreement, token: "not-a-real-token")).Status);
        Assert.Equal(403, (await Sign(j, agreement, token: othersToken)).Status);
        Assert.Equal(403, (await Sign(j, agreement, token: await j.C.StepUpTokenAsync(j.User), userId: 0)).Status);
        Assert.Empty(j.Db.Loans.Where(l => l.CustomerId == j.Customer.Id));
        Assert.Equal(AgreementStatus.AwaitingSignature, agreement.Status);
    }

    [Fact]
    public async Task A_step_up_code_works_once_only()
    {
        var (j, _) = await ReadyAsync();
        var agreement = await j.Db.CreditAgreements.SingleAsync();
        var token = await j.C.StepUpTokenAsync(j.User);

        Assert.True((await Sign(j, agreement, token: token)).Ok);

        Assert.False(await j.C.Otp.ConsumeStepUpAsync(j.User.Id, token, default));
    }

    [Theory]
    [InlineData("TypedName")]
    [InlineData("Tick")]
    [InlineData("")]
    [InlineData("tickbox")]
    public async Task A_typed_name_or_tick_box_is_never_accepted_as_the_signature(string method)
    {
        var (j, _) = await ReadyAsync();
        var agreement = await j.Db.CreditAgreements.SingleAsync();

        var result = await Sign(j, agreement, method, await j.C.StepUpTokenAsync(j.User));

        Assert.Equal(422, result.Status);
        Assert.Contains("tick box or a typed name", result.Error);
        Assert.Equal(AgreementStatus.AwaitingSignature, agreement.Status);
    }

    [Fact]
    public async Task A_consumer_cannot_use_the_in_person_signature_on_the_website()
    {
        var (j, _) = await ReadyAsync();
        var agreement = await j.Db.CreditAgreements.SingleAsync();

        var result = await Sign(j, agreement, "InPersonSimple", await j.C.StepUpTokenAsync(j.User));

        Assert.False(result.Ok);
        Assert.Equal(AgreementStatus.AwaitingSignature, agreement.Status);
    }

    [Fact]
    public async Task A_changed_price_blocks_the_agreement_screen_and_the_signature()
    {
        var (j, app) = await ReadyAsync();
        var agreement = await j.Db.CreditAgreements.SingleAsync();
        var quote = await j.Db.Quotations.SingleAsync(q => q.Status == QuotationStatus.Open);

        quote.InitiationFee += 20m;
        await j.Db.SaveChangesAsync();

        var screen = await j.Web.AgreementScreenAsync(j.Customer.Id, app.Id, default);
        Assert.Equal(409, screen.Status);
        Assert.Contains("does not match your quotation", screen.Error);
        Assert.Contains(j.Db.AuditLogs, a => a.Action == "CreditAgreement.ConsistencyFailed");

        var signed = await Sign(j, agreement, token: await j.C.StepUpTokenAsync(j.User));
        Assert.Equal(409, signed.Status);
        Assert.Contains("no longer matches your quotation", signed.Error);
        Assert.Equal(AgreementStatus.AwaitingSignature, agreement.Status);
        Assert.Empty(j.Db.Loans.Where(l => l.CustomerId == j.Customer.Id));
    }

    [Fact]
    public async Task An_agreement_that_shows_different_figures_from_the_quotation_is_caught()
    {
        var (j, _) = await ReadyAsync();
        var quote = await j.Db.Quotations.SingleAsync(q => q.Status == QuotationStatus.Open);
        var real = await j.Db.CreditAgreements.SingleAsync();
        var text = real.DocumentText.Replace($"Total you repay: {Fmt.R(quote.TotalRepayable)}", "Total you repay: R1.00").Replace($"Interest rate: {quote.MonthlyRatePercent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}%", "Interest rate: 1%");
        var forged = new CreditAgreement { DocumentText = text, DocumentHash = DocumentGenerator.Hash(text) };

        var problems = AgreementConsistency.Check(quote, forged);

        Assert.Contains(problems, p => p.Contains("Total you repay"));
        Assert.Contains(problems, p => p.Contains("Interest rate"));
    }

    [Fact]
    public async Task The_agreement_text_cannot_be_edited_after_it_is_created()
    {
        var (j, _) = await ReadyAsync();

        (await j.Db.CreditAgreements.SingleAsync()).DocumentText += " and the rate is doubled";
        await Assert.ThrowsAsync<InvalidOperationException>(() => j.Db.SaveChangesAsync());
        j.Db.ChangeTracker.Clear();

        (await j.Db.CreditAgreements.SingleAsync()).DocumentHash = "forged";
        await Assert.ThrowsAsync<InvalidOperationException>(() => j.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_signed_agreement_makes_the_loan_sends_the_copy_and_files_it_in_the_document_library()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await OutcomeTests.SignedAsync(j);

        var loan = await j.Db.Loans.SingleAsync(l => l.CustomerId == j.Customer.Id);
        var agreement = await j.Db.CreditAgreements.SingleAsync();
        Assert.Equal(AgreementStatus.Signed, agreement.Status);
        Assert.Equal(SignatureMethod.AdvancedElectronic, agreement.SignatureMethod);
        Assert.Equal(ApplicationChannel.Website, agreement.OriginationChannel);
        Assert.Equal(SigningPlace.Remote, agreement.SigningPlace);
        Assert.Contains("\"ipAddress\":\"1.2.3.4\"", agreement.EvidenceJson);
        Assert.NotNull(agreement.SignatureReference);
        Assert.Equal(agreement.DocumentHash, (await j.Db.DeliveryRecords.SingleAsync(d => d.DocumentType == Delivery.AgreementCopy)).DocumentHash);

        var library = await j.Db.CustomerDocuments.SingleAsync(d => d.Type == DocumentType.SignedAgreement);
        Assert.Equal(agreement.DocumentText, Encoding.UTF8.GetString((await j.Db.CustomerDocumentContents.SingleAsync(c => c.CustomerDocumentId == library.Id)).Content));
        Assert.Equal($"{agreement.AgreementNumber}.txt", library.FileName);
        Assert.Equal(j.Customer.Id, library.CustomerId);

        var status = await j.StatusAsync(app.Id);
        Assert.Equal(ApplicationState.Signed, status.State);
        Assert.True(status.EvidenceComplete);
        Assert.Equal(loan.Id, status.LoanId);
        Assert.False(status.CanWithdraw);
    }

    [Fact]
    public async Task The_whole_journey_with_the_lenders_insurance_ends_in_a_loan_carrying_the_quoted_premium()
    {
        var j = await JourneyHarness.CreateAsync();
        var app = await j.SubmitAsync();
        var agreement = await WebFlow.ReadyToSignAsync(j, app, new InsuranceInput(InsuranceChoiceKind.LenderPolicy, InsuranceCover.Life, null, null, null, null, false));

        var signed = await Sign(j, agreement, token: await j.C.StepUpTokenAsync(j.User));

        Assert.True(signed.Ok, signed.Error);
        var quote = await j.Db.Quotations.SingleAsync(q => q.Status == QuotationStatus.Accepted);
        Assert.Equal(InsuranceCover.Life, quote.Insurance);
        Assert.Equal(quote.InsurancePremiumPerMonth, signed.Value!.InsurancePremium);
        Assert.Equal(quote.Principal, signed.Value.PrincipalAmount);
        Assert.Equal(2, await j.Db.Quotations.CountAsync());
        Assert.Equal(1, await j.Db.Quotations.CountAsync(q => q.Status == QuotationStatus.Superseded));
    }

    [Fact]
    public async Task A_website_application_with_unverified_contacts_cannot_be_signed()
    {
        var (j, _) = await ReadyAsync();
        var agreement = await j.Db.CreditAgreements.SingleAsync();
        (await j.Db.Users.SingleAsync(u => u.Id == j.User.Id)).PhoneVerifiedAt = null;
        await j.Db.SaveChangesAsync();

        var result = await Sign(j, agreement, token: "x");

        Assert.Equal(422, result.Status);
        Assert.Contains("Verify your cell phone number", result.Error);
    }
}

public static class Fmt
{
    public static string R(decimal value) => "R" + value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
}
