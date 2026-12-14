using LoanManagement.Api.Services;

namespace LoanManagement.Tests;

public class BusinessDayTests
{
    private static readonly BusinessDayCalendar Calendar = new();

    [Theory]
    [InlineData(2024, 3, 31)]
    [InlineData(2025, 4, 20)]
    [InlineData(2026, 4, 5)]
    public void Easter_is_calculated_correctly(int year, int month, int day) =>
        Assert.Equal(new DateOnly(year, month, day), SouthAfricanHolidays.EasterSunday(year));

    [Fact]
    public void Easter_holidays_are_included()
    {
        Assert.True(Calendar.IsHoliday(new DateOnly(2025, 4, 18))); // Good Friday
        Assert.True(Calendar.IsHoliday(new DateOnly(2025, 4, 21))); // Family Day
    }

    [Fact]
    public void A_holiday_on_a_sunday_moves_to_the_monday()
    {
        // 1 January 2023 was a Sunday.
        Assert.True(Calendar.IsHoliday(new DateOnly(2023, 1, 1)));
        Assert.True(Calendar.IsHoliday(new DateOnly(2023, 1, 2)));
    }

    [Fact]
    public void A_holiday_on_a_saturday_does_not_move()
    {
        // 16 December 2023 was a Saturday.
        Assert.True(Calendar.IsHoliday(new DateOnly(2023, 12, 16)));
        Assert.False(Calendar.IsHoliday(new DateOnly(2023, 12, 18)));
    }

    [Fact]
    public void Weekends_are_not_business_days()
    {
        Assert.False(Calendar.IsBusinessDay(new DateOnly(2025, 1, 11)));
        Assert.False(Calendar.IsBusinessDay(new DateOnly(2025, 1, 12)));
        Assert.True(Calendar.IsBusinessDay(new DateOnly(2025, 1, 13)));
    }

    [Fact]
    public void One_business_day_after_a_friday_is_the_monday() =>
        Assert.Equal(new DateOnly(2025, 1, 13), Calendar.AddBusinessDays(new DateOnly(2025, 1, 10), 1));

    [Fact]
    public void Five_business_days_after_a_monday_is_the_next_monday() =>
        Assert.Equal(new DateOnly(2025, 1, 13), Calendar.AddBusinessDays(new DateOnly(2025, 1, 6), 5));

    [Fact]
    public void Zero_business_days_returns_the_same_date() =>
        Assert.Equal(new DateOnly(2025, 1, 10), Calendar.AddBusinessDays(new DateOnly(2025, 1, 10), 0));

    [Fact]
    public void Negative_days_count_backwards() =>
        Assert.Equal(new DateOnly(2025, 1, 10), Calendar.AddBusinessDays(new DateOnly(2025, 1, 13), -1));

    [Fact]
    public void Easter_long_weekend_is_skipped() =>
        // Thursday 17 April 2025: Friday is Good Friday, Monday is Family Day, so the next business day is Tuesday.
        Assert.Equal(new DateOnly(2025, 4, 22), Calendar.AddBusinessDays(new DateOnly(2025, 4, 17), 1));

    [Fact]
    public void Year_end_holidays_are_skipped() =>
        // Mon 23 Dec 2024 + 3: Tue 24 (1), 25 and 26 are holidays, Fri 27 (2), Mon 30 (3).
        Assert.Equal(new DateOnly(2024, 12, 30), Calendar.AddBusinessDays(new DateOnly(2024, 12, 23), 3));

    [Fact]
    public void Counting_excludes_the_first_day_and_includes_the_last()
    {
        Assert.Equal(1, Calendar.CountBusinessDays(new DateOnly(2025, 1, 10), new DateOnly(2025, 1, 13)));
        Assert.Equal(5, Calendar.CountBusinessDays(new DateOnly(2025, 1, 6), new DateOnly(2025, 1, 13)));
        Assert.Equal(0, Calendar.CountBusinessDays(new DateOnly(2025, 1, 13), new DateOnly(2025, 1, 13)));
    }

    [Fact]
    public void Counting_skips_the_easter_long_weekend() =>
        Assert.Equal(1, Calendar.CountBusinessDays(new DateOnly(2025, 4, 17), new DateOnly(2025, 4, 22)));

    [Fact]
    public void Counting_backwards_gives_a_negative_number() =>
        Assert.Equal(-5, Calendar.CountBusinessDays(new DateOnly(2025, 1, 13), new DateOnly(2025, 1, 6)));

    [Fact]
    public void Add_and_count_agree()
    {
        var start = new DateOnly(2024, 12, 20);
        for (var days = 0; days <= 30; days++)
            Assert.Equal(days, Calendar.CountBusinessDays(start, Calendar.AddBusinessDays(start, days)));
    }

    [Fact]
    public void An_ad_hoc_holiday_is_not_a_business_day()
    {
        var declared = new DateOnly(2025, 1, 15);
        var calendar = new BusinessDayCalendar([declared]);

        Assert.True(Calendar.IsBusinessDay(declared));
        Assert.False(calendar.IsBusinessDay(declared));
        Assert.Equal(new DateOnly(2025, 1, 16), calendar.AddBusinessDays(new DateOnly(2025, 1, 14), 1));
    }
}
