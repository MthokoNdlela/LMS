using System.Globalization;
using System.Net;
using System.Text;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using static LoanManagement.Api.Services.ParameterKeys;

namespace LoanManagement.Api.Services;

// ---- 10.5 to 10.7: quotation, the three screens before the agreement, and review and signing on the website ----

public record QuotationScreen(
    int Id, string QuotationNumber, QuotationStatus Status, bool Expired, DateOnly ExpiresOn, DateTime ExpiresAtUtc, DateTime PresentedAt,
    decimal Principal, int TermMonths, decimal MonthlyRatePercent, decimal AnnualEquivalentPercent, decimal InitiationFee, decimal ServiceFeePerMonth,
    InsuranceCover Insurance, decimal InsurancePremiumPerMonth, decimal VatOnFees, decimal TotalInterest, decimal TotalCostOfCredit,
    decimal TotalRepayable, decimal FirstInstalment, IReadOnlyList<CostLine> Schedule, string DocumentText, string DocumentHash,
    DateTime? DeliveredAt, DeliveryChannel? DeliveredVia, string? DeliveryProof, DateTime? OpenedAt, DateTime? ViewedInFullAt,
    DateTime? ConsumerAcceptedAt, bool IsTest);

public record InsuranceOptionView(InsuranceCover Cover, string Name, decimal PremiumPerMonth, decimal CommissionPerMonth, string Form21Text);

public record InsuranceChoiceView(InsuranceChoiceKind Choice, InsuranceCover Cover, DateTime ChosenAt, string? Form22Text, string? Form23Text);

public record InsuranceScreen(
    int QuotationId, string QuotationNumber, bool LenderPolicyOffered, string WordingVersion, string NoCoverText, string OwnPolicyText,
    IReadOnlyList<InsuranceOptionView> LenderOptions, InsuranceChoiceView? Current);

public record InsuranceInput(
    InsuranceChoiceKind? Choice, InsuranceCover? Cover, string? OwnInsurer, string? OwnPolicyNumber, decimal? OwnCoverAmount,
    decimal? OwnMonthlyPremium, bool OwnBenefitsConfirmed);

public record InsuranceOutcome(int QuotationId, bool NewQuotationIssued, string Message);

public record MarketingOption(string Key, string Text);

public record MarketingScreen(
    string WordingVersion, string Intro, IReadOnlyList<MarketingOption> Options, bool Completed,
    bool Telemarketing, bool ListSharing, bool MassMessages, bool LimitIncreases);

public record KeyTerms(
    string QuotationNumber, string AgreementNumber, decimal Principal, int TermMonths, decimal MonthlyRatePercent, decimal InitiationFee,
    decimal ServiceFeePerMonth, decimal InsurancePremiumPerMonth, decimal TotalCostOfCredit, decimal TotalRepayable, decimal FirstInstalment,
    IReadOnlyList<CostLine> Schedule);

public record AgreementScreen(
    int Id, string AgreementNumber, AgreementStatus Status, KeyTerms KeyTerms, IReadOnlyList<AgreementSection> Sections, string FullText,
    string DocumentHash, DateTime? ViewedInFullAt, bool IsTest, string SignatureNote);

public record UnderstandingQueueItem(int ApplicationId, string ApplicationNumber, string Customer, DateTime? CompletedAt, int CorrectCount, int QuestionCount);

