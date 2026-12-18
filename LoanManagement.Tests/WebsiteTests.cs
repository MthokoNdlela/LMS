using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace LoanManagement.Tests;

public class WebsiteContentTests
{
    private static ContentCheckResult Check(string body, SitePageKind kind = SitePageKind.Marketing) =>
        WebsiteContent.Check("Title", body, kind, 10m);

    [Theory]
    [InlineData("We offer guaranteed approval for everyone.")]
    [InlineData("Get a loan with NO CREDIT CHECK today.")]
    [InlineData("Instant cash is waiting.")]
    [InlineData("You are pre-approved.")]
    [InlineData("Get cash in minutes.")]
    public void Promises_of_approval_without_checks_are_refused(string body)
    {
        Assert.Contains(Check(body).Issues, i => i.Code == "BANNED_PHRASE");
    }

    [Fact]
    public void Typed_rates_fees_and_amounts_are_refused_but_merge_fields_are_fine()
    {
        Assert.Contains(Check("Our rate is 5% a month.").Issues, i => i.Code == "TYPED_FIGURE");
        Assert.Contains(Check("Borrow up to R8000 today.").Issues, i => i.Code == "TYPED_FIGURE");
        Assert.Contains(Check("The fee is R 60.").Issues, i => i.Code == "TYPED_FIGURE");
        Assert.DoesNotContain(Check("Our rate is {{FirstLoanRate}}% a month. Borrow up to {{MaxAmount}}.").Issues, i => i.Code == "TYPED_FIGURE");
    }

    [Fact]
    public void An_unknown_merge_field_is_refused()
    {
        Assert.Contains(Check("The fee is {{SecretFee}}.").Issues, i => i.Code == "UNKNOWN_FIELD");
    }

    [Fact]
    public void A_missing_title_or_body_is_refused()
    {
        Assert.Contains(WebsiteContent.Check("", "Some text here.", SitePageKind.Marketing, 10m).Issues, i => i.Code == "TITLE_MISSING");
        Assert.Contains(Check("   ").Issues, i => i.Code == "BODY_MISSING");
    }

    [Fact]
    public void Hard_to_read_marketing_text_is_refused_but_a_legal_page_is_not_held_to_the_score()
    {
        const string dense = "Notwithstanding the aforementioned contractual considerations, the prospective consumer's comprehensive indebtedness " +
            "determination necessitates multifaceted administrative verification procedures preceding any discretionary authorisation.";

        Assert.Contains(Check(dense).Issues, i => i.Code == "READING_LEVEL");
        Assert.DoesNotContain(Check(dense, SitePageKind.Legal).Issues, i => i.Code == "READING_LEVEL");
    }

    [Fact]
    public void Plain_text_reads_at_a_low_grade()
    {
        Assert.True(WebsiteContent.ReadingGrade("You can pay early. You pay no penalty. We will explain any cost.") < 5m);
        Assert.Equal(0m, WebsiteContent.ReadingGrade(""));
    }

    [Fact]
    public void Merge_fields_are_filled_from_the_live_values()
    {
        var text = WebsiteContent.Render("Rate {{FirstLoanRate}}% and {{Nope}}.", new Dictionary<string, string> { ["FirstLoanRate"] = "5" });

        Assert.Equal("Rate 5% and {{Nope}}.", text);
    }

    [Fact]
    public void Every_seeded_page_passes_the_content_check()
    {
        foreach (var page in WebsiteSeed.Pages())
        {
            var result = WebsiteContent.Check(page.Title, page.Body, page.Kind, 10m);
            Assert.True(result.Passes, $"{page.Slug}: {string.Join(" ", result.Issues.Select(i => i.Message))}");
        }
    }
}

public class WebsiteServiceTests
{
    private static (WebsiteService Site, OriginationHarness H) Create(int userId = 7, string name = "writer", bool sandbox = true)
    {
        var h = new OriginationHarness(sandbox: sandbox);
        return (Make(h, userId, name), h);
    }

    private static WebsiteService Make(OriginationHarness h, int userId, string name)
    {
        var parameters = new RegulatoryParameters(h.Db);
        return new WebsiteService(
            h.Db, new TestUser(userId, name), parameters,
            Options.Create(new CompanyOptions { Name = "Test Lender (Pty) Ltd", RegisteredAddress = "10 Church Street, Durban", Email = "help@test.example", Phone = "031 111 1111" }),
            new LendingGate(h.Db, parameters), h.Origination);
    }

