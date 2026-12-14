using LoanManagement.Api.Data;
using LoanManagement.Api.Dtos;
using LoanManagement.Api.Models;
using LoanManagement.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Controllers;

[Authorize(Roles = Roles.Staff)]
[Route("api/public-holidays")]
public class PublicHolidaysController(AppDbContext db, ICurrentUser user) : ApiControllerBase
{
    // The standard South African calendar plus any days declared ad hoc.
    [HttpGet]
    public async Task<ActionResult<IEnumerable<HolidayResponse>>> GetYear([FromQuery] int? year, CancellationToken ct)
    {
        var y = year ?? Today.Year;
        if (y is < 1994 or > 2100) return Invalid(nameof(year), "Choose a year between 1994 and 2100.");

        var adHoc = await db.PublicHolidays.AsNoTracking().Where(h => h.Date.Year == y).ToListAsync(ct);
        var standard = SouthAfricanHolidays.ForYear(y).Where(h => adHoc.All(a => a.Date != h.Date))
            .Select(h => new HolidayResponse(null, h.Date, h.Name, false));

        return Ok(standard.Concat(adHoc.Select(h => new HolidayResponse(h.Id, h.Date, h.Name, true))).OrderBy(h => h.Date));
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpPost]
    public async Task<ActionResult<HolidayResponse>> Add(HolidayRequest request, CancellationToken ct)
    {
        var date = request.Date!.Value;
        if (await db.PublicHolidays.AnyAsync(h => h.Date == date, ct))
            return ConflictProblem("That date has already been added.");

        var holiday = new PublicHoliday { Date = date, Name = request.Name.Trim(), AddedBy = user.Username };
        db.PublicHolidays.Add(holiday);
        db.Audit("PublicHoliday.Added", holiday, $"{date:yyyy-MM-dd} {holiday.Name}");
        await db.SaveChangesAsync(ct);
        return CreatedAtAction(nameof(GetYear), new { year = date.Year }, new HolidayResponse(holiday.Id, date, holiday.Name, true));
    }

    [Authorize(Roles = Roles.Compliance)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Remove(int id, CancellationToken ct)
    {
        var holiday = await db.PublicHolidays.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (holiday is null) return NotFound();

        db.Audit("PublicHoliday.Removed", holiday, $"{holiday.Date:yyyy-MM-dd} {holiday.Name}");
        db.PublicHolidays.Remove(holiday);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}

// The shared business day rule, exposed so staff can check a deadline: first day excluded, last day included,
// weekends and public holidays skipped.
[Authorize(Roles = Roles.Staff)]
[Route("api/business-days")]
public class BusinessDaysController(IBusinessDays businessDays) : ApiControllerBase
{
    [HttpGet("add")]
    public async Task<ActionResult<BusinessDayAddResult>> Add(
        [FromQuery(Name = "from")] DateOnly start, [FromQuery] int days, CancellationToken ct)
    {
        if (days is < -3660 or > 3660) return Invalid(nameof(days), "Use a number of days between -3660 and 3660.");
        return new BusinessDayAddResult(start, days, await businessDays.AddAsync(start, days, ct));
    }

    [HttpGet("count")]
    public async Task<ActionResult<BusinessDayResult>> Count(
        [FromQuery(Name = "from")] DateOnly start, [FromQuery(Name = "to")] DateOnly end, CancellationToken ct) =>
        new BusinessDayResult(start, end, await businessDays.CountAsync(start, end, ct));
}