public class WebContractingService(
    AppDbContext db, IContracting contracting, IOrigination origination, ICurrentUser user, MarketingService marketing, IRegulatoryParameters parameters,
    IChannelContext? channels = null)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private string ChannelName => (channels?.Channel ?? ApplicationChannel.Website).ToString();

    private Task<LoanApplication?> LoadOwnAsync(int customerId, int applicationId, CancellationToken ct) =>
        db.LoanApplications.Include(a => a.Customer).Include(a => a.LoanProduct).Include(a => a.Loan)
            .FirstOrDefaultAsync(a => a.Id == applicationId && a.CustomerId == customerId, ct);

    private async Task<Quotation?> OpenQuotationAsync(int applicationId, CancellationToken ct) =>
        await db.Quotations.Where(q => q.LoanApplicationId == applicationId && q.Status == QuotationStatus.Open && q.ExpiresOn >= Today)
            .OrderByDescending(q => q.PresentedAt).ThenByDescending(q => q.Id).FirstOrDefaultAsync(ct);

    // ---- 10.5 The quotation ----

    // Built only from the stored quotation. The price is never worked out again for display, so the screen can never
    // show anything other than the locked price.
    public async Task<ServiceResult<QuotationScreen>> QuotationAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<QuotationScreen>.Fail("Application not found.", 404);

        var q = await db.Quotations.AsNoTracking().Where(x => x.LoanApplicationId == applicationId && x.Status != QuotationStatus.Superseded)
            .OrderByDescending(x => x.PresentedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (q is null) return ServiceResult<QuotationScreen>.Fail("There is no quotation yet.", 404);
        if (q.PriceHash.Length > 0 && QuotationPrice.Hash(q) != q.PriceHash)
            return ServiceResult<QuotationScreen>.Fail("We cannot show this quotation because its price does not match what was quoted. Please contact us.", 409);

        var expired = q.Status == QuotationStatus.Expired || (q.Status == QuotationStatus.Open && q.ExpiresOn < Today);
        return ServiceResult<QuotationScreen>.Success(new QuotationScreen(
            q.Id, q.QuotationNumber, expired ? QuotationStatus.Expired : q.Status, expired, q.ExpiresOn,
            q.ExpiresOn.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), q.PresentedAt, q.Principal, q.TermMonths, q.MonthlyRatePercent,
            q.AnnualEquivalentPercent, q.InitiationFee, q.ServiceFeePerMonth, q.Insurance, q.InsurancePremiumPerMonth, q.VatOnFees, q.TotalInterest,
            q.TotalCostOfCredit, q.TotalRepayable, q.FirstInstalment,
            (EvidenceJson.Read<List<PricingLine>>(q.ScheduleJson) ?? []).Select(l => new CostLine(l.Number, l.DueDate, l.Total)).ToList(),
            q.DocumentText, q.DocumentHash, q.DeliveredAt, q.DeliveredVia, q.DeliveryProof, q.OpenedAt, q.ViewedInFullAt, q.ConsumerAcceptedAt, q.IsTest));
    }

    // The first quotation, or a new one after the last one expired. It is not issued while a valid one is open, so a
    // locked price can never be replaced by asking again. Time-dependent checks are run again by the quotation service.
    public async Task<ServiceResult<Quotation>> RequestQuotationAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<Quotation>.Fail("Application not found.", 404);
        if (await OpenQuotationAsync(applicationId, ct) is not null)
            return ServiceResult<Quotation>.Fail("You already have a quotation that is still valid.");
        return await contracting.CreateQuotationAsync(app, InsuranceCover.None, ct);
    }

    private async Task<ServiceResult<(LoanApplication App, Quotation Quotation)>> OpenForEventAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<(LoanApplication, Quotation)>.Fail("Application not found.", 404);
        if (app.Status != ApplicationStatus.Approved || app.Loan is not null) return ServiceResult<(LoanApplication, Quotation)>.Fail("There is no quotation to show for this application.");
        var q = await OpenQuotationAsync(applicationId, ct);
        if (q is null) return ServiceResult<(LoanApplication, Quotation)>.Fail("Your quotation has expired. Ask for a new one.");
        return ServiceResult<(LoanApplication, Quotation)>.Success((app, q));
    }

    public async Task<ServiceResult<bool>> MarkQuotationOpenedAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var found = await OpenForEventAsync(customerId, applicationId, ct);
        if (!found.Ok) return ServiceResult<bool>.Fail(found.Error!, found.Status);
        var q = found.Value.Quotation;
        if (q.OpenedAt is null)
        {
            q.OpenedAt = DateTime.UtcNow;
            db.Audit("Quotation.Opened", q, q.QuotationNumber);
            await db.SaveChangesAsync(ct);
        }
        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<bool>> MarkQuotationViewedAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var found = await OpenForEventAsync(customerId, applicationId, ct);
        if (!found.Ok) return ServiceResult<bool>.Fail(found.Error!, found.Status);
        var q = found.Value.Quotation;
        if (q.OpenedAt is null) return ServiceResult<bool>.Fail("Open the quotation first.", 422);
        if (q.ViewedInFullAt is null)
        {
            q.ViewedInFullAt = DateTime.UtcNow;
            db.Audit("Quotation.ViewedInFull", q, q.QuotationNumber);
            await db.SaveChangesAsync(ct);
        }
        return ServiceResult<bool>.Success(true);
    }

    // Accepting is a separate, explicit act. It does not make the agreement.
    public async Task<ServiceResult<bool>> AcceptQuotationAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var found = await OpenForEventAsync(customerId, applicationId, ct);
        if (!found.Ok) return ServiceResult<bool>.Fail(found.Error!, found.Status);
        var q = found.Value.Quotation;
        if (q.ViewedInFullAt is null) return ServiceResult<bool>.Fail("Please read the whole quotation first.", 422);
        if (q.PriceHash.Length > 0 && QuotationPrice.Hash(q) != q.PriceHash)
            return ServiceResult<bool>.Fail("The price on this quotation does not match what was quoted, so it cannot be accepted.");
        if (q.ConsumerAcceptedAt is null)
        {
            q.ConsumerAcceptedAt = DateTime.UtcNow;
            db.Audit("Quotation.AcceptedByConsumer", q, $"{q.QuotationNumber}: accepted on the website; no agreement is made yet");
            await db.SaveChangesAsync(ct);
        }
        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<(string FileName, string Html)>> QuotationDownloadAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<(string, string)>.Fail("Application not found.", 404);
        var q = await db.Quotations.AsNoTracking().Where(x => x.LoanApplicationId == applicationId && x.Status != QuotationStatus.Superseded)
            .OrderByDescending(x => x.PresentedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        if (q is null) return ServiceResult<(string, string)>.Fail("There is no quotation yet.", 404);

        db.AuditRead("Quotation", q.Id, "Downloaded by the applicant");
        await db.SaveChangesAsync(ct);
        return ServiceResult<(string, string)>.Success(($"{q.QuotationNumber}.html", PrintablePage($"Quotation {q.QuotationNumber}", q.DocumentText, q.DocumentHash)));
    }

    // A print-friendly page. The consumer can print it or save it as a PDF from the browser; no PDF file is generated here.
    public static string PrintablePage(string title, string text, string hash) =>
        $"<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>{WebUtility.HtmlEncode(title)}</title>" +
        "<style>body{font-family:Arial,sans-serif;max-width:46rem;margin:2rem auto;padding:0 1rem;line-height:1.5}pre{white-space:pre-wrap;font-family:inherit}@media print{body{margin:0}}</style></head><body>" +
        $"<h1>{WebUtility.HtmlEncode(title)}</h1><pre>{WebUtility.HtmlEncode(text)}</pre><p><small>Document fingerprint (SHA-256): {WebUtility.HtmlEncode(hash)}</small></p></body></html>";

    // ---- 10.6 Insurance: Form 21, with no cover chosen for the consumer ----

    private async Task<decimal> CommissionPercentAsync(CancellationToken ct) =>
        (await parameters.GetAsync(InsuranceLenderCommissionPercent, Today, ct))?.Value is { } v
        && decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 0m;

    private async Task<decimal> PremiumAsync(Quotation q, InsuranceCover cover, CancellationToken ct)
    {
        var rules = await origination.LoadPricingRulesAsync(Today, ct);
        var priced = PricingEngine.Compute(new PricingRequest(
            q.Principal, q.TermMonths, q.IsFirstLoanOfYear, q.MonthlyRatePercent, q.ServiceFeePerMonth, q.StartDate, q.InitiationFee, false, cover), rules);
        return priced.InsurancePremiumPerMonth;
    }

    public async Task<ServiceResult<InsuranceScreen>> InsuranceScreenAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var found = await OpenForEventAsync(customerId, applicationId, ct);
        if (!found.Ok) return ServiceResult<InsuranceScreen>.Fail(found.Error!, found.Status);
        var (app, q) = found.Value;

        var percent = await CommissionPercentAsync(ct);
        var options = new List<InsuranceOptionView>();
        if (app.LoanProduct.CreditLifeOffered)
            foreach (var cover in new[] { InsuranceCover.Life, InsuranceCover.LifeAndDisability })
            {
                var premium = await PremiumAsync(q, cover, ct);
                var commission = PricingEngine.Round(premium * percent / 100m);
                options.Add(new(cover, cover == InsuranceCover.Life ? "Life cover" : "Life cover with temporary disability cover", premium, commission,
                    InsuranceForms.Form21(q, cover, premium, commission, percent)));
            }

        var current = await db.InsuranceChoices.AsNoTracking().Where(c => c.QuotationId == q.Id).OrderByDescending(c => c.ChosenAt).ThenByDescending(c => c.Id).FirstOrDefaultAsync(ct);
        return ServiceResult<InsuranceScreen>.Success(new InsuranceScreen(
            q.Id, q.QuotationNumber, app.LoanProduct.CreditLifeOffered, JourneyWording.InsuranceVersion,
            "I do not want insurance for this loan. I understand that I still have to repay the loan if I cannot pay.",
            "I will use my own policy, which pays out at least the amount I owe on this loan if I die.", options,
            current is null ? null : new InsuranceChoiceView(current.Choice, current.Cover, current.ChosenAt, current.Form22Text, current.Form23Text)));
    }

    public async Task<ServiceResult<InsuranceOutcome>> ChooseInsuranceAsync(int customerId, int applicationId, InsuranceInput input, CancellationToken ct)
    {
        var found = await OpenForEventAsync(customerId, applicationId, ct);
        if (!found.Ok) return ServiceResult<InsuranceOutcome>.Fail(found.Error!, found.Status);
        var (app, quotation) = found.Value;

        // No choice is ever assumed: the consumer has to pick one.
        if (input.Choice is null || !Enum.IsDefined(input.Choice.Value))
            return ServiceResult<InsuranceOutcome>.Fail("Please choose one of the options.", 422);
        var kind = input.Choice.Value;

        var cover = InsuranceCover.None;
        if (kind == InsuranceChoiceKind.LenderPolicy)
        {
            if (!app.LoanProduct.CreditLifeOffered) return ServiceResult<InsuranceOutcome>.Fail("We do not offer insurance with this loan.", 422);
            if (input.Cover is not (InsuranceCover.Life or InsuranceCover.LifeAndDisability))
                return ServiceResult<InsuranceOutcome>.Fail("Choose which cover you want.", 422);
            cover = input.Cover.Value;
        }

        var own = new OwnPolicy(input.OwnInsurer?.Trim(), input.OwnPolicyNumber?.Trim(), input.OwnCoverAmount, input.OwnMonthlyPremium, input.OwnBenefitsConfirmed);
        if (kind == InsuranceChoiceKind.OwnPolicy && InsuranceForms.Validate(own, quotation.Principal) is { } ownError)
            return ServiceResult<InsuranceOutcome>.Fail(ownError, 422);

        // The quotation shows the cost of any insurance, so a different choice means a new quotation at the new price.
        var reissued = false;
        if (quotation.Insurance != cover)
        {
            var again = await contracting.CreateQuotationAsync(app, cover, ct);
            if (!again.Ok) return ServiceResult<InsuranceOutcome>.Fail(again.Error!, again.Status);
            quotation = again.Value!;
            reissued = true;
        }

        var percent = await CommissionPercentAsync(ct);
        var shownCover = cover == InsuranceCover.None ? InsuranceCover.Life : cover;
        var premium = cover == InsuranceCover.None ? await PremiumAsync(quotation, shownCover, ct) : quotation.InsurancePremiumPerMonth;
        var commission = PricingEngine.Round(premium * percent / 100m);
        var form21 = InsuranceForms.Form21(quotation, shownCover, premium, commission, percent);

        var choice = new InsuranceChoice
        {
            LoanApplicationId = app.Id, QuotationId = quotation.Id, Choice = kind, Cover = cover, PremiumPerMonth = premium, CommissionPerMonth = commission,
            WordingVersion = JourneyWording.InsuranceVersion, Form21Text = form21, Form21Hash = DocumentGenerator.Hash(form21), ChosenBy = user.Username
        };
        if (kind == InsuranceChoiceKind.OwnPolicy)
        {
            choice.OwnInsurer = own.Insurer;
            choice.OwnPolicyNumber = own.PolicyNumber;
            choice.OwnCoverAmount = own.CoverAmount;
            choice.OwnMonthlyPremium = own.MonthlyPremium;
            choice.Form22Text = InsuranceForms.Form22(quotation, app.Customer, own);
            choice.Form23Text = InsuranceForms.Form23(quotation, app.Customer, own);
            choice.FormsHash = DocumentGenerator.Hash(choice.Form22Text + "\n" + choice.Form23Text);
        }
        db.InsuranceChoices.Add(choice);
        db.Audit("Insurance.Chosen", choice, $"{quotation.QuotationNumber}: {kind}{(cover == InsuranceCover.None ? "" : $", {cover}")}");
        await db.SaveChangesAsync(ct);

        return ServiceResult<InsuranceOutcome>.Success(new InsuranceOutcome(quotation.Id, reissued,
            reissued ? "Your choice changes the cost of the loan, so we have made you a new quotation. Please read it and accept it." : "Your choice is saved."));
    }

    // ---- 10.6 Marketing options: separate, unticked choices ----

    public static readonly IReadOnlyList<MarketingOption> MarketingOptions =
    [
        new("telemarketing", "Do not phone me with offers."),
        new("listSharing", "Do not share my details with other companies for their marketing."),
        new("massMessages", "Do not send me offers by SMS or email."),
        new("limitIncreases", "Do not offer me more credit or a higher loan limit.")
    ];

    public async Task<ServiceResult<MarketingScreen>> MarketingScreenAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<MarketingScreen>.Fail("Application not found.", 404);
        if (app.Status != ApplicationStatus.Approved) return ServiceResult<MarketingScreen>.Fail("This step is not open yet.");

        var current = await marketing.CurrentAsync(customerId, ct);
        var done = await db.JourneyStepRecords.AnyAsync(s => s.LoanApplicationId == applicationId && s.Step == JourneyStep.Marketing, ct);
        var version = (await parameters.GetAsync(MarketingTextVersion, Today, ct))?.Value ?? "v1";
        return ServiceResult<MarketingScreen>.Success(new MarketingScreen(
            version, "Leave a box empty if you are happy to hear from us in that way. Tick a box if you do not want us to. Your choice does not change your loan, and you can change it later.",
            MarketingOptions, done, current?.OptOutTelemarketing ?? false, current?.OptOutListSharing ?? false, current?.OptOutMassMessages ?? false,
            current?.DeclineLimitIncreases ?? false));
    }

    public async Task<ServiceResult<MarketingScreen>> SaveMarketingAsync(
        int customerId, int applicationId, bool telemarketing, bool listSharing, bool massMessages, bool limitIncreases, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<MarketingScreen>.Fail("Application not found.", 404);
        if (app.Status != ApplicationStatus.Approved || app.Loan is not null) return ServiceResult<MarketingScreen>.Fail("This step is not open yet.");

        var pref = await marketing.SavePreferenceAsync(customerId, telemarketing, listSharing, massMessages, limitIncreases, ChannelName, ct);
        var step = new JourneyStepRecord
        {
            LoanApplicationId = applicationId, Step = JourneyStep.Marketing, CompletedBy = user.Username, Channel = ChannelName,
            Detail = $"Text {pref.TextVersion}; phone opt-out {telemarketing}; list sharing opt-out {listSharing}; mass message opt-out {massMessages}; limit increases declined {limitIncreases}"
        };
        db.JourneyStepRecords.Add(step);
        db.Audit("Journey.MarketingCompleted", step, $"Application {app.ApplicationNumber}");
        await db.SaveChangesAsync(ct);
        return await MarketingScreenAsync(customerId, applicationId, ct);
    }

    // ---- 10.7 Review and sign ----

    private async Task<CreditAgreement?> LatestAgreementAsync(int applicationId, CancellationToken ct) =>
        await db.CreditAgreements.Include(a => a.Quotation).Where(a => a.LoanApplicationId == applicationId && a.Status != AgreementStatus.Cancelled)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).FirstOrDefaultAsync(ct);

    // The agreement is shown only after it has been checked against the quotation the consumer accepted.
    public async Task<ServiceResult<AgreementScreen>> AgreementScreenAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<AgreementScreen>.Fail("Application not found.", 404);
        var agreement = await LatestAgreementAsync(applicationId, ct);
        if (agreement is null) return ServiceResult<AgreementScreen>.Fail("There is no agreement to show yet.", 404);

        var q = agreement.Quotation;
        if (agreement.Status == AgreementStatus.AwaitingSignature && AgreementConsistency.Check(q, agreement) is { Count: > 0 } problems)
        {
            db.Audit("CreditAgreement.ConsistencyFailed", agreement, string.Join(" ", problems));
            await db.SaveChangesAsync(ct);
            return ServiceResult<AgreementScreen>.Fail("We have stopped this agreement because it does not match your quotation. Nothing has been signed. Please contact us.", 409);
        }

        var lines = (EvidenceJson.Read<List<PricingLine>>(q.ScheduleJson) ?? []).Select(l => new CostLine(l.Number, l.DueDate, l.Total)).ToList();
        var terms = new KeyTerms(q.QuotationNumber, agreement.AgreementNumber, q.Principal, q.TermMonths, q.MonthlyRatePercent, q.InitiationFee, q.ServiceFeePerMonth,
            q.InsurancePremiumPerMonth, q.TotalCostOfCredit, q.TotalRepayable, q.FirstInstalment, lines);
        return ServiceResult<AgreementScreen>.Success(new AgreementScreen(
            agreement.Id, agreement.AgreementNumber, agreement.Status, terms, AgreementSections.Split(agreement.DocumentText), agreement.DocumentText,
            agreement.DocumentHash, agreement.ViewedInFullAt, agreement.IsTest,
            "You sign with an advanced electronic signature. We send a one-time code to your phone to check it is you. A typed name or a tick box cannot sign this agreement."));
    }

    public async Task<ServiceResult<bool>> MarkAgreementViewedAsync(int customerId, int applicationId, int sectionsViewed, CancellationToken ct)
    {
        var shown = await AgreementScreenAsync(customerId, applicationId, ct);
        if (!shown.Ok) return ServiceResult<bool>.Fail(shown.Error!, shown.Status);
        var screen = shown.Value!;
        if (screen.Status != AgreementStatus.AwaitingSignature) return ServiceResult<bool>.Fail("This agreement is not waiting for a signature.");
        if (sectionsViewed < screen.Sections.Count)
            return ServiceResult<bool>.Fail($"Please open every section of the agreement. You have opened {Math.Max(0, sectionsViewed)} of {screen.Sections.Count}.", 422);

        var agreement = await db.CreditAgreements.FirstAsync(a => a.Id == screen.Id, ct);
        if (agreement.ViewedInFullAt is null)
        {
            agreement.ViewedInFullAt = DateTime.UtcNow;
            agreement.SectionsViewed = screen.Sections.Count;
            db.Audit("CreditAgreement.ViewedInFull", agreement, $"{agreement.AgreementNumber}: {screen.Sections.Count} sections");
            await db.SaveChangesAsync(ct);
        }
        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<(string FileName, string Html)>> AgreementDownloadAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<(string, string)>.Fail("Application not found.", 404);
        var agreement = await LatestAgreementAsync(applicationId, ct);
        if (agreement is null) return ServiceResult<(string, string)>.Fail("There is no agreement yet.", 404);

        db.AuditRead("CreditAgreement", agreement.Id, "Downloaded by the applicant");
        await db.SaveChangesAsync(ct);
        return ServiceResult<(string, string)>.Success(($"{agreement.AgreementNumber}.html", PrintablePage($"Agreement {agreement.AgreementNumber}", agreement.DocumentText, agreement.DocumentHash)));
    }

    // ---- Staff: understanding checks that need a conversation ----

    public async Task<List<UnderstandingQueueItem>> UnderstandingQueueAsync(CancellationToken ct) =>
        await db.UnderstandingChecks.AsNoTracking().Include(u => u.LoanApplication).ThenInclude(a => a.Customer)
            .Where(u => u.Passed == false && u.StaffCleared == null).OrderBy(u => u.CompletedAt)
            .Select(u => new UnderstandingQueueItem(u.LoanApplicationId, u.LoanApplication.ApplicationNumber,
                u.LoanApplication.Customer.FirstName + " " + u.LoanApplication.Customer.LastName, u.CompletedAt, u.CorrectCount, u.QuestionCount))
            .ToListAsync(ct);
}
