using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

// Requirement 3.5: scoring models are versioned, checked against the prohibited grounds, approved by a second person,
// and can be tested as challengers without touching live customers.
[Authorize(Roles = Roles.Staff)]
[Route("api/governance")]
public class GovernanceController(AppDbContext db, ICurrentUser user) : ApiControllerBase
{
    [HttpGet("features")]
    public ActionResult<IEnumerable<FeatureResponse>> Features() =>
        Ok(ScoreFeatures.Catalogue.Select(f => new FeatureResponse(f.Key, f.Value)));

    [HttpGet("prohibited")]
    public ActionResult<object> Prohibited() => Ok(new
    {
        Grounds = ProhibitedVariables.Grounds.Values.Distinct().Order().ToList(),
        Proxies = ProhibitedVariables.Proxies.Select(p => new { Variable = p.Key, Reason = p.Value }).ToList(),
        Note = "Age is a legal capacity check only and is never a scoring factor unless legal counsel approves otherwise."
    });

    // The signals the fraud rules (requirement 10.13) may use, with the result of the same prohibited ground and proxy check
    // that scoring variables get. Reason codes can only come from this list.
    [HttpGet("fraud-signals")]
    public ActionResult<object> FraudSignals()
    {
        var check = ProhibitedVariables.Check(FraudRules.Signals.Keys);
        return Ok(new
        {
            RuleVersion = FraudRules.RuleVersion,
            Signals = FraudRules.Signals.Select(s => new { Signal = s.Key, Description = s.Value, Code = FraudRules.CodeFor(s.Key) }).ToList(),
            check.Prohibited,
            check.Proxies,
            Note = "A fraud hit only sends an application to a credit officer. It never declines one, and the applicant can explain a mistake."
        });
    }

    [HttpPost("models/check")]
    public ActionResult<ModelCheckResponse> Check(ModelRequest request) =>
        ModelCheckResponse.From(ProhibitedVariables.Check(request.Variables.Select(v => v.Name)));

    [HttpGet("models")]
    public async Task<ActionResult<IEnumerable<ModelResponse>>> GetModels(CancellationToken ct)
    {
        var models = await db.ScoringModels.AsNoTracking().OrderBy(m => m.Name).ThenByDescending(m => m.Version).ToListAsync(ct);
        return Ok(models.Select(ModelResponse.From));
    }

    [Authorize(Roles = Roles.Credit)]
    [HttpPost("models")]
    public async Task<ActionResult<ModelResponse>> Create(ModelRequest request, CancellationToken ct)
    {
        if (request.Variables.Count == 0) return Invalid(nameof(request.Variables), "A model needs at least one variable.");
        if (request.Variables.Any(v => Math.Abs(v.Weight) > 1000m))
            return Invalid(nameof(request.Variables), "A weight cannot be larger than 1000 either way.");

        // A prohibited or unknown variable is refused when the model is configured, not when it is used.
        var check = ProhibitedVariables.Check(request.Variables.Select(v => v.Name));
        if (!check.IsAcceptable)
            return Invalid(nameof(request.Variables), string.Join(" ", check.Prohibited.Concat(check.Unknown).Concat(check.Duplicates.Select(d => $"{d}: listed twice."))));

        var name = request.Name.Trim();
        var version = (await db.ScoringModels.Where(m => m.Name == name).MaxAsync(m => (int?)m.Version, ct) ?? 0) + 1;
        var model = new ScoringModel
        {
            Name = name, Version = version, BaseScore = request.BaseScore, CutOff = request.CutOff, Notes = request.Notes?.Trim(),
            VariablesJson = EvidenceJson.Write(request.Variables), Author = user.Username, AuthorUserId = user.UserId,
            TestResultsJson = EvidenceJson.Write(await BacktestAsync(request, ct))
        };
        db.ScoringModels.Add(model);
        db.Audit("ScoringModel.Created", model, $"{model.Label}; proxies for review: {check.Proxies.Count}");
        await db.SaveChangesAsync(ct);

        return CreatedAtAction(nameof(GetModels), ModelResponse.From(model));
    }

