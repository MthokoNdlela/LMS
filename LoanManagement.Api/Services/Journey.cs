using System.Globalization;
using System.Text.Json;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using static LoanManagement.Api.Services.ParameterKeys;

namespace LoanManagement.Api.Services;

// ---- 10.3 and 10.4: the online application and where it stands ----

public record JourneyContext(string? IpAddress, string? UserAgent, ApplicationChannel Channel = ApplicationChannel.Website);

public record JourneyConfigView(
    bool AcceptingApplications, string? HoldingMessage, decimal MaxAmount, int MaxTermMonths, decimal MinAmount, int MinTermMonths,
    int SessionTimeoutMinutes, int WarningSeconds, string DeclarationVersion, string AdultText, string CourtOrderText,
    string DebtReviewText, string TruthText, int MaxUploadBytes, IReadOnlyList<string> AllowedUploadTypes);

public record CostLine(int Number, DateOnly DueDate, decimal Total);

public record CostSummaryView(
    decimal Principal, int TermMonths, decimal MonthlyRatePercent, decimal AnnualEquivalentPercent, decimal InitiationFee,
    decimal ServiceFeePerMonth, decimal VatOnFees, decimal TotalInterest, decimal TotalCostOfCredit, decimal TotalRepayable,
    decimal FirstInstalment, bool IsFirstLoanOfYear, IReadOnlyList<CostLine> Schedule, string RuleVersion, string Note);

public record PersonalInput(
    EmploymentStatus Employment, string? EmployerName, string? AddressLine1, string? AddressLine2, string? City, string? PostalCode);

public record FinancesInput(
    IncomeType IncomeType, decimal GrossMonthlyIncome, decimal[]? PayPeriodIncomes, decimal StatutoryDeductions, decimal DeclaredExpenses,
    decimal? DeclaredObligations, bool HouseholdShared, bool BusinessPurpose, decimal? BusinessRevenueEstimate, string? BusinessBasis);

public record DeclarationsInput(bool? Adult, bool? CourtOrder, bool? DebtReview, bool TruthConfirmed);

public record PersonalView(
    string FirstName, string LastName, string MaskedId, string Email, string Mobile, bool EmailVerified, bool MobileVerified,
    EmploymentStatus Employment, string? EmployerName, string AddressLine1, string? AddressLine2, string City, string PostalCode);

public record FinancesView(
    IncomeType IncomeType, decimal GrossMonthlyIncome, IReadOnlyList<decimal>? PayPeriodIncomes, decimal StatutoryDeductions,
    decimal DeclaredExpenses, decimal? DeclaredObligations, bool HouseholdShared, bool BusinessPurpose, decimal? BusinessRevenueEstimate, string? BusinessBasis);

public record DeclarationsView(bool? Adult, bool? CourtOrder, bool? DebtReview, bool TruthConfirmed, string? Version, DateTime? At);

public record DocumentSummary(int Id, DocumentType Type, string FileName, long SizeBytes, DocumentStatus Status, DateTime UploadedAt);

public record MissingItem(int Step, string Message);

public record DraftView(
    int Id, string ApplicationNumber, ApplicationStatus Status, decimal Amount, int TermMonths, string? Purpose, int LastStep,
    DateTime? LastSavedAt, PersonalView Personal, FinancesView Finances, DeclarationsView Declarations,
    IReadOnlyList<DocumentSummary> Documents, IReadOnlyList<MissingItem> Missing);

public record OfferView(
    int Id, OfferStatus Status, decimal OriginalAmount, decimal OfferedAmount, int TermMonths, decimal MonthlyRatePercent, decimal InitiationFee,
    decimal ServiceFeePerMonth, decimal VatOnFees, decimal TotalInterest, decimal TotalCostOfCredit, decimal TotalRepayable,
    decimal FirstInstalment, DateOnly ExpiresOn, string Basis);

public record ReasonRequestView(int Id, ReasonRequestStatus Status, DateOnly DueOn, DateTime? DeliveredAt, DeliveryChannel? DeliveredVia, string Message);

public record ProgressView(
    int? QuotationId, bool QuotationViewed, bool InsuranceChosen, bool QuotationAccepted, string Understanding, bool MarketingDone,
    int? AgreementId, bool AgreementViewed, string NextStep);

public record StatusView(
    int Id, string ApplicationNumber, ApplicationState State, string Message, decimal RequestedAmount, int TermMonths,
    DateTime? SubmittedAt, DateTime? DecidedAt, bool ShouldPoll, bool CanWithdraw, bool CanAskForReasons, ReasonRequestView? ReasonRequest,
    OfferView? Offer, ProgressView? Progress, bool EvidenceComplete, int? LoanId, int? ExpectedResponseBusinessDays);

