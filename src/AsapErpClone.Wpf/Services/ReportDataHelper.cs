using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

internal static class ReportDataHelper
{
    public static string ReadText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    public static decimal ReadDecimal(DataRow row, string column)
    {
        var text = ReadText(row, column);
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }

    public static DateTime? ReadDate(DataRow row, string column)
    {
        var text = ReadText(row, column);
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
            ? date
            : null;
    }

    public static bool IsPosted(DataRow row) =>
        ReadText(row, "postingStatus", "Draft").Equals("Posted", StringComparison.OrdinalIgnoreCase);

    public static string FormatAmount(decimal value) =>
        value.ToString("N2", CultureInfo.InvariantCulture);

    public static string FormatDate(DateTime date) =>
        date.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);

    public static List<ReportTableRow> ApplySearch(IReadOnlyList<ReportTableRow> rows, string search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return Renumber(rows);
        }

        return Renumber(rows
            .Where(row =>
                row.Col1.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Col2.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Col3.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Col4.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Col5.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Col6.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Col7.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Col8.Contains(search, StringComparison.OrdinalIgnoreCase))
            .ToList());
    }

    public static List<ReportTableRow> Renumber(IReadOnlyList<ReportTableRow> rows) =>
        rows.Select((row, index) =>
        {
            row.RowNo = index + 1;
            return row;
        }).ToList();

    public static string BuildDateFilterSummary(DateRangeFilter filter, params (string Label, string Value)[] extras)
    {
        var from = filter.FromDate?.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture) ?? "Any";
        var to = filter.ToDate?.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture) ?? "Any";
        var parts = new List<string> { $"From: {from}", $"To: {to}" };
        parts.AddRange(extras.Select(extra => $"{extra.Label}: {extra.Value}"));
        return string.Join(" | ", parts);
    }
}
