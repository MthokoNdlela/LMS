using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using LoanManagement.Api.Services.Nca;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LoanManagement.Tests;

public class FakeAccess(bool staff = true, int? customerId = null) : IAccess
{
    public bool IsStaff { get; } = staff;
    public bool IsInRole(string role) => staff;
    public bool SeesFullIdentity => true;
    public int? UserId => 7;
    public Task<int?> CustomerIdAsync(CancellationToken ct) => Task.FromResult(customerId);
    public Task<bool> CanAccessCustomerAsync(int id, CancellationToken ct) => Task.FromResult(staff || customerId == id);
}

public static class Mvc
{
    public static readonly IServiceProvider Services = new ServiceCollection().AddLogging().AddControllers().Services.BuildServiceProvider();

    public static T WithContext<T>(this T controller) where T : ControllerBase
    {
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = Services } };
        return controller;
    }

    public static int? Status(this IActionResult? result) => (result as ObjectResult)?.StatusCode;
}

public class ModelGovernanceTests
{
    [Theory]
    [InlineData("Age")]
    [InlineData("DateOfBirth")]
    [InlineData("Gender")]
    [InlineData("MaritalStatus")]
    [InlineData("Race")]
    [InlineData("HomeLanguage")]
    [InlineData("Religion")]
    [InlineData("DisabilityStatus")]
    [InlineData("Pregnancy")]
    [InlineData("SexualOrientation")]
    [InlineData("ethnic_origin")]
    public void A_prohibited_ground_is_rejected(string variable)
    {
        var check = ProhibitedVariables.Check([ScoreFeatures.BureauScore, variable]);

        Assert.False(check.IsAcceptable);
        Assert.Contains(check.Prohibited, p => p.StartsWith(variable));
    }

    [Theory]
    [InlineData("PostalCode")]
    [InlineData("Surname")]
    [InlineData("City")]
    public void A_proxy_variable_is_flagged_for_review_but_is_not_a_known_feature(string variable)
    {
        var check = ProhibitedVariables.Check([variable]);

        Assert.Single(check.Proxies);
        Assert.Empty(check.Prohibited);
    }

    [Fact]
    public void Known_features_are_acceptable_and_unknown_ones_are_rejected()
    {
        Assert.True(ProhibitedVariables.Check(ScoreFeatures.Catalogue.Keys).IsAcceptable);
        Assert.False(ProhibitedVariables.Check(["FavouriteColourOfShoes"]).IsAcceptable);
    }

    [Fact]
    public void A_variable_listed_twice_is_rejected() =>
        Assert.False(ProhibitedVariables.Check([ScoreFeatures.BureauScore, ScoreFeatures.BureauScore]).IsAcceptable);

    [Fact]
    public void The_scorecard_adds_weighted_values_and_applies_the_cut_off()
    {
        var variables = new List<ModelVariable> { new(ScoreFeatures.BureauScore, 0.6m), new(ScoreFeatures.DiscretionaryRatio, 2m), new(ScoreFeatures.LatePayments, -40m) };
        var inputs = new ScoreInputs(700, 10_000m, 4_000m, 1, 0, 500m);

        var result = ScoringEngine.Score(variables, 0m, 400m, inputs);

        // 700 x 0.6 = 420, 40% x 2 = 80, one late payment = -40
        Assert.Equal(460m, result.Score);
        Assert.True(result.Approved);
        Assert.False(ScoringEngine.Score(variables, 0m, 500m, inputs).Approved);
    }

    [Fact]
    public void The_score_is_kept_between_zero_and_a_thousand()
    {
        var variables = new List<ModelVariable> { new(ScoreFeatures.LatePayments, -500m) };

        Assert.Equal(0m, ScoringEngine.Score(variables, 100m, 0m, new ScoreInputs(null, 1m, 0m, 5, 0, 0m)).Score);
    }

