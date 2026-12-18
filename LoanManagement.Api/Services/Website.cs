using System.Globalization;
using System.Text.Json;
using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Api.Services;

public record PublicPage(string Slug, string Title, SitePageKind Kind, string Body, int Version, DateTime? PublishedAt, bool IsPreview);
public record PublicPageLink(string Slug, string Title, SitePageKind Kind);
public record PublicSite(
    string CompanyName, string RegisteredAddress, string Email, string Phone, RegistrationStatus RegistrationStatus,
    string? RegistrationNumber, bool IsRegistered, bool Holding, bool IsTest, string? HoldingMessage, IReadOnlyList<PublicPageLink> Pages,
    decimal MaxAmount, int MaxTermMonths);

public record CostInstalment(int Number, DateOnly DueDate, decimal Amount);
public record CostExample(
    decimal Amount, int TermMonths, decimal MonthlyRatePercent, decimal AnnualEquivalentPercent, decimal InitiationFee, decimal ServiceFeePerMonth,
    decimal VatOnFees, decimal TotalInterest, decimal TotalCostOfCredit, decimal TotalRepayable, decimal FirstInstalment,
    IReadOnlyList<CostInstalment> Instalments, string RuleVersion, string Note, DateOnly CalculatedOn, bool IsTest);

public record PageVersionView(SitePageVersion Version, IReadOnlyList<ContentIssue> Issues);
public record SitePageView(SitePage Page, string? Title, SitePageVersion? Published, SitePageVersion? Latest, int Versions);

