using BudgetGate.Domain.Budgets;

namespace BudgetGate.UnitTests.Domain;

public class FinancialYearCalendarTests
{
    private static readonly FinancialYearCalendar April = new(4);
    private static readonly FinancialYearCalendar January = new(1);

    [Theory]
    [InlineData("2026-03-31", 2025)]
    [InlineData("2026-04-01", 2026)]
    [InlineData("2025-12-31", 2025)]
    [InlineData("2026-01-01", 2025)]
    public void Year_is_the_calendar_year_in_which_it_started(string date, int year)
    {
        Assert.Equal(year, April.YearOf(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Year_runs_from_the_first_of_the_start_month_to_the_day_before_the_next_start()
    {
        Assert.Equal(new FinancialYearPeriod(2025, "2025/26", new DateOnly(2025, 4, 1), new DateOnly(2026, 3, 31)), April.Period(2025));
    }

    [Fact]
    public void Label_wraps_the_century()
    {
        Assert.Equal("2099/00", April.Label(2099));
    }

    [Fact]
    public void Calendar_year_budgets_use_the_plain_year()
    {
        Assert.Equal(2026, January.YearOf(new DateOnly(2026, 1, 1)));
        Assert.Equal(2026, January.YearOf(new DateOnly(2026, 12, 31)));
        Assert.Equal(new FinancialYearPeriod(2024, "2024", new DateOnly(2024, 1, 1), new DateOnly(2024, 12, 31)), January.Period(2024));
    }

    [Fact]
    public void March_start_ends_on_the_last_day_of_february()
    {
        var march = new FinancialYearCalendar(3);

        Assert.Equal(new DateOnly(2028, 2, 29), march.EndOf(2027));
        Assert.Equal(new DateOnly(2027, 2, 28), march.EndOf(2026));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void Start_month_must_be_a_month(int month)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FinancialYearCalendar(month));
    }

    [Theory]
    [InlineData("2025-03-31", 0)]
    [InlineData("2025-04-01", 0.3)]
    [InlineData("2026-03-16", 95.9)]
    [InlineData("2026-03-31", 100)]
    [InlineData("2026-06-01", 100)]
    public void Elapsed_share_counts_whole_days(string date, decimal percent)
    {
        Assert.Equal(percent, April.ElapsedPercent(2025, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Elapsed_share_allows_for_leap_years()
    {
        Assert.Equal(50m, April.ElapsedPercent(2027, new DateOnly(2027, 9, 30)));
    }
}
