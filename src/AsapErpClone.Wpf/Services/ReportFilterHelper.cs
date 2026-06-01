using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public static class ReportFilterHelper
{
    public static readonly string[] DatePresets =
    [
        "Custom",
        "Today",
        "Yesterday",
        "Last 7 Days",
        "This Month",
        "Last Month",
        "This Year",
        "Last Year",
        "Current Financial Year",
        "Last Financial Year"
    ];

    public static DateRangeFilter WithResolvedDates(DateRangeFilter filter)
    {
        var (from, to) = ResolveDateRange(filter);
        return new DateRangeFilter
        {
            DatePreset = filter.DatePreset,
            FromDate = from,
            ToDate = to,
            GridSearch = filter.GridSearch,
            OptionOne = filter.OptionOne,
            OptionTwo = filter.OptionTwo,
            OptionThree = filter.OptionThree,
            OptionFour = filter.OptionFour,
            OptionFive = filter.OptionFive
        };
    }

    public static (DateTime? From, DateTime? To) ResolveDateRange(DateRangeFilter filter)
    {
        var today = DateTime.Today;
        if (string.IsNullOrWhiteSpace(filter.DatePreset) ||
            filter.DatePreset.Equals("Custom", StringComparison.OrdinalIgnoreCase))
        {
            return (filter.FromDate?.Date, filter.ToDate?.Date);
        }

        return filter.DatePreset switch
        {
            "Today" => (today, today),
            "Yesterday" => (today.AddDays(-1), today.AddDays(-1)),
            "Last 7 Days" => (today.AddDays(-6), today),
            "This Month" => (new DateTime(today.Year, today.Month, 1), today),
            "Last Month" => LastMonthRange(today),
            "This Year" => (new DateTime(today.Year, 1, 1), today),
            "Last Year" => (new DateTime(today.Year - 1, 1, 1), new DateTime(today.Year - 1, 12, 31)),
            "Current Financial Year" => FinancialYearRange(today, current: true),
            "Last Financial Year" => FinancialYearRange(today, current: false),
            _ => (filter.FromDate?.Date, filter.ToDate?.Date)
        };
    }

    public static bool InDateRange(DateTime date, DateRangeFilter filter)
    {
        var resolved = WithResolvedDates(filter);
        if (resolved.FromDate.HasValue && date.Date < resolved.FromDate.Value.Date)
        {
            return false;
        }

        if (resolved.ToDate.HasValue && date.Date > resolved.ToDate.Value.Date)
        {
            return false;
        }

        return true;
    }

    public static bool MatchesOption(string selected, string actual, string allLabel = "All")
    {
        if (string.IsNullOrWhiteSpace(selected) ||
            selected.Equals(allLabel, StringComparison.OrdinalIgnoreCase) ||
            selected.StartsWith("All ", StringComparison.OrdinalIgnoreCase) ||
            selected.Equals("Please Select", StringComparison.OrdinalIgnoreCase) ||
            selected.Equals("None", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return actual.Equals(selected, StringComparison.OrdinalIgnoreCase);
    }

    private static (DateTime From, DateTime To) LastMonthRange(DateTime today)
    {
        var firstOfThisMonth = new DateTime(today.Year, today.Month, 1);
        var lastMonthEnd = firstOfThisMonth.AddDays(-1);
        var lastMonthStart = new DateTime(lastMonthEnd.Year, lastMonthEnd.Month, 1);
        return (lastMonthStart, lastMonthEnd);
    }

    private static (DateTime From, DateTime To) FinancialYearRange(DateTime today, bool current)
    {
        var year = today.Month >= 7 ? today.Year : today.Year - 1;
        if (!current)
        {
            year -= 1;
        }

        var from = new DateTime(year, 7, 1);
        var to = from.AddYears(1).AddDays(-1);
        if (current && to > today)
        {
            to = today;
        }

        return (from, to);
    }
}
