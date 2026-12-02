using System.Globalization;

namespace BudgetGate.Domain.Budgets;

public sealed record FinancialYearPeriod(int Year, string Label, DateOnly Start, DateOnly End);

/// <summary>
/// Financial years start on the first day of a configured month and are numbered by the calendar year in
/// which they start: with an April start, financial year 2026 runs from 1 April 2026 to 31 March 2027 and
/// is labelled "2026/27".
/// </summary>
public sealed class FinancialYearCalendar
{
    public FinancialYearCalendar(int startMonth)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startMonth, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(startMonth, 12);
        StartMonth = startMonth;
    }

    public int StartMonth { get; }

    public int YearOf(DateOnly date) => date.Month >= StartMonth ? date.Year : date.Year - 1;

    public DateOnly StartOf(int year) => new(year, StartMonth, 1);

    public DateOnly EndOf(int year) => StartOf(year + 1).AddDays(-1);

    public string Label(int year) => StartMonth == 1
        ? year.ToString(CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{year}/{(year + 1) % 100:00}");

    public FinancialYearPeriod Period(int year) => new(year, Label(year), StartOf(year), EndOf(year));

    /// <summary>The share of the year that has passed by the end of <paramref name="date"/>, from 0 to 100, with one decimal.</summary>
    public decimal ElapsedPercent(int year, DateOnly date)
    {
        var start = StartOf(year);
        var end = EndOf(year);
        if (date < start)
        {
            return 0m;
        }

        if (date >= end)
        {
            return 100m;
        }

        var days = end.DayNumber - start.DayNumber + 1;
        var elapsed = date.DayNumber - start.DayNumber + 1;
        return decimal.Round(elapsed * 100m / days, 1, MidpointRounding.AwayFromZero);
    }
}