    [Fact]
    public void Monitoring_flags_a_group_whose_approval_rate_is_below_four_fifths_of_the_best()
    {
        List<OutcomeMonitoring.Row> Rows(string group, int approved, int declined) =>
            Enumerable.Range(0, approved).Select(_ => new OutcomeMonitoring.Row("Employment", group, DecisionOutcome.Approved, 5m, null))
                .Concat(Enumerable.Range(0, declined).Select(_ => new OutcomeMonitoring.Row("Employment", group, DecisionOutcome.Declined, 0m, "AFFORDABILITY_FAIL"))).ToList();

        var stats = OutcomeMonitoring.Compare(Rows("Employed", 9, 1).Concat(Rows("SelfEmployed", 5, 5)).Concat(Rows("Other", 0, 2)));

        Assert.False(stats.Single(s => s.Group == "Employed").MaterialDisparity);
        Assert.True(stats.Single(s => s.Group == "SelfEmployed").MaterialDisparity);
        Assert.Equal(50m, stats.Single(s => s.Group == "SelfEmployed").ApprovalRatePercent);
        Assert.Equal("AFFORDABILITY_FAIL", stats.Single(s => s.Group == "SelfEmployed").TopDeclineReason);
        // A group with fewer than five decisions is too small to judge.
        Assert.False(stats.Single(s => s.Group == "Other").MaterialDisparity);
    }

    private static GovernanceController Controller(AppDbContext db, int userId, string name) => new GovernanceController(db, new TestUser(userId, name)).WithContext();

    private static ModelRequest Request(params (string, decimal)[] vars) => new()
    {
        Name = "Test scorecard", BaseScore = 100m, CutOff = 300m, Variables = vars.Select(v => new ModelVariable(v.Item1, v.Item2)).ToList()
    };

    [Fact]
    public async Task A_model_with_a_prohibited_variable_cannot_be_created()
    {
        await using var db = TestDb.Create();

        var result = await Controller(db, 1, "author").Create(Request((ScoreFeatures.BureauScore, 1m), ("Age", 2m)), default);

        Assert.Equal(StatusCodes.Status400BadRequest, result.Result.Status());
        Assert.Empty(await db.ScoringModels.ToListAsync());
    }

    [Fact]
    public async Task Each_change_is_a_new_immutable_version()
    {
        await using var db = TestDb.Create();
        var author = Controller(db, 1, "author");

        await author.Create(Request((ScoreFeatures.BureauScore, 1m)), default);
        await author.Create(Request((ScoreFeatures.BureauScore, 2m)), default);

        var versions = await db.ScoringModels.OrderBy(m => m.Version).ToListAsync();
        Assert.Equal([1, 2], versions.Select(m => m.Version));
        Assert.All(versions, m => Assert.Equal(ModelStatus.Draft, m.Status));
    }

    [Fact]
    public async Task The_author_cannot_approve_and_a_second_person_can_make_the_model_champion()
    {
        await using var db = TestDb.Create();
        await Controller(db, 1, "author").Create(Request((ScoreFeatures.BureauScore, 1m)), default);
        var id = (await db.ScoringModels.SingleAsync()).Id;

        var self = await Controller(db, 1, "author").Approve(id, new ModelApprovalRequest { Role = ModelRole.Champion }, default);
        var other = await Controller(db, 2, "checker").Approve(id, new ModelApprovalRequest { Role = ModelRole.Champion }, default);

        Assert.Equal(StatusCodes.Status409Conflict, self.Result.Status());
        var model = await db.ScoringModels.SingleAsync();
        Assert.Equal(ModelStatus.Approved, model.Status);
        Assert.Equal(ModelRole.Champion, model.Role);
        Assert.Equal("checker", model.Approver);
        Assert.NotNull(other.Value);
    }

    [Fact]
    public async Task A_new_champion_retires_the_previous_one()
    {
        await using var db = TestDb.Create();
        var author = Controller(db, 1, "author");
        var checker = Controller(db, 2, "checker");
        await author.Create(Request((ScoreFeatures.BureauScore, 1m)), default);
        await checker.Approve((await db.ScoringModels.SingleAsync()).Id, new ModelApprovalRequest { Role = ModelRole.Champion }, default);
        await author.Create(Request((ScoreFeatures.BureauScore, 2m)), default);
        var second = await db.ScoringModels.SingleAsync(m => m.Version == 2);

        await checker.Approve(second.Id, new ModelApprovalRequest { Role = ModelRole.Champion }, default);

        Assert.Equal(ModelStatus.Retired, (await db.ScoringModels.SingleAsync(m => m.Version == 1)).Status);
        Assert.Equal(ModelStatus.Approved, (await db.ScoringModels.SingleAsync(m => m.Version == 2)).Status);
    }

