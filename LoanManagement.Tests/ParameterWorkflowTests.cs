using LoanManagement.Api.Controllers;
using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LoanManagement.Tests;

public class ParameterWorkflowTests
{
    private static readonly IServiceProvider Mvc = new ServiceCollection()
        .AddLogging().AddControllers().Services.BuildServiceProvider();

    private static RegulatoryParametersController Controller(AppDbContext db, TestUser user) =>
        new(db, new RegulatoryParameters(db), user)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = Mvc } }
        };

    private static async Task<AppDbContext> SeededDb()
    {
        var db = TestDb.Create();
        await SeedInto(db);
        return db;
    }

    private static async Task SeedInto(AppDbContext db)
    {
        db.RegulatoryParameters.AddRange(DataSeeder.Parameters());
        await db.SaveChangesAsync();
    }

    private static ParameterProposalRequest Proposal(string value = "1100", int daysAhead = 1) => new()
    {
        Key = ParameterKeys.InitiationAbsoluteCap, Value = value, EffectiveFrom = TestDb.Today.AddDays(daysAhead),
        Verification = VerificationStatus.Verified, ChangeReason = "Gazetted amendment"
    };

    [Fact]
    public async Task A_proposal_waits_for_approval_and_does_not_change_the_value_in_force()
    {
        await using var db = await SeededDb();
        var maker = Controller(db, new TestUser(1, "maker"));

        var created = await maker.Propose(Proposal(), default);

        Assert.IsType<CreatedAtActionResult>(created.Result);
        Assert.Equal(1050m, await new RegulatoryParameters(db).GetDecimalAsync(ParameterKeys.InitiationAbsoluteCap, TestDb.Today, default));
        Assert.Single(await db.RegulatoryParameters.Where(p => p.Status == ParameterStatus.PendingApproval).ToListAsync());
    }

    [Fact]
    public async Task The_proposer_cannot_approve_their_own_change()
    {
        await using var db = await SeededDb();
        var maker = Controller(db, new TestUser(1, "maker"));
        await maker.Propose(Proposal(), default);
        var id = (await db.RegulatoryParameters.SingleAsync(p => p.Status == ParameterStatus.PendingApproval)).Id;

        var result = await maker.Approve(id, new ReviewRequest(), default);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ObjectResult>(result.Result).StatusCode);
        Assert.Equal(ParameterStatus.PendingApproval, (await db.RegulatoryParameters.FindAsync(id))!.Status);
    }

    [Fact]
    public async Task A_different_user_can_approve_and_the_old_version_ends_when_the_new_one_starts()
    {
        await using var db = await SeededDb();
        await Controller(db, new TestUser(1, "maker")).Propose(Proposal(daysAhead: 10), default);
        var id = (await db.RegulatoryParameters.SingleAsync(p => p.Status == ParameterStatus.PendingApproval)).Id;

        var approved = await Controller(db, new TestUser(2, "checker")).Approve(id, new ReviewRequest { Note = "ok" }, default);

        Assert.IsType<ParameterResponse>(approved.Value);
        var start = TestDb.Today.AddDays(10);
        var parameters = new RegulatoryParameters(db);
        Assert.Equal(1050m, await parameters.GetDecimalAsync(ParameterKeys.InitiationAbsoluteCap, TestDb.Today, default));
        Assert.Equal(1100m, await parameters.GetDecimalAsync(ParameterKeys.InitiationAbsoluteCap, start, default));
        Assert.Equal(1050m, await parameters.GetDecimalAsync(ParameterKeys.InitiationAbsoluteCap, start.AddDays(-1), default));

        var reviewed = await db.RegulatoryParameters.FindAsync(id);
        Assert.Equal("checker", reviewed!.ReviewedBy);
        Assert.Contains(await db.AuditLogs.ToListAsync(), a => a.Action == "RegulatoryParameter.Approved");
    }

    [Fact]
    public async Task A_change_cannot_take_effect_in_the_past()
    {
        await using var db = await SeededDb();

        var result = await Controller(db, new TestUser(1, "maker")).Propose(Proposal(daysAhead: -1), default);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<ObjectResult>(result.Result).StatusCode);
        Assert.Empty(await db.RegulatoryParameters.Where(p => p.Status == ParameterStatus.PendingApproval).ToListAsync());
    }

    [Fact]
    public async Task An_invalid_value_is_rejected()
    {
        await using var db = await SeededDb();

        var result = await Controller(db, new TestUser(1, "maker")).Propose(Proposal("not a number"), default);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<ObjectResult>(result.Result).StatusCode);
    }

    [Fact]
    public async Task Only_one_change_can_wait_for_approval_at_a_time()
    {
        await using var db = await SeededDb();
        var maker = Controller(db, new TestUser(1, "maker"));
        await maker.Propose(Proposal(), default);

        var second = await maker.Propose(Proposal("1200", 2), default);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ObjectResult>(second.Result).StatusCode);
    }

    [Fact]
    public async Task A_rejected_change_never_takes_effect()
    {
        await using var db = await SeededDb();
        await Controller(db, new TestUser(1, "maker")).Propose(Proposal(), default);
        var id = (await db.RegulatoryParameters.SingleAsync(p => p.Status == ParameterStatus.PendingApproval)).Id;

        await Controller(db, new TestUser(2, "checker")).Reject(id, new ReviewRequest { Note = "Not gazetted" }, default);

        Assert.Equal(ParameterStatus.Rejected, (await db.RegulatoryParameters.FindAsync(id))!.Status);
        Assert.Equal(1050m, await new RegulatoryParameters(db)
            .GetDecimalAsync(ParameterKeys.InitiationAbsoluteCap, TestDb.Today.AddDays(30), default));
    }
}
