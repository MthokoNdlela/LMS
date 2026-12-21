using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LoanManagement.Api.Controllers;

// Requirement 10.13: the consumer can ask for the information held about them. The request starts the answer timer;
// the compliance officer prepares the answer (OversightController, access-requests/{id}/answer).
[Authorize(Roles = Roles.Applicant)]
[Route("api/portal/information-requests")]
public class MyInformationController(RecordsService records, IAccess access) : ApiControllerBase
{
    [HttpGet]
    public async Task<ActionResult> List(CancellationToken ct) =>
        await access.CustomerIdAsync(ct) is { } customerId
            ? Ok((await records.AccessRequestsForAsync(customerId, ct)).Select(r => new { r.Id, r.RequestedAt, r.DueOn, status = r.Status.ToString(), r.AnsweredAt }))
            : NotFound();

    [EnableRateLimiting("auth")]
    [HttpPost]
    public async Task<ActionResult> Ask(CancellationToken ct) =>
        await access.CustomerIdAsync(ct) is { } customerId ? FromResult(await records.OpenOwnAccessRequestAsync(customerId, ct)) : NotFound();
}
