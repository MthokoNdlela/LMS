using System.Collections.Concurrent;
using LoanManagement.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace LoanManagement.Api.Services;

// South African public holidays (Public Holidays Act 36 of 1994). When a holiday falls on a Sunday the following
// Monday is also a public holiday. Days declared ad hoc are stored in the PublicHolidays table.
public static class SouthAfricanHolidays
{
    private static readonly (int Month, int Day, string Name)[] FixedHolidays =
    [
        (1, 1, "New Year's Day"),
        (3, 21, "Human Rights Day"),
        (4, 27, "Freedom Day"),
        (5, 1, "Workers' Day"),
        (6, 16, "Youth Day"),
        (8, 9, "National Women's Day"),
        (9, 24, "Heritage Day"),
        (12, 16, "Day of Reconciliation"),
        (12, 25, "Christmas Day"),
        (12, 26, "Day of Goodwill")
    ];

    public static IReadOnlyList<(DateOnly Date, string Name)> ForYear(int year)
    {
        var holidays = new Dictionary<DateOnly, string>();

        foreach (var (month, day, name) in FixedHolidays)
        {
            var date = new DateOnly(year, month, day);
            holidays.TryAdd(date, name);
            if (date.DayOfWeek == DayOfWeek.Sunday) holidays.TryAdd(date.AddDays(1), $"{name} (observed)");
        }

        var easter = EasterSunday(year);
        holidays.TryAdd(easter.AddDays(-2), "Good Friday");
        holidays.TryAdd(easter.AddDays(1), "Family Day");

        return holidays.OrderBy(h => h.Key).Select(h => (h.Key, h.Value)).ToList();
    }

    // Anonymous Gregorian algorithm.
    public static DateOnly EasterSunday(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = (19 * a + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + 2 * e + 2 * i - h - k) % 7;
        var m = (a + 11 * h + 22 * l) / 451;
        var month = (h + l - 7 * m + 114) / 31;
        var day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(year, month, day);
    }
}

// The shared business day rule (NCA section 2(5)): the first day is excluded, the last day is included, and
// Saturdays, Sundays and public holidays are skipped. Every module that has a business day deadline uses this.
public sealed class BusinessDayCalendar(IEnumerable<DateOnly>? additionalHolidays = null)
{
    private readonly HashSet<DateOnly> _additional = [.. additionalHolidays ?? []];
    private readonly ConcurrentDictionary<int, HashSet<DateOnly>> _byYear = new();

    public bool IsHoliday(DateOnly date) =>
        _additional.Contains(date) ||
        _byYear.GetOrAdd(date.Year, y => SouthAfricanHolidays.ForYear(y).Select(h => h.Date).ToHashSet()).Contains(date);

    public bool IsBusinessDay(DateOnly date) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !IsHoliday(date);

    // The date that is `days` business days after (or, if negative, before) `start`. `start` itself never counts.
    public DateOnly AddBusinessDays(DateOnly start, int days)
    {
        var step = days < 0 ? -1 : 1;
        var remaining = Math.Abs(days);
        var date = start;

        while (remaining > 0)
        {
            date = date.AddDays(step);
            if (IsBusinessDay(date)) remaining--;
        }
        return date;
    }

    // Business days in the range (from, to]: `from` is excluded and `to` is included. Negative when `to` is earlier.
    public int CountBusinessDays(DateOnly from, DateOnly to)
    {
        if (to < from) return -CountBusinessDays(to, from);

        var count = 0;
        for (var date = from.AddDays(1); date <= to; date = date.AddDays(1))
            if (IsBusinessDay(date)) count++;
        return count;
    }
}

public interface IBusinessDays
{
    Task<BusinessDayCalendar> CalendarAsync(CancellationToken ct);
    Task<DateOnly> AddAsync(DateOnly start, int days, CancellationToken ct);
    Task<int> CountAsync(DateOnly from, DateOnly to, CancellationToken ct);
}

public class BusinessDays(AppDbContext db) : IBusinessDays
{
    private BusinessDayCalendar? _calendar;

    public async Task<BusinessDayCalendar> CalendarAsync(CancellationToken ct)
    {
        if (_calendar is not null) return _calendar;

        var extra = await db.PublicHolidays.AsNoTracking().Select(h => h.Date).ToListAsync(ct);
        return _calendar = new BusinessDayCalendar(extra);
    }

    public async Task<DateOnly> AddAsync(DateOnly start, int days, CancellationToken ct) =>
        (await CalendarAsync(ct)).AddBusinessDays(start, days);

    public async Task<int> CountAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        (await CalendarAsync(ct)).CountBusinessDays(from, to);
}