public class JourneyService(
    AppDbContext db, IOrigination origination, IContracting contracting, IRegulatoryParameters parameters, ILendingGate gate,
    IBusinessDays businessDays, INumbers numbers, ICurrentUser user, ITemplates templates, IDelivery delivery,
    IOptions<CompanyOptions> company, IOptions<BureauOptions> bureau, FraudService? fraud = null, IChannelContext? channels = null)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private async Task<int> IntAsync(string key, int fallback, CancellationToken ct) =>
        (await parameters.GetAsync(key, Today, ct))?.Value is { } v && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

    private record Limits(decimal MaxAmount, int MaxTerm, decimal MinAmount, int MinTerm);

    private static Limits LimitsFor(LoanProduct p, PricingRules rules) => new(
        Math.Min(p.MaxAmount, Math.Min(rules.ShortTermMaxPrincipal, rules.ProductMaxPrincipal)),
        Math.Min(p.MaxTermMonths, Math.Min(rules.ShortTermMaxTermMonths, rules.ProductMaxTermMonths)), p.MinAmount, p.MinTermMonths);

    private async Task<LoanProduct?> PickProductAsync(decimal amount, int term, CancellationToken ct)
    {
        var products = await db.LoanProducts.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Id).ToListAsync(ct);
        return products.FirstOrDefault(p => p.MinAmount <= amount && p.MaxAmount >= amount && p.MinTermMonths <= term && p.MaxTermMonths >= term)
            ?? products.FirstOrDefault();
    }

    private IQueryable<LoanApplication> Applications => db.LoanApplications.Include(a => a.Customer).Include(a => a.LoanProduct).Include(a => a.Loan);

    private Task<LoanApplication?> LoadOwnAsync(int customerId, int applicationId, CancellationToken ct) =>
        Applications.FirstOrDefaultAsync(a => a.Id == applicationId && a.CustomerId == customerId, ct);

    // ---- Configuration and the live cost summary (step 1) ----

    public async Task<JourneyConfigView> ConfigAsync(CancellationToken ct)
    {
        var state = await gate.EvaluateAsync(ct);
        var rules = await origination.LoadPricingRulesAsync(Today, ct);
        var product = await db.LoanProducts.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        var limits = product is null ? new Limits(rules.ShortTermMaxPrincipal, rules.ShortTermMaxTermMonths, 0m, 1) : LimitsFor(product, rules);
        return new JourneyConfigView(
            state.CanOriginate && product is not null, state.CanOriginate ? null : "We are not taking applications at the moment.",
            limits.MaxAmount, limits.MaxTerm, limits.MinAmount, limits.MinTerm, await IntAsync(JourneySessionTimeoutMinutes, 15, ct), 120,
            JourneyWording.DeclarationVersion, JourneyWording.Adult, JourneyWording.CourtOrder, JourneyWording.DebtReview, JourneyWording.Truth,
            UploadedFiles.MaxBytes, ["application/pdf", "image/png", "image/jpeg"]);
    }

    // The same pricing service as the quotation, with this customer's own first loan of the year rate.
    public async Task<ServiceResult<CostSummaryView>> CostAsync(int customerId, decimal amount, int termMonths, CancellationToken ct)
    {
        var state = await gate.EvaluateAsync(ct);
        if (!state.CanOriginate) return ServiceResult<CostSummaryView>.Fail("We are not taking applications at the moment.");

        var today = Today;
        var rules = await origination.LoadPricingRulesAsync(today, ct);
        var product = await PickProductAsync(amount, termMonths, ct);
        if (product is null) return ServiceResult<CostSummaryView>.Fail("We do not offer a loan at the moment.", 422);
        if (CheckAmount(product, rules, amount, termMonths) is { } error) return ServiceResult<CostSummaryView>.Fail(error, 422);

        var first = await origination.IsFirstLoanOfYearAsync(customerId, today, ct);
        var rate = first ? product.FirstLoanMonthlyRatePercent : product.SubsequentLoanMonthlyRatePercent;
        var pricing = PricingEngine.Compute(new PricingRequest(amount, termMonths, first, rate, product.MonthlyServiceFee, today), rules);
        if (!pricing.IsCompliant) return ServiceResult<CostSummaryView>.Fail("We cannot show the cost of that choice right now.", 422);

        return ServiceResult<CostSummaryView>.Success(new CostSummaryView(
            pricing.Principal, pricing.TermMonths, pricing.MonthlyRatePercent, pricing.AnnualEquivalentPercent, pricing.InitiationFee,
            product.MonthlyServiceFee, pricing.VatOnFees, pricing.TotalInterest, pricing.TotalCostOfCredit, pricing.TotalRepayable, pricing.FirstInstalment,
            first, pricing.Schedule.Select(l => new CostLine(l.Number, l.DueDate, l.Total)).ToList(), PricingEngine.RuleVersion,
            "This is what the loan would cost today. We still have to check what you can afford. You pay no fee to apply."));
    }

    private static string? CheckAmount(LoanProduct product, PricingRules rules, decimal amount, int term)
    {
        var l = LimitsFor(product, rules);
        return ApplicationLimits.Check(amount, term, l.MaxAmount, l.MaxTerm, l.MinAmount, l.MinTerm);
    }

    // ---- The draft: created on step 1, saved per step, resumed later ----

    public async Task<LoanApplication?> CurrentDraftAsync(int customerId, CancellationToken ct) =>
        await Applications.Where(a => a.CustomerId == customerId && a.Status == ApplicationStatus.Draft && ChannelPolicy.SelfService.Contains(a.Channel))
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).FirstOrDefaultAsync(ct);

    public async Task<ServiceResult<LoanApplication>> StartAsync(int customerId, decimal amount, int termMonths, string? purpose, JourneyContext ctx, CancellationToken ct)
    {
        var state = await gate.EvaluateAsync(ct);
        if (!state.CanOriginate) return ServiceResult<LoanApplication>.Fail("We are not taking applications at the moment.");

        var customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == customerId, ct);
        if (customer is null) return ServiceResult<LoanApplication>.Fail("Create your profile before applying for a loan.", 404);
        if (!customer.IsNaturalPerson) return ServiceResult<LoanApplication>.Fail("Only individuals can apply.", 422);

        var today = Today;
        var rules = await origination.LoadPricingRulesAsync(today, ct);
        var product = await PickProductAsync(amount, termMonths, ct);
        if (product is null) return ServiceResult<LoanApplication>.Fail("We do not offer a loan at the moment.", 422);
        if (CheckAmount(product, rules, amount, termMonths) is { } error) return ServiceResult<LoanApplication>.Fail(error, 422);

        // A person has one draft at a time; it is resumed rather than copied.
        if (await CurrentDraftAsync(customerId, ct) is { } existing)
        {
            existing.LoanProductId = product.Id;
            existing.LoanProduct = await db.LoanProducts.FirstAsync(p => p.Id == product.Id, ct);
            Touch(existing, 1, ctx);
            existing.RequestedAmount = amount;
            existing.TermMonths = termMonths;
            existing.Purpose = purpose?.Trim();
            db.Audit("LoanApplication.DraftSaved", existing, "Step 1: amount and term");
            await db.SaveChangesAsync(ct);
            return ServiceResult<LoanApplication>.Success(existing);
        }

        var blocked = await CheckCanApplyAsync(customerId, null, ct);
        if (blocked is not null) return ServiceResult<LoanApplication>.Fail(blocked.Value.Message, blocked.Value.Status);

        var application = new LoanApplication
        {
            ApplicationNumber = await numbers.ApplicationAsync(ct), Customer = customer,
            LoanProduct = await db.LoanProducts.FirstAsync(p => p.Id == product.Id, ct), Channel = SelfServiceChannel(ctx),
            RequestedAmount = amount, TermMonths = termMonths, Purpose = purpose?.Trim()
        };
        Touch(application, 1, ctx);
        db.LoanApplications.Add(application);
        db.Audit("LoanApplication.DraftCreated", application, $"{application.ApplicationNumber}: {application.Channel} draft");
        await db.SaveChangesAsync(ct);

        // A staff waiver of the waiting period is used up by the application it allowed.
        if (await db.ReapplicationWaivers.FirstOrDefaultAsync(w => w.CustomerId == customerId && w.UsedAt == null, ct) is { } waiver
            && await WaitMessageAsync(customerId, ct, ignoreWaivers: true) is not null)
        {
            waiver.UsedAt = DateTime.UtcNow;
            waiver.UsedApplicationId = application.Id;
            db.Audit("ReapplicationWaiver.Used", waiver, $"Used for {application.ApplicationNumber}");
            await db.SaveChangesAsync(ct);
        }
        return ServiceResult<LoanApplication>.Success(application);
    }

    // A consumer's own journey runs on a self-service channel; a staff channel claimed here is ignored.
    private static ApplicationChannel SelfServiceChannel(JourneyContext? ctx) =>
        ctx is not null && ChannelPolicy.IsSelfService(ctx.Channel) ? ctx.Channel : ApplicationChannel.Website;

    private static void Touch(LoanApplication app, int step, JourneyContext? ctx)
    {
        app.LastSavedAt = DateTime.UtcNow;
        app.LastStep = Math.Max(app.LastStep, step);
        if (ctx is null) return;
        app.IpAddress = ctx.IpAddress is { Length: > 64 } ip ? ip[..64] : ctx.IpAddress;
        app.UserAgent = ctx.UserAgent is { Length: > 512 } ua ? ua[..512] : ctx.UserAgent;
        app.DeviceHash = FraudRules.DeviceHash(app.IpAddress, app.UserAgent);
    }

    // The cap on open applications, and the waiting period after a decline (unless staff waived it).
    private async Task<(string Message, int Status)?> CheckCanApplyAsync(int customerId, LoanApplication? current, CancellationToken ct)
    {
        var maxOpen = Math.Max(1, await IntAsync(JourneyMaxOpenApplications, 1, ct));
        var open = await db.LoanApplications.AsNoTracking().CountAsync(a => a.CustomerId == customerId && a.Loan == null &&
            (a.Status == ApplicationStatus.Submitted || a.Status == ApplicationStatus.UnderReview || a.Status == ApplicationStatus.Approved), ct);
        if (ApplicationCaps.Check(open, maxOpen) is { } capMessage) return (capMessage, 409);

        var waited = await WaitMessageAsync(customerId, ct, current?.Id);
        return waited is null ? null : (waited, 409);
    }

    private async Task<string?> WaitMessageAsync(int customerId, CancellationToken ct, int? applicationId = null, bool ignoreWaivers = false)
    {
        var wait = await IntAsync(JourneyReapplyWaitDays, 30, ct);
        var lastDecline = await db.LoanApplications.AsNoTracking()
            .Where(a => a.CustomerId == customerId && a.Status == ApplicationStatus.Declined && a.DecidedAt != null)
            .OrderByDescending(a => a.DecidedAt).Select(a => a.DecidedAt).FirstOrDefaultAsync(ct);
        var waived = !ignoreWaivers && await db.ReapplicationWaivers.AsNoTracking()
            .AnyAsync(w => w.CustomerId == customerId && (w.UsedAt == null || (applicationId != null && w.UsedApplicationId == applicationId)), ct);
        return ReapplicationRule.Check(lastDecline, wait, DateTime.UtcNow, waived);
    }

    private async Task<ServiceResult<LoanApplication>> DraftForEditAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<LoanApplication>.Fail("Application not found.", 404);
        if (app.Status != ApplicationStatus.Draft) return ServiceResult<LoanApplication>.Fail("This application has been sent and can no longer be changed.");
        return ServiceResult<LoanApplication>.Success(app);
    }

    public async Task<ServiceResult<LoanApplication>> SaveAmountAsync(int customerId, int applicationId, decimal amount, int termMonths, string? purpose, JourneyContext ctx, CancellationToken ct)
    {
        var draft = await DraftForEditAsync(customerId, applicationId, ct);
        if (!draft.Ok) return draft;
        var app = draft.Value!;

        var product = await PickProductAsync(amount, termMonths, ct);
        if (product is null) return ServiceResult<LoanApplication>.Fail("We do not offer a loan at the moment.", 422);
        if (CheckAmount(product, await origination.LoadPricingRulesAsync(Today, ct), amount, termMonths) is { } error)
            return ServiceResult<LoanApplication>.Fail(error, 422);

        app.LoanProduct = await db.LoanProducts.FirstAsync(p => p.Id == product.Id, ct);
        app.RequestedAmount = amount;
        app.TermMonths = termMonths;
        app.Purpose = purpose?.Trim();
        Touch(app, 1, ctx);
        db.Audit("LoanApplication.DraftSaved", app, "Step 1: amount and term");
        await db.SaveChangesAsync(ct);
        return ServiceResult<LoanApplication>.Success(app);
    }

    public async Task<ServiceResult<LoanApplication>> SavePersonalAsync(int customerId, int applicationId, PersonalInput input, CancellationToken ct)
    {
        var draft = await DraftForEditAsync(customerId, applicationId, ct);
        if (!draft.Ok) return draft;
        var app = draft.Value!;

        var line1 = input.AddressLine1?.Trim() ?? "";
        var city = input.City?.Trim() ?? "";
        var code = input.PostalCode?.Trim() ?? "";
        if (!Enum.IsDefined(input.Employment)) return ServiceResult<LoanApplication>.Fail("Choose your work situation.", 422);
        if (line1.Length is 0 or > 200) return ServiceResult<LoanApplication>.Fail("Enter your street address.", 422);
        if (city.Length is 0 or > 100) return ServiceResult<LoanApplication>.Fail("Enter your town or city.", 422);
        if (code.Length != 4 || !code.All(char.IsAsciiDigit)) return ServiceResult<LoanApplication>.Fail("Enter your four digit postal code.", 422);
        var employer = input.EmployerName?.Trim();
        if (input.Employment is EmploymentStatus.Employed or EmploymentStatus.SelfEmployed && string.IsNullOrWhiteSpace(employer))
            return ServiceResult<LoanApplication>.Fail(input.Employment == EmploymentStatus.Employed ? "Enter the name of your employer." : "Enter the name of your business.", 422);
        if (employer is { Length: > 200 }) return ServiceResult<LoanApplication>.Fail("The employer name is too long.", 422);

        var customer = app.Customer;
        customer.Employment = input.Employment;
        customer.EmployerName = employer;
        customer.AddressLine1 = line1;
        customer.AddressLine2 = string.IsNullOrWhiteSpace(input.AddressLine2) ? null : input.AddressLine2.Trim();
        customer.City = city;
        customer.PostalCode = code;
        customer.UpdatedAt = DateTime.UtcNow;
        Touch(app, 2, null);
        db.Audit("LoanApplication.DraftSaved", app, "Step 2: personal and work details");
        await db.SaveChangesAsync(ct);
        return ServiceResult<LoanApplication>.Success(app);
    }

    public async Task<ServiceResult<LoanApplication>> SaveFinancesAsync(int customerId, int applicationId, FinancesInput input, CancellationToken ct)
    {
        var draft = await DraftForEditAsync(customerId, applicationId, ct);
        if (!draft.Ok) return draft;
        var app = draft.Value!;

        if (!Enum.IsDefined(input.IncomeType)) return ServiceResult<LoanApplication>.Fail("Choose how you earn your money.", 422);
        if (input.GrossMonthlyIncome <= 0m) return ServiceResult<LoanApplication>.Fail("Enter your income each month before anything is taken off.", 422);
        if (input.StatutoryDeductions < 0m || input.DeclaredExpenses < 0m || input.DeclaredObligations < 0m)
            return ServiceResult<LoanApplication>.Fail("Amounts cannot be negative.", 422);
        if (input.StatutoryDeductions > input.GrossMonthlyIncome)
            return ServiceResult<LoanApplication>.Fail("The tax and other deductions cannot be more than your income.", 422);
        if (input.GrossMonthlyIncome > 10_000_000m || input.DeclaredExpenses > 10_000_000m) return ServiceResult<LoanApplication>.Fail("Check the amounts you entered.", 422);
        if (input.PayPeriodIncomes is { Length: > 0 and < 3 })
            return ServiceResult<LoanApplication>.Fail("If your income changes from month to month, give at least three months. Otherwise leave this blank.", 422);
        if (input.PayPeriodIncomes is { } periods && periods.Any(p => p < 0m)) return ServiceResult<LoanApplication>.Fail("Amounts cannot be negative.", 422);
        if (input.BusinessPurpose && (input.BusinessRevenueEstimate is null or <= 0m || string.IsNullOrWhiteSpace(input.BusinessBasis)))
            return ServiceResult<LoanApplication>.Fail("For a business loan, tell us what you expect to earn and why.", 422);

        app.IncomeType = input.IncomeType;
        app.GrossMonthlyIncome = input.GrossMonthlyIncome;
        app.PayPeriodIncomesJson = input.PayPeriodIncomes is { Length: > 0 } ? EvidenceJson.Write(input.PayPeriodIncomes) : null;
        app.StatutoryDeductions = input.StatutoryDeductions;
        app.DeclaredExpenses = input.DeclaredExpenses;
        app.DeclaredObligations = input.DeclaredObligations;
        app.HouseholdShared = input.HouseholdShared;
        app.BusinessPurpose = input.BusinessPurpose;
        app.BusinessRevenueEstimate = input.BusinessPurpose ? input.BusinessRevenueEstimate : null;
        app.BusinessBasis = input.BusinessPurpose ? input.BusinessBasis?.Trim() : null;
        Touch(app, 3, null);
        db.Audit("LoanApplication.DraftSaved", app, "Step 3: income, deductions, expenses and debts");
        await db.SaveChangesAsync(ct);
        return ServiceResult<LoanApplication>.Success(app);
    }

    // Each answer starts empty. The wording version and the time are kept with the answers.
    public async Task<ServiceResult<LoanApplication>> SaveDeclarationsAsync(int customerId, int applicationId, DeclarationsInput input, CancellationToken ct)
    {
        var draft = await DraftForEditAsync(customerId, applicationId, ct);
        if (!draft.Ok) return draft;
        var app = draft.Value!;

        if (input.Adult is null || input.CourtOrder is null || input.DebtReview is null)
            return ServiceResult<LoanApplication>.Fail("Please answer every question.", 422);
        if (input.Adult != true)
            return ServiceResult<LoanApplication>.Fail("You must be 18 or older, and able to make decisions about your own money, to take a loan.", 422);
        if (!input.TruthConfirmed)
            return ServiceResult<LoanApplication>.Fail("Please confirm that what you told us is true and complete.", 422);

        app.DeclaredAdultCapacity = true;
        app.DeclaredCourtOrder = input.CourtOrder;
        app.DeclaredDebtReview = input.DebtReview;
        app.DeclarationVersion = JourneyWording.DeclarationVersion;
        app.DeclarationsAt = DateTime.UtcNow;
        app.TruthConfirmedAt = DateTime.UtcNow;
        Touch(app, 4, null);
        db.Audit("LoanApplication.DraftSaved", app, $"Step 4: declarations ({JourneyWording.DeclarationVersion})");
        await db.SaveChangesAsync(ct);
        return ServiceResult<LoanApplication>.Success(app);
    }

    public async Task<ServiceResult<DraftView>> DraftViewAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await Applications.AsNoTracking().FirstOrDefaultAsync(a => a.Id == applicationId && a.CustomerId == customerId, ct);
        if (app is null) return ServiceResult<DraftView>.Fail("Application not found.", 404);
        return ServiceResult<DraftView>.Success(await BuildDraftViewAsync(app, ct));
    }

    private static readonly DocumentType[] IncomeEvidenceTypes =
        [DocumentType.Payslip, DocumentType.BankStatement, DocumentType.ProofOfIncome, DocumentType.FinancialStatement];

    public async Task<DraftView> BuildDraftViewAsync(LoanApplication app, CancellationToken ct)
    {
        var c = app.Customer;
        var account = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.CustomerId == c.Id, ct);
        var documents = await db.CustomerDocuments.AsNoTracking().Where(d => d.CustomerId == c.Id && d.HasContent && d.Type != DocumentType.SignedAgreement)
            .OrderByDescending(d => d.UploadedAt).ToListAsync(ct);
        var missing = await MissingAsync(app, account, documents, ct);

        var personal = new PersonalView(
            c.FirstName, c.LastName, c.NationalIdNumber.Length > 4 ? new string('*', c.NationalIdNumber.Length - 4) + c.NationalIdNumber[^4..] : "****",
            account?.Email ?? c.Email, account?.Phone ?? c.Phone ?? "", account?.EmailVerifiedAt is not null, account?.PhoneVerifiedAt is not null,
            c.Employment, c.EmployerName, c.AddressLine1, c.AddressLine2, c.City, c.PostalCode);
        var finances = new FinancesView(
            app.IncomeType, app.GrossMonthlyIncome, EvidenceJson.Read<List<decimal>>(app.PayPeriodIncomesJson), app.StatutoryDeductions,
            app.DeclaredExpenses, app.DeclaredObligations, app.HouseholdShared, app.BusinessPurpose, app.BusinessRevenueEstimate, app.BusinessBasis);
        var declarations = new DeclarationsView(
            app.DeclaredAdultCapacity, app.DeclaredCourtOrder, app.DeclaredDebtReview, app.TruthConfirmedAt is not null, app.DeclarationVersion, app.DeclarationsAt);

        return new DraftView(
            app.Id, app.ApplicationNumber, app.Status, app.RequestedAmount, app.TermMonths, app.Purpose, app.LastStep, app.LastSavedAt, personal, finances,
            declarations, documents.Select(d => new DocumentSummary(d.Id, d.Type, d.FileName, d.SizeBytes, d.Status, d.UploadedAt)).ToList(), missing);
    }

    private async Task<List<MissingItem>> MissingAsync(LoanApplication app, AppUser? account, List<CustomerDocument> documents, CancellationToken ct)
    {
        var missing = new List<MissingItem>();
        var rules = await origination.LoadPricingRulesAsync(Today, ct);
        if (CheckAmount(app.LoanProduct, rules, app.RequestedAmount, app.TermMonths) is { } amountError) missing.Add(new(1, amountError));

        var c = app.Customer;
        if (string.IsNullOrWhiteSpace(c.AddressLine1) || string.IsNullOrWhiteSpace(c.City) || string.IsNullOrWhiteSpace(c.PostalCode))
            missing.Add(new(2, "Give your address."));
        if (c.Employment is EmploymentStatus.Employed or EmploymentStatus.SelfEmployed && string.IsNullOrWhiteSpace(c.EmployerName))
            missing.Add(new(2, "Give the name of your employer or business."));
        if (app.GrossMonthlyIncome <= 0m) missing.Add(new(3, "Tell us your income and expenses."));
        if (app.DeclarationsAt is null || app.DeclaredAdultCapacity != true || app.DeclaredCourtOrder is null || app.DeclaredDebtReview is null)
            missing.Add(new(4, "Answer the questions about your legal position."));
        if (app.TruthConfirmedAt is null) missing.Add(new(4, "Confirm that what you told us is true and complete."));
        if (!documents.Any(d => IncomeEvidenceTypes.Contains(d.Type))) missing.Add(new(5, "Add proof of your income, such as payslips or bank statements."));

        if (account is null) missing.Add(new(0, "You need an online account to apply."));
        else
        {
            if (account.PhoneVerifiedAt is null) missing.Add(new(0, "Verify your cell phone number."));
            if (account.EmailVerifiedAt is null) missing.Add(new(0, "Verify your email address."));
        }
        return missing;
    }

    // ---- Submitting: once only, checked again on the server ----

    public async Task<ServiceResult<LoanApplication>> SubmitAsync(int customerId, int applicationId, string? submissionKey, JourneyContext ctx, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<LoanApplication>.Fail("Application not found.", 404);

        var key = string.IsNullOrWhiteSpace(submissionKey) ? null : submissionKey.Trim();
        if (key is { Length: > 64 }) return ServiceResult<LoanApplication>.Fail("That request is not valid.", 422);

        // Sending the same request again returns the same result and changes nothing.
        if (app.Status != ApplicationStatus.Draft)
            return key is not null && app.SubmissionKey == key
                ? ServiceResult<LoanApplication>.Success(app)
                : ServiceResult<LoanApplication>.Fail("This application has already been sent. You can follow it on its status page.");

        var state = await gate.EvaluateAsync(ct);
        if (!state.CanOriginate) return ServiceResult<LoanApplication>.Fail("We are not taking applications at the moment.");

        var blocked = await CheckCanApplyAsync(customerId, app, ct);
        if (blocked is not null) return ServiceResult<LoanApplication>.Fail(blocked.Value.Message, blocked.Value.Status);

        var view = await BuildDraftViewAsync(app, ct);
        if (view.Missing.Count > 0)
            return ServiceResult<LoanApplication>.Fail($"Before you send your application: {string.Join(" ", view.Missing.Select(m => m.Message))}", 422);

        if (!ChannelPolicy.IsSelfService(app.Channel)) app.Channel = SelfServiceChannel(ctx);
        app.Status = ApplicationStatus.Submitted;
        app.SubmittedAt = DateTime.UtcNow;
        app.SubmissionKey = key ?? Guid.NewGuid().ToString("N");
        Touch(app, 6, ctx);
        db.Audit("LoanApplication.Submitted", app, $"{app.Channel}; IP {app.IpAddress}");
        await db.SaveChangesAsync(ct);

        var run = await origination.AssessAndDecideAsync(app, InsuranceCover.None, null, ct);
        await db.SaveChangesAsync(ct);

        // Fraud rules only ever send an application to a credit officer. They never decline it.
        if (fraud is not null) await fraud.CheckSubmissionAsync(app, ct);

        if (await TryCreateOfferAsync(app, run, ct) is not null) await db.SaveChangesAsync(ct);
        return ServiceResult<LoanApplication>.Success(app);
    }

    // ---- A smaller amount, when the full amount fails only on affordability ----

    public async Task<LowerAmountOffer?> TryCreateOfferAsync(LoanApplication app, AssessmentRun run, CancellationToken ct)
    {
        if (run.Result.Outcome != DecisionOutcome.Declined || run.Result.DominantReasonCode != "AFFORDABILITY_FAIL") return null;
        if (await db.LowerAmountOffers.AnyAsync(o => o.LoanApplicationId == app.Id && o.Status == OfferStatus.Offered, ct)) return null;

        AffordabilityInput? input;
        bool first;
        decimal rate;
        try
        {
            using var doc = JsonDocument.Parse(run.Assessment.InputJson);
            input = doc.RootElement.GetProperty("affordabilityInput").Deserialize<AffordabilityInput>(EvidenceJson.Options);
            first = doc.RootElement.GetProperty("pricing").GetProperty("first").GetBoolean();
            rate = doc.RootElement.GetProperty("pricing").GetProperty("rate").GetDecimal();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
        if (input is null) return null;

        var today = Today;
        var rules = await origination.LoadPricingRulesAsync(today, ct);
        var product = app.LoanProduct;
        var bands = MinimumExpenses.Parse((await parameters.GetAsync(MinimumExpensesTable, today, ct))?.Value ?? throw new ParameterMissingException(MinimumExpensesTable, today));
        var feeFree = await origination.IsFeeFreeReplacementAsync(app, today, ct);

        PricingResult Price(decimal principal) => PricingEngine.Compute(
            new PricingRequest(principal, app.TermMonths, first, rate, product.MonthlyServiceFee, today, IsReplacement: feeFree), rules);

        bool Affordable(decimal principal)
        {
            var pricing = Price(principal);
            if (!pricing.IsCompliant || pricing.Schedule.Count == 0) return false;
            var instalment = pricing.Schedule.Max(l => l.Total);
            return AffordabilityEngine.Assess(input with { ProposedInstalment = instalment }, bands).Result == AffordabilityResult.Pass;
        }

        var amount = LowerOfferCalculator.Largest(app.RequestedAmount, product.MinAmount, Affordable);
        if (amount is null) return null;

        var priced = Price(amount.Value);
        var offer = new LowerAmountOffer
        {
            LoanApplication = app, OriginalAmount = app.RequestedAmount, OfferedAmount = amount.Value, TermMonths = app.TermMonths,
            MaxAffordableInstalment = LowerOfferCalculator.MaxInstalment(run.Assessment.DiscretionaryIncome, run.Assessment.StressMarginPercent),
            MonthlyRatePercent = priced.MonthlyRatePercent, IsFirstLoanOfYear = first, InitiationFee = priced.InitiationFee,
            ServiceFeePerMonth = product.MonthlyServiceFee, VatOnFees = priced.VatOnFees, TotalInterest = priced.TotalInterest,
            TotalCostOfCredit = priced.TotalCostOfCredit, TotalRepayable = priced.TotalRepayable, FirstInstalment = priced.FirstInstalment,
            Basis = "The largest amount, in steps of R10, whose payments pass the same affordability check as your application.",
            ExpiresOn = await businessDays.AddAsync(today, await parameters.GetIntAsync(QuotationValidityBusinessDays, today, ct), ct)
        };
        db.LowerAmountOffers.Add(offer);
        db.Audit("LowerAmountOffer.Created", offer, $"{app.ApplicationNumber}: R{offer.OfferedAmount:0.00} instead of R{offer.OriginalAmount:0.00}");
        return offer;
    }

    public async Task<LowerAmountOffer?> PendingOfferAsync(int applicationId, CancellationToken ct) =>
        await db.LowerAmountOffers.Where(o => o.LoanApplicationId == applicationId && o.Status == OfferStatus.Offered && o.ExpiresOn >= Today)
            .OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id).FirstOrDefaultAsync(ct);

    // Accepting puts the new amount on the application and runs the full assessment again; only an approval of the
    // smaller amount leads to a new quotation.
    public async Task<ServiceResult<LoanApplication>> RespondToOfferAsync(int customerId, int applicationId, bool accept, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<LoanApplication>.Fail("Application not found.", 404);
        var offer = await PendingOfferAsync(applicationId, ct);
        if (offer is null || app.Status != ApplicationStatus.Declined || app.Loan is not null)
            return ServiceResult<LoanApplication>.Fail("There is no offer to answer.");

        offer.RespondedAt = DateTime.UtcNow;
        if (!accept)
        {
            offer.Status = OfferStatus.Declined;
            db.Audit("LowerAmountOffer.Declined", offer, app.ApplicationNumber);
            await db.SaveChangesAsync(ct);
            return ServiceResult<LoanApplication>.Success(app);
        }

        var gateResult = await gate.EvaluateAsync(ct);
        if (!gateResult.CanOriginate) return ServiceResult<LoanApplication>.Fail("We are not taking applications at the moment.");

        app.RequestedAmount = offer.OfferedAmount;
        var run = await origination.AssessAndDecideAsync(app, InsuranceCover.None, null, ct);
        offer.Status = run.Result.Outcome == DecisionOutcome.Declined ? OfferStatus.Lapsed : OfferStatus.Accepted;
        db.Audit(run.Result.Outcome == DecisionOutcome.Declined ? "LowerAmountOffer.Lapsed" : "LowerAmountOffer.Accepted", offer,
            $"{app.ApplicationNumber}: new amount R{offer.OfferedAmount:0.00}; decision {run.Result.Outcome}");
        await db.SaveChangesAsync(ct);

        if (run.Result.Outcome == DecisionOutcome.Declined)
            return ServiceResult<LoanApplication>.Fail("We could not confirm the smaller amount after checking again, so we cannot offer it.");
        if (run.Result.Outcome == DecisionOutcome.Approved)
        {
            var quote = await contracting.CreateQuotationAsync(app, InsuranceCover.None, ct);
            if (!quote.Ok) return ServiceResult<LoanApplication>.Fail(quote.Error!, quote.Status);
        }
        return ServiceResult<LoanApplication>.Success(app);
    }

    // ---- The status page ----

    public async Task<ServiceResult<StatusView>> StatusAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await Applications.AsNoTracking().FirstOrDefaultAsync(a => a.Id == applicationId && a.CustomerId == customerId, ct);
        if (app is null) return ServiceResult<StatusView>.Fail("Application not found.", 404);
        return ServiceResult<StatusView>.Success(await BuildStatusAsync(app, ct));
    }

    public async Task<StatusView> BuildStatusAsync(LoanApplication app, CancellationToken ct)
    {
        var today = Today;
        var latest = await db.DecisionRecords.AsNoTracking().Where(d => d.LoanApplicationId == app.Id)
            .OrderByDescending(d => d.DecidedAt).ThenByDescending(d => d.Id).FirstOrDefaultAsync(ct);
        var assessed = await db.AffordabilityAssessments.AsNoTracking().AnyAsync(a => a.LoanApplicationId == app.Id, ct);
        var offer = await db.LowerAmountOffers.AsNoTracking().Where(o => o.LoanApplicationId == app.Id && o.Status == OfferStatus.Offered && o.ExpiresOn >= today)
            .OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id).FirstOrDefaultAsync(ct);
        var quotations = await db.Quotations.AsNoTracking().Where(q => q.LoanApplicationId == app.Id).OrderByDescending(q => q.PresentedAt).ThenByDescending(q => q.Id).ToListAsync(ct);
        var open = quotations.FirstOrDefault(q => q.Status == QuotationStatus.Open && q.ExpiresOn >= today);
        var expired = open is null && quotations.Any(q => q.Status == QuotationStatus.Expired || (q.Status == QuotationStatus.Open && q.ExpiresOn < today));

        var state = ApplicationStates.Derive(new StateInput(
            app.Status, app.Loan is not null, latest?.Outcome == DecisionOutcome.Approved, assessed, offer is not null, expired));
        var days = state == ApplicationState.Referred ? await IntAsync(JourneyReferralResponseBusinessDays, 2, ct) : (int?)null;

        var reasons = await db.ReasonRequests.AsNoTracking().Where(r => r.LoanApplicationId == app.Id).OrderByDescending(r => r.RequestedAt).FirstOrDefaultAsync(ct);
        ReasonRequestView? reasonView = reasons is null ? null : new ReasonRequestView(reasons.Id, reasons.Status, reasons.DueOn, reasons.DeliveredAt, reasons.DeliveredVia,
            reasons.Status == ReasonRequestStatus.Delivered
                ? "We sent you the reason in writing."
                : $"We have your request. You will have the reason in writing by {reasons.DueOn:yyyy-MM-dd}.");

        ProgressView? progress = null;
        if (state is ApplicationState.Approved or ApplicationState.Expired or ApplicationState.Referred or ApplicationState.Signed || open is not null)
            progress = await ProgressAsync(app, open, ct);

        var agreementSigned = app.Loan is not null && await db.CreditAgreements.AsNoTracking().AnyAsync(a => a.LoanApplicationId == app.Id
            && a.Status == AgreementStatus.Signed && a.SignatureReference != null && a.EvidenceJson != null && a.DocumentHash != "", ct)
            && await db.DeliveryRecords.AsNoTracking().AnyAsync(d => d.LoanApplicationId == app.Id && d.DocumentType == Delivery.AgreementCopy, ct);

        var canWithdraw = app.Loan is null && app.Status is ApplicationStatus.Draft or ApplicationStatus.Submitted or ApplicationStatus.UnderReview or ApplicationStatus.Approved;
        var message = state == ApplicationState.Signed && !agreementSigned
            ? "Your agreement is signed. We are finishing the paperwork."
            : OutcomeMessages.For(state, days);

        return new StatusView(
            app.Id, app.ApplicationNumber, state, message, app.RequestedAmount, app.TermMonths, app.SubmittedAt, app.DecidedAt,
            state is ApplicationState.Received or ApplicationState.BeingAssessed, canWithdraw,
            app.Status == ApplicationStatus.Declined && reasons is null, reasonView,
            offer is null ? null : ToView(offer), progress, agreementSigned, app.Loan?.Id, days);
    }

    public static OfferView ToView(LowerAmountOffer o) => new(
        o.Id, o.Status, o.OriginalAmount, o.OfferedAmount, o.TermMonths, o.MonthlyRatePercent, o.InitiationFee, o.ServiceFeePerMonth, o.VatOnFees,
        o.TotalInterest, o.TotalCostOfCredit, o.TotalRepayable, o.FirstInstalment, o.ExpiresOn, o.Basis);

    private async Task<ProgressView> ProgressAsync(LoanApplication app, Quotation? open, CancellationToken ct)
    {
        var insurance = open is not null && await db.InsuranceChoices.AsNoTracking().AnyAsync(c => c.QuotationId == open.Id, ct);
        var check = open is null ? null : await db.UnderstandingChecks.AsNoTracking().Where(u => u.QuotationId == open.Id)
            .OrderByDescending(u => u.StartedAt).ThenByDescending(u => u.Id).FirstOrDefaultAsync(ct);
        var understanding = check switch
        {
            null => "NotStarted",
            { CompletedAt: null } => "InProgress",
            { Passed: true } or { StaffCleared: true } => "Passed",
            { StaffCleared: false } => "NotCleared",
            _ => "WaitingForStaff"
        };
        var marketing = await db.JourneyStepRecords.AsNoTracking().AnyAsync(s => s.LoanApplicationId == app.Id && s.Step == JourneyStep.Marketing, ct);
        var agreement = open is null ? null : await db.CreditAgreements.AsNoTracking().Where(a => a.QuotationId == open.Id && a.Status != AgreementStatus.Cancelled)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).FirstOrDefaultAsync(ct);

        var next =
            open is null ? "quotation"
            : open.ViewedInFullAt is null ? "quotation"
            : !insurance ? "insurance"
            : open.ConsumerAcceptedAt is null ? "accept"
            : understanding != "Passed" ? "understanding"
            : !marketing ? "marketing"
            : agreement is null ? "agreement"
            : "sign";
        return new ProgressView(
            open?.Id, open?.ViewedInFullAt is not null, insurance, open?.ConsumerAcceptedAt is not null, understanding, marketing, agreement?.Id,
            agreement?.ViewedInFullAt is not null, next);
    }

    // Every outcome message the consumer is shown is logged with the state it described.
    public async Task<ServiceResult<StatusView>> RecordOutcomeViewAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var status = await StatusAsync(customerId, applicationId, ct);
        if (!status.Ok) return status;

        var view = new OutcomeView
        {
            LoanApplicationId = applicationId, State = status.Value!.State.ToString(), MessageText = status.Value.Message, UserId = user.UserId,
            Channel = (channels?.Channel ?? ApplicationChannel.Website).ToString()
        };
        db.OutcomeViews.Add(view);
        db.Audit("OutcomeView.Shown", view, $"{status.Value.State} shown for {status.Value.ApplicationNumber}");
        await db.SaveChangesAsync(ct);
        return status;
    }

    public async Task<ServiceResult<LoanApplication>> WithdrawAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<LoanApplication>.Fail("Application not found.", 404);
        if (app.Status is not (ApplicationStatus.Draft or ApplicationStatus.Submitted or ApplicationStatus.UnderReview or ApplicationStatus.Approved) || app.Loan is not null)
            return ServiceResult<LoanApplication>.Fail(app.Loan is not null
                ? "You have already signed the agreement. Please contact us if you want to cancel it."
                : "This application cannot be withdrawn.");

        app.Status = ApplicationStatus.Withdrawn;
        app.WithdrawnAt = DateTime.UtcNow;
        foreach (var q in await db.Quotations.Where(q => q.LoanApplicationId == app.Id && q.Status == QuotationStatus.Open).ToListAsync(ct)) q.Status = QuotationStatus.Superseded;
        foreach (var o in await db.LowerAmountOffers.Where(o => o.LoanApplicationId == app.Id && o.Status == OfferStatus.Offered).ToListAsync(ct)) o.Status = OfferStatus.Expired;
        db.Audit("LoanApplication.Withdrawn", app, "Withdrawn by the applicant on the website");
        await db.SaveChangesAsync(ct);
        return ServiceResult<LoanApplication>.Success(app);
    }

    // ---- Reasons in writing: one action, then the letter goes out by the consumer's chosen channel ----

    public async Task<ServiceResult<ReasonRequestView>> RequestReasonsAsync(int customerId, int applicationId, CancellationToken ct)
    {
        var app = await LoadOwnAsync(customerId, applicationId, ct);
        if (app is null) return ServiceResult<ReasonRequestView>.Fail("Application not found.", 404);
        if (app.Status != ApplicationStatus.Declined) return ServiceResult<ReasonRequestView>.Fail("Reasons can only be requested for an application we declined.");

        var existing = await db.ReasonRequests.FirstOrDefaultAsync(r => r.LoanApplicationId == applicationId, ct);
        if (existing is not null)
            return ServiceResult<ReasonRequestView>.Fail(existing.Status == ReasonRequestStatus.Delivered
                ? "We have already sent you the reason in writing. If you did not get it, please contact us."
                : "We are already dealing with your request.");

        var today = Today;
        var latest = await db.DecisionRecords.AsNoTracking().Where(d => d.LoanApplicationId == applicationId)
            .OrderByDescending(d => d.DecidedAt).ThenByDescending(d => d.Id).FirstOrDefaultAsync(ct);
        var code = latest is { IsManual: true, Outcome: DecisionOutcome.Declined } && latest.DominantReasonCode != "UNDERSTANDING_NOT_CLEARED"
            ? "MANUAL_DECLINE" : latest?.DominantReasonCode ?? app.DecisionReasonCode ?? "MANUAL_DECLINE";
        var days = await IntAsync(ReasonsLetterDays, 5, ct);
        var rr = new ReasonRequest
        {
            LoanApplication = app, RequestedVia = "Website", DueOn = await businessDays.AddAsync(today, days, ct), DominantReasonCode = code
        };
        db.ReasonRequests.Add(rr);
        db.Audit("ReasonRequest.Logged", rr, $"{app.ApplicationNumber} via Website; due {rr.DueOn:yyyy-MM-dd}");
        await db.SaveChangesAsync(ct);

        // If the letter cannot be made now (for example no approved template), the request stays open for staff.
        var isTest = (await gate.EvaluateAsync(ct)).IsTest;
        var language = app.Customer.PreferredLanguage;
        var template = await templates.ResolveAsync(TemplateType.ReasonLetter, language, !isTest, ct);
        if (template is not null)
        {
            var registration = await db.LendingRegistrations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == LendingRegistration.SingletonId, ct);
            try
            {
                var letter = DocumentGenerator.ReasonLetter(app, app.Customer, company.Value, bureau.Value, registration?.RegistrationNumber, isTest, !isTest, code, language, template);
                var text = latest is { IsManual: true, Outcome: DecisionOutcome.Declined, Reason: { Length: > 0 } officer } && code == "MANUAL_DECLINE"
                    ? letter.Text.Replace(ReasonCatalogue.Plain(code, language), $"{ReasonCatalogue.Plain(code, language)} {officer}")
                    : letter.Text;
                rr.LetterText = text;
                rr.LetterHash = DocumentGenerator.Hash(text);
                rr.TemplateVersion = letter.TemplateVersion;
                rr.LetterAt = DateTime.UtcNow;
                rr.HandledBy = "system";
                var record = await delivery.SendAsync(app.Customer, app.Id, "ReasonLetter", rr.Id, rr.LetterHash,
                    $"Reasons for our decision on {app.ApplicationNumber}", text, false, ct);
                rr.DeliveredVia = record.Channel;
                rr.DeliveryProof = record.Proof;
                rr.DeliveredAt = DateTime.UtcNow;
                rr.Status = ReasonRequestStatus.Delivered;
                db.Audit("ReasonRequest.Delivered", rr, $"Sent automatically via {record.Channel}");
            }
            catch (DocumentFieldMissingException)
            {
            }
        }
        await db.SaveChangesAsync(ct);

        return ServiceResult<ReasonRequestView>.Success(new ReasonRequestView(rr.Id, rr.Status, rr.DueOn, rr.DeliveredAt, rr.DeliveredVia,
            rr.Status == ReasonRequestStatus.Delivered ? "We sent you the reason in writing." : $"We have your request. You will have the reason in writing by {rr.DueOn:yyyy-MM-dd}."));
    }

    // ---- Staff exception to the waiting period ----

    public async Task<ServiceResult<ReapplicationWaiver>> WaiveReapplicationAsync(int customerId, string? reason, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 10)
            return ServiceResult<ReapplicationWaiver>.Fail("Say why the waiting period is being waived (at least 10 characters).", 422);
        if (!await db.Customers.AnyAsync(c => c.Id == customerId, ct)) return ServiceResult<ReapplicationWaiver>.Fail("Customer not found.", 404);
        if (await db.ReapplicationWaivers.AnyAsync(w => w.CustomerId == customerId && w.UsedAt == null, ct))
            return ServiceResult<ReapplicationWaiver>.Fail("There is already an unused waiver for this customer.");

        var waiver = new ReapplicationWaiver { CustomerId = customerId, Reason = reason.Trim(), WaivedBy = user.Username };
        db.ReapplicationWaivers.Add(waiver);
        db.Audit("ReapplicationWaiver.Granted", waiver, $"Customer {customerId}", reason.Trim());
        await db.SaveChangesAsync(ct);
        return ServiceResult<ReapplicationWaiver>.Success(waiver);
    }
}