    // A second person approves, and says whether the model is the live champion or a challenger.
    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("models/{id:int}/approve")]
    public async Task<ActionResult<ModelResponse>> Approve(int id, ModelApprovalRequest request, CancellationToken ct)
    {
        var model = await db.ScoringModels.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (model is null) return NotFound();
        if (model.Status != ModelStatus.Draft) return ConflictProblem("Only a draft version can be approved.");
        if (model.AuthorUserId is not null && model.AuthorUserId == user.UserId)
            return ConflictProblem("A model must be approved by a different user from its author.");

        // Re-check at approval: the rules may have changed since the draft was written.
        var check = ProhibitedVariables.Check(ScoringEngine.ParseVariables(model.VariablesJson).Select(v => v.Name));
        if (!check.IsAcceptable) return ConflictProblem($"The model uses variables that are no longer acceptable: {string.Join(" ", check.Prohibited.Concat(check.Unknown))}");

        var role = request.Role!.Value;
        if (role == ModelRole.Champion)
        {
            foreach (var current in await db.ScoringModels.Where(m => m.Status == ModelStatus.Approved && m.Role == ModelRole.Champion).ToListAsync(ct))
                current.Status = ModelStatus.Retired;
        }

        model.Status = ModelStatus.Approved;
        model.Role = role;
        model.Approver = user.Username;
        model.ApprovedAt = DateTime.UtcNow;
        model.EffectiveFrom = Today;
        db.Audit("ScoringModel.Approved", model, $"{model.Label} as {role}", request.Note);
        await db.SaveChangesAsync(ct);
        return ModelResponse.From(model);
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost("models/{id:int}/retire")]
    public async Task<ActionResult<ModelResponse>> Retire(int id, CancellationToken ct)
    {
        var model = await db.ScoringModels.FirstOrDefaultAsync(m => m.Id == id, ct);
        if (model is null) return NotFound();
        if (model.Status == ModelStatus.Retired) return ModelResponse.From(model);

        model.Status = ModelStatus.Retired;
        db.Audit("ScoringModel.Retired", model, model.Label);
        await db.SaveChangesAsync(ct);
        return ModelResponse.From(model);
    }

    // Outcomes across groups, using only information held lawfully, plus the challenger comparison.
    [Authorize(Roles = Roles.Oversight)]
    [HttpGet("monitoring")]
    public async Task<ActionResult<MonitoringResponse>> Monitoring([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
    {
        var start = from ?? DateTime.UtcNow.AddMonths(-12);
        var end = to ?? DateTime.UtcNow;

        var decisions = await db.DecisionRecords.AsNoTracking()
            .Where(d => d.DecidedAt >= start && d.DecidedAt <= end).OrderBy(d => d.DecidedAt).ThenBy(d => d.Id).ToListAsync(ct);
        var latest = decisions.GroupBy(d => d.LoanApplicationId).Select(g => g.Last()).ToList();
        var ids = latest.Select(d => d.LoanApplicationId).ToList();

        var apps = await db.LoanApplications.AsNoTracking().Include(a => a.Customer).Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var rates = (await db.Quotations.AsNoTracking().Where(q => ids.Contains(q.LoanApplicationId)).ToListAsync(ct))
            .GroupBy(q => q.LoanApplicationId).ToDictionary(g => g.Key, g => g.OrderByDescending(q => q.PresentedAt).First().MonthlyRatePercent);

        var today = Today;
        var rows = new List<OutcomeMonitoring.Row>();
        foreach (var d in latest)
        {
            if (!apps.TryGetValue(d.LoanApplicationId, out var a)) continue;
            var rate = rates.GetValueOrDefault(a.Id);
            var age = OutcomeMonitoring.AgeBand(SaIdNumber.AgeOn(a.Customer.DateOfBirth, today));
            rows.Add(new("Age band (monitoring only)", age, d.Outcome, rate, d.DominantReasonCode));
            rows.Add(new("Employment", a.Customer.Employment.ToString(), d.Outcome, rate, d.DominantReasonCode));
            rows.Add(new("Document language", a.Customer.PreferredLanguage, d.Outcome, rate, d.DominantReasonCode));
            rows.Add(new("Income type", a.IncomeType.ToString(), d.Outcome, rate, d.DominantReasonCode));
            rows.Add(new("Channel", a.Channel.ToString(), d.Outcome, rate, d.DominantReasonCode));
        }

        var runs = await db.ChallengerRuns.AsNoTracking().Include(r => r.ScoringModel)
            .Where(r => r.RunAt >= start && r.RunAt <= end).ToListAsync(ct);
        var challengers = runs.GroupBy(r => r.ScoringModelId).Select(g => new ChallengerSummary(
            g.Key, g.First().ScoringModel.Label, g.Count(), g.Count(r => r.WouldApprove),
            g.Count(r => r.LiveOutcome == DecisionOutcome.Approved),
            g.Count(r => r.WouldApprove != (r.LiveOutcome == DecisionOutcome.Approved)), Math.Round(g.Average(r => r.Score), 2))).ToList();

        db.AuditRead("MonitoringReport", 0, "Outcome monitoring");
        await db.SaveChangesAsync(ct);
        return new MonitoringResponse(start, end, latest.Count, OutcomeMonitoring.Compare(rows), challengers,
            $"A group is flagged when its approval rate is below {OutcomeMonitoring.DisparityRatio:P0} of the best group's rate and it has at least {OutcomeMonitoring.MinimumGroupSize} decisions.");
    }

    // The model is run over assessments already on file, so the reviewer sees how it would have behaved.
    private async Task<object> BacktestAsync(ModelRequest request, CancellationToken ct)
    {
        var assessments = await db.AffordabilityAssessments.AsNoTracking().OrderByDescending(a => a.AssessedAt).Take(500).ToListAsync(ct);
        if (assessments.Count == 0) return new { cases = 0, note = "No assessments on file to test against." };

        var scores = assessments.Select(a => ScoringEngine.Score(request.Variables, request.BaseScore, request.CutOff,
            new ScoreInputs(a.BureauScore, a.GrossIncomeUsed, a.DiscretionaryAfterLoan, a.LatePayments, a.MaxDaysInArrears, a.ExistingObligations))).ToList();
        return new
        {
            cases = scores.Count,
            meanScore = Math.Round(scores.Average(s => s.Score), 2),
            minScore = scores.Min(s => s.Score),
            maxScore = scores.Max(s => s.Score),
            shareAtOrAboveCutOffPercent = Math.Round(scores.Count(s => s.Approved) * 100m / scores.Count, 1)
        };
    }
}
