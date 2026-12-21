using LoanManagement.Api.Data;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

public record RunRemindersRequest(DateOnly? AsOf);

// Requirement 10.11 for staff: run the reminders, see the messages that were blocked, and see what a consumer was sent.
[Authorize(Roles = Roles.Staff)]
[Route("api/communications")]
public class CommunicationsController(ReminderService reminders, AppDbContext db, IAccess access) : ApiControllerBase
{
    // The same work the daily job does. A date can be given to catch up or to check a day.
    [Authorize(Roles = Roles.Servicing)]
    [HttpPost("reminders/run")]
    public async Task<ActionResult> Run(RunRemindersRequest r, CancellationToken ct) => Ok(await reminders.RunAsync(r.AsOf ?? Today, ct));

    [HttpGet("blocked")]
    public async Task<ActionResult> Blocked([FromQuery] int take = 100, CancellationToken ct = default) => Ok(await reminders.BlockedAsync(take, ct));

    [HttpGet("customers/{customerId:int}/messages")]
    public async Task<ActionResult> Messages(int customerId, CancellationToken ct)
    {
        if (!await access.CanAccessCustomerAsync(customerId, ct)) return NotFound();
        var rows = await db.InboxMessages.AsNoTracking().Where(m => m.CustomerId == customerId).OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Take(200)
            .Select(m => new { m.Id, m.Kind, m.Subject, m.IsCourtesyCopy, m.IsRequiredNotice, m.Channel, m.Status, m.CreatedAt, m.SentAt, m.DeliveredAt, m.ReadAt, m.TemplateKey, m.TemplateVersion })
            .ToListAsync(ct);
        db.AuditRead(nameof(InboxMessage), customerId, "Message history viewed by staff");
        await db.SaveChangesAsync(ct);
        return Ok(rows);
    }
}