// Requirement 10.1: the public pages are advertisements. Their text is checked before it can be published, a second
// person approves it, every version is kept, and the figures on the site are always the live ones.
public class WebsiteService(
    AppDbContext db, ICurrentUser user, IRegulatoryParameters parameters, IOptions<CompanyOptions> company, ILendingGate gate, IOrigination origination)
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task<decimal> MaxGradeAsync(CancellationToken ct) =>
        decimal.TryParse((await parameters.GetAsync(ParameterKeys.WebsiteMaxReadingGrade, Today, ct))?.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var g) && g > 0
            ? g : WebsiteContent.DefaultMaxReadingGrade;

    public async Task<ContentCheckResult> CheckAsync(string title, string body, SitePageKind kind, CancellationToken ct) =>
        WebsiteContent.Check(title, body, kind, await MaxGradeAsync(ct));

    // ---- Editing and approval (staff) ----

    public async Task<List<SitePageView>> ListAsync(CancellationToken ct)
    {
        var pages = await db.SitePages.AsNoTracking().OrderBy(p => p.SortOrder).ThenBy(p => p.Slug).ToListAsync(ct);
        var versions = await db.SitePageVersions.AsNoTracking().OrderBy(v => v.Version).ToListAsync(ct);
        return pages.Select(p =>
        {
            var mine = versions.Where(v => v.SitePageId == p.Id).ToList();
            var latest = mine.LastOrDefault();
            return new SitePageView(p, latest?.Title, mine.LastOrDefault(v => v.Status == PageVersionStatus.Published), latest, mine.Count);
        }).ToList();
    }

    public async Task<List<PageVersionView>> VersionsAsync(int pageId, CancellationToken ct) =>
        (await db.SitePageVersions.AsNoTracking().Where(v => v.SitePageId == pageId).OrderByDescending(v => v.Version).ToListAsync(ct))
        .Select(v => new PageVersionView(v, ReadIssues(v.CheckJson))).ToList();

    private static List<ContentIssue> ReadIssues(string json)
    {
        try { return JsonSerializer.Deserialize<List<ContentIssue>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    private SitePageVersion NewVersion(int pageId, int number, string title, string body, ContentCheckResult check) => new()
    {
        SitePageId = pageId, Version = number, Title = title.Trim(), Body = body.Trim(), ContentHash = Hashing.Sha($"{title.Trim()}\n{body.Trim()}"),
        CheckJson = JsonSerializer.Serialize(check.Issues, Json), ReadingGrade = check.ReadingGrade, Author = user.Username, AuthorUserId = user.UserId
    };

    public async Task<ServiceResult<SitePageVersion>> CreatePageAsync(string slug, SitePageKind kind, string title, string body, int sortOrder, CancellationToken ct)
    {
        slug = slug.Trim().ToLowerInvariant();
        if (!System.Text.RegularExpressions.Regex.IsMatch(slug, @"^[a-z0-9]+(-[a-z0-9]+)*$"))
            return ServiceResult<SitePageVersion>.Fail("The address of a page can only use lower case letters, numbers and dashes.", 422);
        if (await db.SitePages.AnyAsync(p => p.Slug == slug, ct)) return ServiceResult<SitePageVersion>.Fail("A page with that address already exists.");

        var page = new SitePage { Slug = slug, Kind = kind, SortOrder = sortOrder };
        db.SitePages.Add(page);
        await db.SaveChangesAsync(ct);

        var version = NewVersion(page.Id, 1, title, body, await CheckAsync(title, body, kind, ct));
        db.SitePageVersions.Add(version);
        db.Audit("SitePage.Created", page, $"{slug}: {title}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<SitePageVersion>.Success(version);
    }

    // Saving never edits an earlier version. An unfinished draft that is replaced is marked superseded.
    public async Task<ServiceResult<SitePageVersion>> NewVersionAsync(int pageId, string title, string body, CancellationToken ct)
    {
        var page = await db.SitePages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == pageId, ct);
        if (page is null) return ServiceResult<SitePageVersion>.Fail("Page does not exist.", 404);

        var versions = await db.SitePageVersions.Where(v => v.SitePageId == pageId).ToListAsync(ct);
        foreach (var open in versions.Where(v => v.Status is PageVersionStatus.Draft or PageVersionStatus.PendingApproval))
        {
            open.Status = PageVersionStatus.Superseded;
            open.SupersededAt = DateTime.UtcNow;
        }

        var version = NewVersion(pageId, versions.Max(v => (int?)v.Version) + 1 ?? 1, title, body, await CheckAsync(title, body, page.Kind, ct));
        db.SitePageVersions.Add(version);
        db.Audit("SitePage.VersionSaved", page, $"{page.Slug} v{version.Version}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<SitePageVersion>.Success(version);
    }

    // A version with any content problem cannot be sent for approval.
    public async Task<ServiceResult<SitePageVersion>> SubmitAsync(int versionId, CancellationToken ct)
    {
        var version = await db.SitePageVersions.FirstOrDefaultAsync(v => v.Id == versionId, ct);
        if (version is null) return ServiceResult<SitePageVersion>.Fail("Version does not exist.", 404);
        if (version.Status != PageVersionStatus.Draft) return ServiceResult<SitePageVersion>.Fail("Only a draft can be sent for approval.");

        var page = await db.SitePages.AsNoTracking().FirstAsync(p => p.Id == version.SitePageId, ct);
        var check = await CheckAsync(version.Title, version.Body, page.Kind, ct);
        if (!check.Passes)
            return ServiceResult<SitePageVersion>.Fail($"The page cannot be sent for approval: {string.Join(" ", check.Issues.Select(i => i.Message))}", 422);

        version.Status = PageVersionStatus.PendingApproval;
        version.SubmittedAt = DateTime.UtcNow;
        db.Audit("SitePage.Submitted", page, $"{page.Slug} v{version.Version}");
        await db.SaveChangesAsync(ct);
        return ServiceResult<SitePageVersion>.Success(version);
    }

    // The approver is someone other than the author. The check runs again, because a parameter may have changed.
    public async Task<ServiceResult<SitePageVersion>> DecideAsync(int versionId, bool approve, string? note, CancellationToken ct)
    {
        var version = await db.SitePageVersions.FirstOrDefaultAsync(v => v.Id == versionId, ct);
        if (version is null) return ServiceResult<SitePageVersion>.Fail("Version does not exist.", 404);
        if (version.Status != PageVersionStatus.PendingApproval) return ServiceResult<SitePageVersion>.Fail("This version is not waiting for approval.");
        if (version.AuthorUserId is not null && version.AuthorUserId == user.UserId)
            return ServiceResult<SitePageVersion>.Fail("A different person must approve a page you wrote.", 403);
        if (!approve && string.IsNullOrWhiteSpace(note)) return ServiceResult<SitePageVersion>.Fail("Say why the page was rejected.", 422);

        var page = await db.SitePages.FirstAsync(p => p.Id == version.SitePageId, ct);
        version.ReviewedBy = user.Username;
        version.ReviewedAt = DateTime.UtcNow;
        version.ReviewNote = note?.Trim();

        if (!approve)
        {
            version.Status = PageVersionStatus.Rejected;
            db.Audit("SitePage.Rejected", page, $"{page.Slug} v{version.Version}", note);
            await db.SaveChangesAsync(ct);
            return ServiceResult<SitePageVersion>.Success(version);
        }

        var check = await CheckAsync(version.Title, version.Body, page.Kind, ct);
        if (!check.Passes)
            return ServiceResult<SitePageVersion>.Fail($"The page cannot be published: {string.Join(" ", check.Issues.Select(i => i.Message))}", 422);

        foreach (var old in await db.SitePageVersions.Where(v => v.SitePageId == page.Id && v.Status == PageVersionStatus.Published).ToListAsync(ct))
        {
            old.Status = PageVersionStatus.Superseded;
            old.SupersededAt = DateTime.UtcNow;
        }
        version.Status = PageVersionStatus.Published;
        version.PublishedAt = DateTime.UtcNow;
        db.Audit("SitePage.Published", page, $"{page.Slug} v{version.Version}; hash {version.ContentHash[..12]}", note);
        await db.SaveChangesAsync(ct);
        return ServiceResult<SitePageVersion>.Success(version);
    }

    // ---- What the public sees ----

    private async Task<Dictionary<string, string>> MergeValuesAsync(CancellationToken ct)
    {
        var product = await db.LoanProducts.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        var registration = await db.LendingRegistrations.AsNoTracking().FirstOrDefaultAsync(ct);
        var c = company.Value;
        var values = new Dictionary<string, string>
        {
            ["CompanyName"] = c.Name, ["RegisteredAddress"] = c.RegisteredAddress, ["ContactEmail"] = c.Email, ["ContactPhone"] = c.Phone,
            ["RegistrationNumber"] = registration?.RegistrationNumber ?? "not yet registered"
        };
        if (product is not null)
        {
            values["FirstLoanRate"] = Rate(product.FirstLoanMonthlyRatePercent);
            values["SubsequentLoanRate"] = Rate(product.SubsequentLoanMonthlyRatePercent);
            values["ServiceFee"] = Rand(product.MonthlyServiceFee);
            values["MinAmount"] = Rand(product.MinAmount);
            values["MaxAmount"] = Rand(product.MaxAmount);
            values["MaxTerm"] = product.MaxTermMonths.ToString(CultureInfo.InvariantCulture);
        }
        return values;
    }

    private static string Rate(decimal r) => r.ToString("0.##", CultureInfo.InvariantCulture);

    // South African style: R8 000, or R60.50 when there are cents.
    public static string Rand(decimal value) => "R" + (value % 1 == 0
        ? value.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', ' ')
        : value.ToString("#,0.00", CultureInfo.InvariantCulture).Replace(',', ' '));

    public async Task<PublicSite> SiteAsync(CancellationToken ct)
    {
        var state = await gate.EvaluateAsync(ct);
        var c = company.Value;
        var holding = !state.CanOriginate;
        var pages = await LinksAsync(holding, state.IsTest, ct);
        var product = await db.LoanProducts.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        var rules = await origination.LoadPricingRulesAsync(Today, ct);

        return new PublicSite(
            c.Name, c.RegisteredAddress, c.Email, c.Phone, state.RegistrationStatus, state.RegistrationNumber,
            state.RegistrationStatus == RegistrationStatus.Registered, holding, state.IsTest,
            holding ? "We are not taking applications at the moment. You can still read about us and contact us below." : null,
            pages, Math.Min(product?.MaxAmount ?? rules.ShortTermMaxPrincipal, rules.ShortTermMaxPrincipal),
            Math.Min(product?.MaxTermMonths ?? rules.ShortTermMaxTermMonths, rules.ShortTermMaxTermMonths));
    }

    // In holding mode only company information and legal pages are listed. In test mode an unapproved draft stands in
    // for a page that has not been published yet, so the site can be seen before launch.
    private async Task<List<PublicPageLink>> LinksAsync(bool holding, bool test, CancellationToken ct)
    {
        var pages = await db.SitePages.AsNoTracking().Where(p => p.IsActive && (!holding || p.Kind != SitePageKind.Marketing))
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Slug).ToListAsync(ct);
        var versions = await db.SitePageVersions.AsNoTracking().ToListAsync(ct);
        var links = new List<PublicPageLink>();
        foreach (var p in pages)
            if (Pick(versions.Where(v => v.SitePageId == p.Id), test) is { } v) links.Add(new PublicPageLink(p.Slug, v.Title, p.Kind));
        return links;
    }

    private static SitePageVersion? Pick(IEnumerable<SitePageVersion> versions, bool test) =>
        versions.Where(v => v.Status == PageVersionStatus.Published).OrderByDescending(v => v.Version).FirstOrDefault()
        ?? (test ? versions.Where(v => v.Status is PageVersionStatus.Draft or PageVersionStatus.PendingApproval).OrderByDescending(v => v.Version).FirstOrDefault() : null);

    public async Task<PublicPage?> PageAsync(string slug, CancellationToken ct)
    {
        var state = await gate.EvaluateAsync(ct);
        var page = await db.SitePages.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug.ToLowerInvariant() && p.IsActive, ct);
        if (page is null || (!state.CanOriginate && page.Kind == SitePageKind.Marketing)) return null;

        var version = Pick(await db.SitePageVersions.AsNoTracking().Where(v => v.SitePageId == page.Id).ToListAsync(ct), state.IsTest);
        if (version is null) return null;

        var body = WebsiteContent.Render(version.Body, await MergeValuesAsync(ct));
        return new PublicPage(page.Slug, version.Title, page.Kind, body, version.Version, version.PublishedAt, version.Status != PageVersionStatus.Published);
    }

    // The example on the cost page and in the calculator. It is worked out by the same pricing service as the quotation.
    public async Task<ServiceResult<CostExample>> CostExampleAsync(decimal amount, int termMonths, CancellationToken ct)
    {
        var state = await gate.EvaluateAsync(ct);
        if (!state.CanOriginate) return ServiceResult<CostExample>.Fail("We are not taking applications at the moment, so we cannot show a cost example.");

        var today = Today;
        var rules = await origination.LoadPricingRulesAsync(today, ct);
        var maxAmount = rules.ShortTermMaxPrincipal;
        var maxTerm = rules.ShortTermMaxTermMonths;
        if (amount > maxAmount || termMonths > maxTerm)
            return ServiceResult<CostExample>.Fail($"You can borrow up to {Rand(maxAmount)} for up to {maxTerm} months with us.", 422);

        var product = await db.LoanProducts.AsNoTracking()
            .Where(p => p.IsActive && p.MinAmount <= amount && p.MaxAmount >= amount && p.MinTermMonths <= termMonths && p.MaxTermMonths >= termMonths)
            .OrderBy(p => p.Id).FirstOrDefaultAsync(ct);
        if (product is null) return ServiceResult<CostExample>.Fail("We do not offer a loan for that amount and term. Change the amount or the term.", 422);

        var pricing = PricingEngine.Compute(
            new PricingRequest(amount, termMonths, true, product.FirstLoanMonthlyRatePercent, product.MonthlyServiceFee, today), rules);
        if (!pricing.IsCompliant) return ServiceResult<CostExample>.Fail("We cannot show a cost example for that choice right now.");

        return ServiceResult<CostExample>.Success(new CostExample(
            pricing.Principal, pricing.TermMonths, pricing.MonthlyRatePercent, pricing.AnnualEquivalentPercent, pricing.InitiationFee,
            product.MonthlyServiceFee, pricing.VatOnFees, pricing.TotalInterest, pricing.TotalCostOfCredit, pricing.TotalRepayable, pricing.FirstInstalment,
            pricing.Schedule.Select(l => new CostInstalment(l.Number, l.DueDate, l.Total)).ToList(), PricingEngine.RuleVersion,
            "This is an example for a first loan. Your own offer is only final after we have checked what you can afford and sent you a quotation.",
            today, state.IsTest));
    }
}
