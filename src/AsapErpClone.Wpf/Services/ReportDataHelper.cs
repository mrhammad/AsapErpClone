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
        return TransactionDateTimeHelper.TryParse(text, out var date) ? date : null;
    }

    public static DateTime? ReadDateTime(DataRow row, string column) => ReadDate(row, column);

    public static string FormatDateTime(DateTime date) => TransactionDateTimeHelper.FormatDisplay(date);

    public static string FormatTransactionDateTime(DateTime date) => TransactionDateTimeHelper.FormatDisplay(date);

    public static string FormatTransactionDate(DateTime date) => TransactionDateTimeHelper.FormatDateOnly(date);

    public static string FormatTransactionTime(DateTime date) => TransactionDateTimeHelper.FormatTimeOnly(date);

    public static bool IsPosted(DataRow row) =>
        ReadText(row, "postingStatus", "Draft").Equals("Posted", StringComparison.OrdinalIgnoreCase);

    public static bool IsPartyLedgerDocument(DataRow row)
    {
        var status = ReadText(row, "postingStatus", "Draft");
        if (status.Equals("Void", StringComparison.OrdinalIgnoreCase) ||
            status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public static bool IsStockLedgerDocument(DataRow row) => IsPosted(row);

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
                RowMatchesSearch(row, search))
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
        var resolved = ReportFilterHelper.WithResolvedDates(filter);
        var preset = string.IsNullOrWhiteSpace(filter.DatePreset) ? "Custom" : filter.DatePreset;
        var from = resolved.FromDate?.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture) ?? "Any";
        var to = resolved.ToDate?.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture) ?? "Any";
        var parts = new List<string> { $"Period: {preset}", $"From: {from}", $"To: {to}" };
        parts.AddRange(extras.Select(extra => $"{extra.Label}: {extra.Value}"));
        return string.Join(" | ", parts);
    }

    private static bool RowMatchesSearch(ReportTableRow row, string search)
    {
        for (var index = 1; index <= 16; index++)
        {
            if (row.GetValue($"Col{index}").Contains(search, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static Dictionary<string, DataRow> IndexRowsBy(
        IEnumerable<DataRow> rows,
        string column,
        StringComparer? comparer = null)
    {
        comparer ??= StringComparer.OrdinalIgnoreCase;
        var dictionary = new Dictionary<string, DataRow>(comparer);
        foreach (var row in rows)
        {
            var key = ReadText(row, column);
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            dictionary[key] = row;
        }

        return dictionary;
    }
}