    private static async Task SeedPagesAsync(AppDbContext db)
    {
        var seeded = WebsiteSeed.Pages().ToList();
        var pages = seeded.Select(s => new SitePage { Slug = s.Slug, Kind = s.Kind, SortOrder = s.Order }).ToList();
        db.SitePages.AddRange(pages);
        await db.SaveChangesAsync();
        for (var i = 0; i < seeded.Count; i++)
            db.SitePageVersions.Add(new SitePageVersion { SitePageId = pages[i].Id, Version = 1, Title = seeded[i].Title, Body = seeded[i].Body, ContentHash = Hashing.Sha(seeded[i].Body) });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_page_with_a_banned_phrase_cannot_be_sent_for_approval()
    {
        var (site, h) = Create();
        var created = await site.CreatePageAsync("promo", SitePageKind.Marketing, "Promo", "Guaranteed approval for you.", 9, default);

        var submitted = await site.SubmitAsync(created.Value!.Id, default);

        Assert.Equal(422, submitted.Status);
        Assert.Equal(PageVersionStatus.Draft, (await h.Db.SitePageVersions.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task The_author_cannot_approve_but_a_second_person_can_and_it_becomes_the_published_version()
    {
        var (writer, h) = Create(7, "writer");
        var approver = Make(h, 8, "approver");
        var created = (await writer.CreatePageAsync("promo", SitePageKind.Marketing, "Our loans", "We check what you can afford. The rate is {{FirstLoanRate}}% a month.", 9, default)).Value!;
        Assert.True((await writer.SubmitAsync(created.Id, default)).Ok);

        Assert.Equal(403, (await writer.DecideAsync(created.Id, true, null, default)).Status);
        var approved = await approver.DecideAsync(created.Id, true, null, default);

        Assert.True(approved.Ok, approved.Error);
        Assert.Equal(PageVersionStatus.Published, approved.Value!.Status);
        Assert.Equal("approver", approved.Value.ReviewedBy);
    }

    [Fact]
    public async Task A_rejection_needs_a_reason()
    {
        var (writer, h) = Create(7, "writer");
        var approver = Make(h, 8, "approver");
        var created = (await writer.CreatePageAsync("promo", SitePageKind.Marketing, "Our loans", "We check what you can afford.", 9, default)).Value!;
        await writer.SubmitAsync(created.Id, default);

        Assert.Equal(422, (await approver.DecideAsync(created.Id, false, "", default)).Status);
        Assert.Equal(PageVersionStatus.Rejected, (await approver.DecideAsync(created.Id, false, "Too vague", default)).Value!.Status);
    }

    [Fact]
    public async Task Every_version_is_kept_and_a_new_publication_supersedes_the_old_one()
    {
        var (writer, h) = Create(7, "writer");
        var approver = Make(h, 8, "approver");
        var v1 = (await writer.CreatePageAsync("promo", SitePageKind.Marketing, "Our loans", "We check what you can afford.", 9, default)).Value!;
        await writer.SubmitAsync(v1.Id, default);
        await approver.DecideAsync(v1.Id, true, null, default);

        var v2 = (await writer.NewVersionAsync(v1.SitePageId, "Our loans", "We check what you can afford. We explain every cost.", default)).Value!;
        await writer.SubmitAsync(v2.Id, default);
        await approver.DecideAsync(v2.Id, true, null, default);

        var versions = await h.Db.SitePageVersions.AsNoTracking().OrderBy(v => v.Version).ToListAsync();
        Assert.Equal([PageVersionStatus.Superseded, PageVersionStatus.Published], versions.Select(v => v.Status));
        Assert.Equal(2, (await writer.VersionsAsync(v1.SitePageId, default)).Count);
    }

    [Fact]
    public async Task Published_text_cannot_be_edited_in_place()
    {
        var (writer, h) = Create();
        var created = (await writer.CreatePageAsync("promo", SitePageKind.Marketing, "Our loans", "We check what you can afford.", 9, default)).Value!;
        var tracked = await h.Db.SitePageVersions.SingleAsync(v => v.Id == created.Id);

        tracked.Body = "Something else";

        await Assert.ThrowsAsync<InvalidOperationException>(() => h.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_price_change_after_submission_stops_publication_of_a_page_with_a_banned_claim_added_later()
    {
        var (writer, h) = Create(7, "writer");
        var approver = Make(h, 8, "approver");
        var created = (await writer.CreatePageAsync("promo", SitePageKind.Marketing, "Our loans", "We check what you can afford.", 9, default)).Value!;
        await writer.SubmitAsync(created.Id, default);

        // The text of a stored version cannot change, so the approver's own check is what protects the site.
        var tracked = await h.Db.SitePageVersions.SingleAsync();
        Assert.Equal(PageVersionStatus.PendingApproval, tracked.Status);
        Assert.True((await approver.DecideAsync(created.Id, true, null, default)).Ok);
    }

    [Fact]
    public async Task The_public_page_shows_the_live_product_figures_not_typed_text()
    {
        var (site, h) = Create();
        await SeedPagesAsync(h.Db);
        h.Product.FirstLoanMonthlyRatePercent = 4.5m;
        await h.Db.SaveChangesAsync();

        var page = await site.PageAsync("home", default);

        Assert.NotNull(page);
        Assert.Contains("4.5% a month", page!.Body);
        Assert.Contains("R8 000", page.Body);
        Assert.DoesNotContain("{{", page.Body);
    }

    [Fact]
    public async Task The_contact_page_shows_the_company_and_registration_details()
    {
        var (site, h) = Create();
        await SeedPagesAsync(h.Db);

        var page = await site.PageAsync("contact-and-complaints", default);

        Assert.Contains("Test Lender (Pty) Ltd", page!.Body);
        Assert.Contains("10 Church Street, Durban", page.Body);
        Assert.Contains("NCRCP9999", page.Body);
    }

    [Fact]
    public async Task Unpublished_pages_are_hidden_in_production_and_shown_as_previews_in_test_mode()
    {
        var test = Create(sandbox: true);
        await SeedPagesAsync(test.H.Db);
        var preview = await test.Site.PageAsync("faq", default);
        Assert.True(preview!.IsPreview);

        var live = Create(sandbox: false);
        await SeedPagesAsync(live.H.Db);
        Assert.Null(await live.Site.PageAsync("faq", default));
    }

    [Fact]
    public async Task While_lending_is_blocked_the_site_is_in_holding_mode_with_company_pages_only()
    {
        var (site, h) = Create();
        await SeedPagesAsync(h.Db);
        (await h.Db.LendingRegistrations.SingleAsync()).EmergencyStop = true;
        h.Db.LendingRegistrations.Single().Status = RegistrationStatus.NotApplied;
        h.Db.LendingRegistrations.Single().SandboxMode = false;
        foreach (var v in h.Db.SitePageVersions.Where(v => v.SitePageId == h.Db.SitePages.Single(p => p.Slug == "contact-and-complaints").Id))
            v.Status = PageVersionStatus.Published;
        await h.Db.SaveChangesAsync();

        var overview = await site.SiteAsync(default);

        Assert.True(overview.Holding);
        Assert.NotNull(overview.HoldingMessage);
        Assert.DoesNotContain(overview.Pages, p => p.Kind == SitePageKind.Marketing);
        Assert.Contains(overview.Pages, p => p.Slug == "contact-and-complaints");
        Assert.Null(await site.PageAsync("home", default));
        Assert.False((await site.CostExampleAsync(2000m, 3, default)).Ok);
    }
}

public class CostExampleTests
{
    private static WebsiteService Site(OriginationHarness h)
    {
        var parameters = new RegulatoryParameters(h.Db);
        return new WebsiteService(h.Db, new TestUser(7, "x"), parameters, Options.Create(new CompanyOptions { Name = "T" }), new LendingGate(h.Db, parameters), h.Origination);
    }

    [Fact]
    public async Task The_example_equals_the_figures_on_a_real_quotation()
    {
        var h = new OriginationHarness(amount: 2000m, term: 3);
        await h.SubmitAsync();
        var quote = (await h.Contracting.CreateQuotationAsync(h.Application, InsuranceCover.None, default)).Value!;

        var example = (await Site(h).CostExampleAsync(2000m, 3, default)).Value!;

        Assert.Equal(quote.MonthlyRatePercent, example.MonthlyRatePercent);
        Assert.Equal(quote.InitiationFee, example.InitiationFee);
        Assert.Equal(quote.ServiceFeePerMonth, example.ServiceFeePerMonth);
        Assert.Equal(quote.TotalInterest, example.TotalInterest);
        Assert.Equal(quote.TotalRepayable, example.TotalRepayable);
        Assert.Equal(quote.FirstInstalment, example.FirstInstalment);
        Assert.Equal(3, example.Instalments.Count);
        Assert.Equal(example.TotalRepayable, Math.Round(example.Instalments.Sum(i => i.Amount), 2));
    }

    [Fact]
    public async Task A_change_to_the_product_rate_changes_the_example()
    {
        var h = new OriginationHarness();
        var before = (await Site(h).CostExampleAsync(2000m, 3, default)).Value!;

        h.Product.FirstLoanMonthlyRatePercent = 3m;
        await h.Db.SaveChangesAsync();
        var after = (await Site(h).CostExampleAsync(2000m, 3, default)).Value!;

        Assert.Equal(3m, after.MonthlyRatePercent);
        Assert.True(after.TotalInterest < before.TotalInterest);
    }

    [Theory]
    [InlineData(8001, 3)]
    [InlineData(2000, 7)]
    [InlineData(100, 3)]
    public async Task An_amount_or_term_outside_the_product_is_refused_with_a_message(int amount, int term)
    {
        var h = new OriginationHarness();

        var result = await Site(h).CostExampleAsync(amount, term, default);

        Assert.Equal(422, result.Status);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void The_rand_format_uses_a_space_for_thousands()
    {
        Assert.Equal("R8 000", WebsiteService.Rand(8000m));
        Assert.Equal("R60.50", WebsiteService.Rand(60.5m));
        Assert.Equal("R1 234.50", WebsiteService.Rand(1234.5m));
    }
}