    [Fact]
    public async Task The_live_decision_records_the_model_version_and_a_challenger_runs_without_changing_the_outcome()
    {
        var h = new OriginationHarness();
        h.Db.ScoringModels.Add(new ScoringModel
        {
            Name = "Strict challenger", Version = 1, Status = ModelStatus.Approved, Role = ModelRole.Challenger, CutOff = 999m,
            EffectiveFrom = new DateOnly(2000, 1, 1), Author = "a", Approver = "b",
            VariablesJson = EvidenceJson.Write(new List<ModelVariable> { new(ScoreFeatures.BureauScore, 0.1m) })
        });
        await h.Db.SaveChangesAsync();

        var run = await h.SubmitAsync();

        Assert.Equal(DecisionOutcome.Approved, run.Result.Outcome);
        Assert.Equal("Baseline scorecard v1", run.Decision.ModelVersion);
        Assert.NotNull(run.Decision.ModelScore);
        var challenger = await h.Db.ChallengerRuns.SingleAsync();
        Assert.False(challenger.WouldApprove);
        Assert.Equal(DecisionOutcome.Approved, challenger.LiveOutcome);
    }

    [Fact]
    public async Task A_champion_score_below_its_cut_off_refers_the_application()
    {
        var h = new OriginationHarness();
        var champion = await h.Db.ScoringModels.SingleAsync();
        champion.CutOff = 1000m;
        await h.Db.SaveChangesAsync();

        var run = await h.SubmitAsync();

        Assert.Equal(DecisionOutcome.Referred, run.Result.Outcome);
        Assert.Contains(run.Result.Rules, r => r.Rule == "Scorecard" && r.ReasonCode == "SCORE_MODEL_BELOW_CUTOFF");
    }
}

public class TemplateTests
{
    [Theory]
    [InlineData(TemplateType.Quotation)]
    [InlineData(TemplateType.Agreement)]
    [InlineData(TemplateType.ReasonLetter)]
    public void The_default_templates_are_valid_and_free_of_unlawful_wording(TemplateType type)
    {
        Assert.Empty(TemplateEngine.Validate(type, DefaultTemplates.For(type)));
        Assert.Empty(ProhibitedClauses.Scan(DefaultTemplates.For(type)));
    }

    [Fact]
    public void A_template_missing_a_required_field_is_invalid()
    {
        var body = DefaultTemplates.Agreement.Replace("{{LenderName}}", "Someone");

        Assert.Contains(TemplateEngine.Validate(TemplateType.Agreement, body), p => p.Contains("LenderName"));
    }

    [Fact]
    public void A_template_cannot_use_an_undefined_merge_field_so_staff_cannot_add_free_text()
    {
        var body = DefaultTemplates.Quotation + "\n{{SpecialDiscountClause}}";

        Assert.Contains(TemplateEngine.Validate(TemplateType.Quotation, body), p => p.Contains("SpecialDiscountClause"));
    }

    [Fact]
    public void Rendering_fails_when_a_required_field_is_empty()
    {
        var values = new Dictionary<string, string?>();
        foreach (var f in TemplateFields.Required[TemplateType.ReasonLetter]) values[f] = "x";
        values["ReasonText"] = " ";

        var ex = Assert.Throws<DocumentFieldMissingException>(() => TemplateEngine.Render(TemplateType.ReasonLetter, DefaultTemplates.ReasonLetter, values));

        Assert.Contains("ReasonText", ex.Fields);
    }

    [Fact]
    public async Task In_production_only_an_approved_template_in_effect_is_used()
    {
        await using var db = TestDb.Create();
        db.DocumentTemplates.AddRange(DataSeeder.Templates());
        await db.SaveChangesAsync();
        var templates = new Templates(db);

        Assert.Null(await templates.ResolveAsync(TemplateType.Quotation, "en", production: true, default));
        Assert.NotNull(await templates.ResolveAsync(TemplateType.Quotation, "en", production: false, default));
        Assert.Null(await templates.ResolveAsync(TemplateType.Quotation, "zu", production: false, default));

        var quotation = await db.DocumentTemplates.SingleAsync(t => t.Type == TemplateType.Quotation);
        quotation.Status = TemplateStatus.Approved;
        quotation.EffectiveFrom = TestDb.Today.AddDays(1);
        await db.SaveChangesAsync();
        Assert.Null(await templates.ResolveAsync(TemplateType.Quotation, "en", production: true, default));

        quotation.EffectiveFrom = TestDb.Today;
        await db.SaveChangesAsync();
        Assert.NotNull(await templates.ResolveAsync(TemplateType.Quotation, "en", production: true, default));
    }

    private static TemplatesController Controller(AppDbContext db, int userId, string name) =>
        new TemplatesController(db, new TestUser(userId, name), new RegulatoryParameters(db)).WithContext();

