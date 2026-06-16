using System.Data;
using System.Globalization;

namespace AsapErpClone.Wpf.Services;

public static class FiscalYearService
{
    public const string ActiveValue = "Active";
    public const string InactiveValue = "Inactive";
    public const string ClosedValue = "Closed";
    public const string OpenValue = "Open";

    public static bool TryValidateValues(
        IDictionary<string, string?> values,
        out string errorMessage)
    {
        var yearName = ReadValue(values, "yearName");
        if (string.IsNullOrWhiteSpace(yearName))
        {
            errorMessage = "Year Name is required.";
            return false;
        }

        if (!TryParseDate(ReadValue(values, "startDate"), out var startDate))
        {
            errorMessage = "Start Date is required.";
            return false;
        }

        if (!TryParseDate(ReadValue(values, "endDate"), out var endDate))
        {
            errorMessage = "End Date is required.";
            return false;
        }

        if (endDate.Date < startDate.Date)
        {
            errorMessage = "End Date cannot be earlier than Start Date.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    public static void ApplyValuesToRow(DataRow row, IDictionary<string, string?> values)
    {
        row["yearName"] = ReadValue(values, "yearName");
        row["startDate"] = FormatStorageDate(ReadValue(values, "startDate"));
        row["endDate"] = FormatStorageDate(ReadValue(values, "endDate"));
        row["status"] = NormalizeStatus(ReadValue(values, "status", InactiveValue));
        row["notes"] = ReadValue(values, "notes");

        if (!row.Table.Columns.Contains("isClosed") ||
            string.IsNullOrWhiteSpace(row["isClosed"]?.ToString()))
        {
            row["isClosed"] = OpenValue;
        }

        if (IsActiveStatus(row["status"]?.ToString()))
        {
            row["isActive"] = ActiveValue;
        }
        else
        {
            row["isActive"] = InactiveValue;
        }
    }

    public static void ApplyActivationRules(DataTable table, DataRow targetRow)
    {
        EnsureColumns(table);

        if (RowIsActive(targetRow["isActive"]?.ToString()))
        {
            foreach (DataRow row in table.Rows)
            {
                if (ReferenceEquals(row, targetRow))
                {
                    continue;
                }

                row["isActive"] = InactiveValue;
                if (IsActiveStatus(row["status"]?.ToString()))
                {
                    row["status"] = InactiveValue;
                }
            }

            targetRow["isActive"] = ActiveValue;
            targetRow["status"] = ActiveValue;
            return;
        }

        targetRow["isActive"] = InactiveValue;
    }

    public static void ActivateRow(DataTable table, DataRow targetRow)
    {
        EnsureColumns(table);
        foreach (DataRow row in table.Rows)
        {
            row["isActive"] = InactiveValue;
            if (!ReferenceEquals(row, targetRow) && IsActiveStatus(row["status"]?.ToString()))
            {
                row["status"] = InactiveValue;
            }
        }

        targetRow["isActive"] = ActiveValue;
        targetRow["status"] = ActiveValue;
    }

    public static void EnsureColumns(DataTable table)
    {
        AddColumnIfMissing(table, "yearName");
        AddColumnIfMissing(table, "startDate");
        AddColumnIfMissing(table, "endDate");
        AddColumnIfMissing(table, "status");
        AddColumnIfMissing(table, "isActive");
        AddColumnIfMissing(table, "isClosed");
        AddColumnIfMissing(table, "notes");
    }

    public static void EnsureDefaults(DataTable table)
    {
        EnsureColumns(table);
        foreach (DataRow row in table.Rows)
        {
            if (string.IsNullOrWhiteSpace(row["status"]?.ToString()))
            {
                row["status"] = InactiveValue;
            }

            if (string.IsNullOrWhiteSpace(row["isActive"]?.ToString()))
            {
                row["isActive"] = InactiveValue;
            }

            if (string.IsNullOrWhiteSpace(row["isClosed"]?.ToString()))
            {
                row["isClosed"] = OpenValue;
            }
        }

        if (!table.Rows.Cast<DataRow>().Any(row => RowIsActive(row["isActive"]?.ToString())))
        {
            var candidate = table.Rows.Cast<DataRow>()
                .FirstOrDefault(row => IsActiveStatus(row["status"]?.ToString()));
            if (candidate is not null)
            {
                ActivateRow(table, candidate);
            }
        }
    }

    private static void AddColumnIfMissing(DataTable table, string columnName)
    {
        if (!table.Columns.Contains(columnName))
        {
            table.Columns.Add(columnName, typeof(string));
        }
    }

    private static string ReadValue(IDictionary<string, string?> values, string key, string fallback = "") =>
        values.TryGetValue(key, out var value) ? value?.Trim() ?? fallback : fallback;

    private static bool TryParseDate(string text, out DateTime date)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            date = default;
            return false;
        }

        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out date);
    }

    private static string FormatStorageDate(string text) =>
        TryParseDate(text, out var date)
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : text.Trim();

    private static string NormalizeStatus(string status) =>
        IsActiveStatus(status) ? ActiveValue : InactiveValue;

    private static bool IsActiveStatus(string? status) =>
        status?.Equals(ActiveValue, StringComparison.OrdinalIgnoreCase) == true;

    private static bool RowIsActive(string? isActive) =>
        isActive?.Equals(ActiveValue, StringComparison.OrdinalIgnoreCase) == true ||
        isActive?.Equals("Yes", StringComparison.OrdinalIgnoreCase) == true;
}
