using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LoanManagement.Api.Controllers;

// Requirement 10.1: what a visitor sees before signing in. No sign-in is needed, and nothing here shows personal data.
[ApiController]
[AllowAnonymous]
[EnableRateLimiting("public")]
[Route("api/public")]
public class PublicController(WebsiteService site) : ControllerBase
{
    [HttpGet("site")]
    public async Task<ActionResult<PublicSite>> Site(CancellationToken ct)
    {
        NoStore();
        return await site.SiteAsync(ct);
    }

    [HttpGet("pages/{slug}")]
    public async Task<ActionResult<PublicPage>> Page(string slug, CancellationToken ct)
    {
        NoStore();
        return await site.PageAsync(slug, ct) is { } page ? page : NotFound();
    }

    // The figures come from the pricing service, never from text on the page.
    [HttpGet("cost-example")]
    public async Task<ActionResult<CostExample>> CostExample([FromQuery] decimal amount, [FromQuery] int termMonths, CancellationToken ct)
    {
        NoStore();
        if (amount <= 0 || termMonths <= 0) return Problem(statusCode: StatusCodes.Status422UnprocessableEntity, detail: "Choose an amount and a number of months.");
        var result = await site.CostExampleAsync(amount, termMonths, ct);
        return result.Ok ? result.Value! : Problem(statusCode: result.Status, detail: result.Error);
    }

    // What each channel may do (requirement 10.15). Clients read this to know what to offer; the services enforce it anyway.
    [HttpGet("channels")]
    public ActionResult Channels() => Ok(new
    {
        header = ChannelContext.Header,
        defaultChannel = ApplicationChannel.Website,
        note = "Send the channel in the X-Channel header. Services refuse any action the channel is not configured to perform.",
        channels = Services.Nca.ChannelPolicy.All
    });

    private void NoStore() => Response.Headers.CacheControl = "no-store";
}

public record SitePageRequest(string Slug, SitePageKind Kind, string Title, string Body, int SortOrder);
public record SiteVersionRequest(string Title, string Body);
public record SiteCheckRequest(string Title, string Body, SitePageKind Kind);
public record SiteDecisionRequest(bool Approve, string? Note);

// The content workflow for the public pages: check, send for approval, a different person publishes, every version kept.
[Route("api/site-pages")]
public class SitePagesController(WebsiteService site) : ApiControllerBase
{
    [Authorize(Roles = Roles.Staff)]
    [HttpGet]
    public async Task<ActionResult> List(CancellationToken ct) => Ok(await site.ListAsync(ct));

    [Authorize(Roles = Roles.Staff)]
    [HttpGet("{id:int}/versions")]
    public async Task<ActionResult> Versions(int id, CancellationToken ct) => Ok(await site.VersionsAsync(id, ct));

    // A dry run for the editor: what the check would say about this text.
    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("check")]
    public async Task<ActionResult> Check(SiteCheckRequest request, CancellationToken ct)
    {
        var result = await site.CheckAsync(request.Title, request.Body, request.Kind, ct);
        return Ok(new { passes = result.Passes, readingGrade = result.ReadingGrade, issues = result.Issues });
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost]
    public async Task<ActionResult> Create(SitePageRequest request, CancellationToken ct) =>
        FromResult(await site.CreatePageAsync(request.Slug, request.Kind, request.Title, request.Body, request.SortOrder, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("{id:int}/versions")]
    public async Task<ActionResult> NewVersion(int id, SiteVersionRequest request, CancellationToken ct) =>
        FromResult(await site.NewVersionAsync(id, request.Title, request.Body, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("versions/{versionId:int}/submit")]
    public async Task<ActionResult> Submit(int versionId, CancellationToken ct) => FromResult(await site.SubmitAsync(versionId, ct));

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("versions/{versionId:int}/decide")]
    public async Task<ActionResult> Decide(int versionId, SiteDecisionRequest request, CancellationToken ct) =>
        FromResult(await site.DecideAsync(versionId, request.Approve, request.Note, ct));
}