    private static TemplateApprovalRequest Approval() => new()
    {
        PlainLanguage = PlainLanguage.Checklist.Select(_ => true).ToArray(), EffectiveFrom = TestDb.Today
    };

    [Fact]
    public async Task A_template_with_wording_that_may_be_unlawful_cannot_be_approved()
    {
        await using var db = TestDb.Create();
        var author = Controller(db, 1, "author");
        await author.Create(new TemplateRequest
        {
            Type = TemplateType.ReasonLetter, Language = "en", Name = "Bad letter",
            Body = DefaultTemplates.ReasonLetter + "\nThe consumer waives all rights and grants a power of attorney."
        }, default);
        var template = await db.DocumentTemplates.SingleAsync();

        Assert.NotEmpty(EvidenceJson.Read<List<ClauseHit>>(template.ClauseScanJson)!);
        var result = await Controller(db, 2, "legal").Approve(template.Id, Approval(), default);

        Assert.Equal(StatusCodes.Status409Conflict, result.Result.Status());
        Assert.Equal(TemplateStatus.Draft, (await db.DocumentTemplates.SingleAsync()).Status);
    }

    [Fact]
    public async Task A_template_needs_a_second_reviewer_and_every_plain_language_item()
    {
        await using var db = TestDb.Create();
        await Controller(db, 1, "author").Create(new TemplateRequest
        {
            Type = TemplateType.ReasonLetter, Language = "en", Name = "Letter", Body = DefaultTemplates.ReasonLetter
        }, default);
        var id = (await db.DocumentTemplates.SingleAsync()).Id;

        var self = await Controller(db, 1, "author").Approve(id, Approval(), default);
        var incomplete = await Controller(db, 2, "legal").Approve(id, new TemplateApprovalRequest { PlainLanguage = [true, false, true, true, true], EffectiveFrom = TestDb.Today }, default);
        var ok = await Controller(db, 2, "legal").Approve(id, Approval(), default);

        Assert.Equal(StatusCodes.Status409Conflict, self.Result.Status());
        Assert.Equal(StatusCodes.Status400BadRequest, incomplete.Result.Status());
        Assert.NotNull(ok.Value);
        var template = await db.DocumentTemplates.SingleAsync();
        Assert.Equal(TemplateStatus.Approved, template.Status);
        Assert.Equal("legal", template.ReviewedBy);
        Assert.Contains("confirmed", template.PlainLanguageJson!);
    }

    [Fact]
    public async Task A_new_version_retires_the_one_it_replaces_and_text_is_never_edited()
    {
        await using var db = TestDb.Create();
        var author = Controller(db, 1, "author");
        var legal = Controller(db, 2, "legal");
        var request = new TemplateRequest { Type = TemplateType.ReasonLetter, Language = "en", Name = "Letter", Body = DefaultTemplates.ReasonLetter };
        await author.Create(request, default);
        await legal.Approve((await db.DocumentTemplates.SingleAsync()).Id, Approval(), default);
        request.Body += "\nThank you.";
        await author.Create(request, default);

        await legal.Approve((await db.DocumentTemplates.SingleAsync(t => t.Version == 2)).Id, Approval(), default);

        Assert.Equal(TemplateStatus.Retired, (await db.DocumentTemplates.SingleAsync(t => t.Version == 1)).Status);
        Assert.DoesNotContain("Thank you", (await db.DocumentTemplates.SingleAsync(t => t.Version == 1)).Body);
    }

    [Fact]
    public async Task A_template_that_fails_the_field_checklist_cannot_even_be_saved_as_a_draft()
    {
        await using var db = TestDb.Create();

        var result = await Controller(db, 1, "author").Create(new TemplateRequest
        {
            Type = TemplateType.Agreement, Language = "en", Name = "Short", Body = "Just a short agreement."
        }, default);

        Assert.Equal(StatusCodes.Status400BadRequest, result.Result.Status());
        Assert.Empty(await db.DocumentTemplates.ToListAsync());
    }

    [Fact]
    public async Task A_template_that_has_not_been_reviewed_recently_is_reported_overdue()
    {
        var template = new DocumentTemplate
        {
            Type = TemplateType.Agreement, Status = TemplateStatus.Approved, Version = 1, Name = "t", Body = "b",
            ReviewedAt = DateTime.UtcNow.AddDays(-400)
        };

        Assert.True(TemplateResponse.From(template, 365, TestDb.Today).ReviewOverdue);
        Assert.False(TemplateResponse.From(template, 500, TestDb.Today).ReviewOverdue);
        await Task.CompletedTask;
    }
}
