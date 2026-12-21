using System.Reflection;
using LoanManagement.Api.Controllers;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Tests;

// Requirement 10.15: every endpoint is protected unless it was deliberately made public, and the public ones are a known list.
public class EndpointProtectionTests
{
    private static IEnumerable<(Type Controller, MethodInfo Action)> Actions() =>
        typeof(ApiControllerBase).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttributes<HttpMethodAttribute>(true).Any())
                .Select(m => (t, m)));

    private static bool Anonymous(Type c, MethodInfo m) =>
        m.GetCustomAttributes<AllowAnonymousAttribute>(true).Any() || c.GetCustomAttributes<AllowAnonymousAttribute>(true).Any();

    private static bool Protected(Type c, MethodInfo m) =>
        m.GetCustomAttributes<AuthorizeAttribute>(true).Any() || c.GetCustomAttributes<AuthorizeAttribute>(true).Any();

    [Fact]
    public void Every_endpoint_is_either_protected_or_deliberately_public()
    {
        var open = Actions().Where(a => !Anonymous(a.Controller, a.Action) && !Protected(a.Controller, a.Action))
            .Select(a => $"{a.Controller.Name}.{a.Action.Name}").ToList();

        Assert.Empty(open);
    }

    [Fact]
    public void The_public_endpoints_are_exactly_the_known_list()
    {
        var anonymous = Actions().Where(a => Anonymous(a.Controller, a.Action)).Select(a => $"{a.Controller.Name}.{a.Action.Name}").OrderBy(x => x).ToList();

        Assert.True(PublicEndpoints.OrderBy(x => x).SequenceEqual(anonymous), "Actual: " + string.Join("|", anonymous));
    }

    // Sign-in, sign-up, recovery, the public site and the callback from the payment gateway (which is signature-checked).
    // AuthController.Register is the original username-only sign-up. The website uses ConsumerController.Register; remove
    // this one before launch (and delete it from this list).
    private static readonly string[] PublicEndpoints =
    [
        "AuthController.Login", "AuthController.Register", "ConsumerController.CompleteRecovery", "ConsumerController.Languages",
        "ConsumerController.Register", "ConsumerController.StartRecovery", "ConsumerController.Wording", "OnlinePaymentsController.Callback",
        "PublicController.Channels", "PublicController.CostExample", "PublicController.Page", "PublicController.Site"
    ];

    [Fact]
    public void The_consumer_area_is_only_for_applicants()
    {
        foreach (var type in new[] { typeof(PortalController), typeof(MyInformationController) })
        {
            var roles = type.GetCustomAttributes<AuthorizeAttribute>(true).Select(a => a.Roles).ToList();
            Assert.Contains(Roles.Applicant, roles);
        }
    }

    [Fact]
    public void Staff_only_controllers_never_allow_an_applicant()
    {
        foreach (var type in new[] { typeof(SupportController), typeof(FraudController) })
        {
            var roles = type.GetCustomAttributes<AuthorizeAttribute>(true).Select(a => a.Roles ?? "").ToList();
            Assert.All(roles.Where(r => r.Length > 0), r => Assert.DoesNotContain(Roles.Applicant, r.Split(',')));
            Assert.NotEmpty(roles);
        }
    }
}

public class MyInformationRequestTests
{
    [Fact]
    public async Task A_consumer_can_ask_for_their_information_once_at_a_time_and_the_timer_starts()
    {
        var s = await ServicingHarness.CreateAsync();
        var records = new RecordsService(s.Db, s.Parameters, s.Days, s.User);

        var first = await records.OpenOwnAccessRequestAsync(s.Loan.CustomerId, default);
        var second = await records.OpenOwnAccessRequestAsync(s.Loan.CustomerId, default);

        Assert.True(first.Ok, first.Error);
        Assert.Equal(AccessRequestStatus.Open, first.Value!.Status);
        Assert.True(first.Value.DueOn > DateOnly.FromDateTime(DateTime.UtcNow));
        Assert.False(second.Ok);
        Assert.Contains(await s.Db.AuditLogs.ToListAsync(), a => a.Action == "Privacy.AccessRequested");
    }

    [Fact]
    public async Task A_consumer_only_sees_their_own_requests_and_can_ask_again_after_an_answer()
    {
        var s = await ServicingHarness.CreateAsync();
        var records = new RecordsService(s.Db, s.Parameters, s.Days, s.User);
        var mine = (await records.OpenOwnAccessRequestAsync(s.Loan.CustomerId, default)).Value!;
        s.Db.AccessRequests.Add(new AccessRequest { CustomerId = s.Loan.CustomerId + 100, DueOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30) });
        await s.Db.SaveChangesAsync();

        var list = await records.AccessRequestsForAsync(s.Loan.CustomerId, default);

        Assert.Equal([mine.Id], list.Select(r => r.Id));

        (await s.Db.AccessRequests.SingleAsync(a => a.Id == mine.Id)).Status = AccessRequestStatus.Answered;
        await s.Db.SaveChangesAsync();
        Assert.True((await records.OpenOwnAccessRequestAsync(s.Loan.CustomerId, default)).Ok);
    }
}
