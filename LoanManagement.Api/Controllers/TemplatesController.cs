using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// The template library (requirements 5.2 and 5.3). Template text is never edited: a change is a new version that
// is screened for unlawful wording and approved by a different person after a plain language review.
[Authorize(Roles = Roles.Staff)]
[Route("api/templates")]
public class TemplatesController(AppDbContext db, ICurrentUser user, IRegulatoryParameters parameters) : ApiControllerBase
{
    [HttpGet("fields")]
    public ActionResult<object> Fields() => Ok(new
    {
        Types = TemplateFields.Required.Keys.Select(t => new TemplateFieldsResponse(t, TemplateFields.Required[t], TemplateFields.Optional[t])),
        PlainLanguageChecklist = PlainLanguage.Checklist,
        Syntax = "Write a merge field as {{FieldName}}."
    });

    [HttpGet]
    public async Task<ActionResult<IEnumerable<TemplateResponse>>> GetAll(CancellationToken ct)
    {
        var interval = await ReviewIntervalAsync(ct);
        var today = Today;
        var templates = await db.DocumentTemplates.AsNoTracking()
            .OrderBy(t => t.Type).ThenBy(t => t.Language).ThenByDescending(t => t.Version).ToListAsync(ct);
        return Ok(templates.Select(t => TemplateResponse.From(t, interval, today)));
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost]
    public async Task<ActionResult<TemplateResponse>> Create(TemplateRequest request, CancellationToken ct)
    {
        var type = request.Type!.Value;
        var problems = TemplateEngine.Validate(type, request.Body);
        if (problems.Count > 0) return Invalid(nameof(request.Body), string.Join(" ", problems));

        var language = request.Language.Trim().ToLowerInvariant();
        var version = (await db.DocumentTemplates.Where(t => t.Type == type && t.Language == language).MaxAsync(t => (int?)t.Version, ct) ?? 0) + 1;
        var template = new DocumentTemplate
        {
            Type = type, Language = language, Version = version, Name = request.Name.Trim(), Body = request.Body.Replace("\r\n", "\n"),
            CreatedBy = user.Username, CreatedByUserId = user.UserId,
            ClauseScanJson = EvidenceJson.Write(ProhibitedClauses.Scan(request.Body))
        };
        db.DocumentTemplates.Add(template);
        db.Audit("DocumentTemplate.Created", template, $"{type} {language} v{version}; {ProhibitedClauses.Scan(request.Body).Count} wording flag(s)");
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetAll), TemplateResponse.From(template, await ReviewIntervalAsync(ct), Today));
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("{id:int}/approve")]
    public async Task<ActionResult<TemplateResponse>> Approve(int id, TemplateApprovalRequest request, CancellationToken ct)
    {
        var template = await db.DocumentTemplates.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (template is null) return NotFound();
        if (template.Status != TemplateStatus.Draft) return ConflictProblem("Only a draft version can be approved.");
        if (template.CreatedByUserId is not null && template.CreatedByUserId == user.UserId)
            return ConflictProblem("A template must be approved by a different user from its author.");

        if (request.PlainLanguage.Length != PlainLanguage.Checklist.Length || request.PlainLanguage.Any(x => !x))
            return Invalid(nameof(request.PlainLanguage), "Every item of the plain language checklist must be confirmed.");

        // The wording is screened again at approval, in case the registry has grown since the draft was written.
        var hits = ProhibitedClauses.Scan(template.Body);
        if (hits.Count > 0)
            return ConflictProblem($"This template contains wording that may be unlawful: {string.Join("; ", hits.Select(h => $"{h.Description} (\"{h.Match}\")"))}.");
        var problems = TemplateEngine.Validate(template.Type, template.Body);
        if (problems.Count > 0) return ConflictProblem(string.Join(" ", problems));

        foreach (var earlier in await db.DocumentTemplates
                     .Where(t => t.Type == template.Type && t.Language == template.Language && t.Status == TemplateStatus.Approved).ToListAsync(ct))
            earlier.Status = TemplateStatus.Retired;

        template.Status = TemplateStatus.Approved;
        template.EffectiveFrom = request.EffectiveFrom;
        template.ReviewedBy = user.Username;
        template.ReviewedAt = DateTime.UtcNow;
        template.ReviewNote = request.Note?.Trim();
        template.PlainLanguageJson = EvidenceJson.Write(PlainLanguage.Checklist.Select((item, i) => new { item, confirmed = request.PlainLanguage[i] }));
        template.ClauseScanJson = EvidenceJson.Write(hits);
        db.Audit("DocumentTemplate.Approved", template, $"{template.Type} {template.Language} v{template.Version} from {request.EffectiveFrom:yyyy-MM-dd}", request.Note);
        await db.SaveChangesAsync(ct);
        return TemplateResponse.From(template, await ReviewIntervalAsync(ct), Today);
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("{id:int}/retire")]
    public async Task<ActionResult<TemplateResponse>> Retire(int id, CancellationToken ct)
    {
        var template = await db.DocumentTemplates.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (template is null) return NotFound();

        template.Status = TemplateStatus.Retired;
        db.Audit("DocumentTemplate.Retired", template, $"{template.Type} {template.Language} v{template.Version}");
        await db.SaveChangesAsync(ct);
        return TemplateResponse.From(template, await ReviewIntervalAsync(ct), Today);
    }

    // The same wording check for any supplementary form or document the company would ask a consumer to sign.
    [HttpPost("screen")]
    public ActionResult<IReadOnlyList<ClauseHit>> Screen(ScreenRequest request) => Ok(ProhibitedClauses.Scan(request.Text));

    private async Task<int> ReviewIntervalAsync(CancellationToken ct) =>
        (await parameters.GetAsync(ParameterKeys.TemplateReviewDays, Today, ct))?.Value is { } v && int.TryParse(v, out var days) ? days : 365;
}
