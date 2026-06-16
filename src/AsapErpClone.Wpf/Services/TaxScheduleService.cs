using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class TaxScheduleService
{
    public const string ActiveStatus = "Active";
    public const string InactiveStatus = "Inactive";
    public const string DefaultYes = "Yes";
    public const string DefaultNo = "No";

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private DataTable? _cachedTable;

    public TaxScheduleService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public ModuleSchema Schema =>
        _schemaCatalog.GetSchemaOrDefault("accounting-tax-schedules", "Tax Schedules");

    public DataTable LoadTable(bool reload = false)
    {
        if (!reload && _cachedTable is not null)
        {
            return _cachedTable;
        }

        _cachedTable = _recordStore.Load(Schema);
        EnsureColumns(_cachedTable);
        EnsureDefaults(_cachedTable);
        return _cachedTable;
    }

    public void InvalidateCache() => _cachedTable = null;

    public IReadOnlyList<TaxScheduleOption> LoadActiveOptions()
    {
        return LoadTable().Rows
            .Cast<DataRow>()
            .Where(row => ReadText(row, "status").Equals(ActiveStatus, StringComparison.OrdinalIgnoreCase))
            .OrderBy(row => ParseInt(ReadText(row, "sortOrder")))
            .ThenBy(row => ReadText(row, "scheduleName"), StringComparer.OrdinalIgnoreCase)
            .Select(row => new TaxScheduleOption(
                ReadText(row, "scheduleCode"),
                ReadText(row, "scheduleName"),
                FormatOptionLabel(ReadText(row, "scheduleName"), ReadText(row, "scheduleCode")),
                ReadText(row, "isDefault").Equals(DefaultYes, StringComparison.OrdinalIgnoreCase)))
            .Where(option => !string.IsNullOrWhiteSpace(option.Code))
            .ToList();
    }

    public TaxScheduleRates? ResolveRates(string? scheduleReference, bool customerIsFiler)
    {
        if (string.IsNullOrWhiteSpace(scheduleReference))
        {
            return null;
        }

        var row = FindScheduleRow(scheduleReference);
        if (row is null)
        {
            return null;
        }

        return new TaxScheduleRates
        {
            ScheduleCode = ReadText(row, "scheduleCode"),
            ScheduleName = ReadText(row, "scheduleName"),
            GstRate = ReadDecimal(row, customerIsFiler ? "gstRateFiler" : "gstRateNonFiler"),
            AdtRate = ReadDecimal(row, customerIsFiler ? "adtRateFiler" : "adtRateNonFiler")
        };
    }

    public TaxScheduleRates ResolveProductLineRates(DataRow productRow, bool customerIsFiler)
    {
        var scheduleRef = productRow.Table.Columns.Contains("taxSchedule")
            ? ReadText(productRow, "taxSchedule")
            : string.Empty;

        if (string.IsNullOrWhiteSpace(scheduleRef))
        {
            scheduleRef = LoadActiveOptions()
                .FirstOrDefault(option => option.IsDefault)
                ?.Code ?? string.Empty;
        }

        var resolved = ResolveRates(scheduleRef, customerIsFiler);
        if (resolved is not null)
        {
            return resolved;
        }

        return ResolveLegacyProductRates(productRow);
    }

    public static bool TryValidateValues(IDictionary<string, string?> values, out string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(ReadValue(values, "scheduleName")))
        {
            errorMessage = "Schedule Name is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(ReadValue(values, "scheduleCode")))
        {
            errorMessage = "Code is required.";
            return false;
        }

        if (!TryParseRate(ReadValue(values, "gstRateFiler"), out _) ||
            !TryParseRate(ReadValue(values, "gstRateNonFiler"), out _) ||
            !TryParseRate(ReadValue(values, "adtRateFiler"), out _) ||
            !TryParseRate(ReadValue(values, "adtRateNonFiler"), out _))
        {
            errorMessage = "Tax rates must be valid numbers.";
            return false;
        }

        errorMessage = string.Empty;
        return true;
    }

    public void ApplyValuesToRow(DataRow row, IDictionary<string, string?> values)
    {
        row["scheduleName"] = ReadValue(values, "scheduleName");
        row["scheduleCode"] = ReadValue(values, "scheduleCode").ToUpperInvariant();
        row["sortOrder"] = ParseInt(ReadValue(values, "sortOrder")).ToString(CultureInfo.InvariantCulture);
        row["description"] = ReadValue(values, "description");
        row["gstRateFiler"] = FormatRate(ReadValue(values, "gstRateFiler"));
        row["gstRateNonFiler"] = FormatRate(ReadValue(values, "gstRateNonFiler"));
        row["adtRateFiler"] = FormatRate(ReadValue(values, "adtRateFiler"));
        row["adtRateNonFiler"] = FormatRate(ReadValue(values, "adtRateNonFiler"));
        row["status"] = NormalizeStatus(ReadValue(values, "status", InactiveStatus));
        row["isDefault"] = values.TryGetValue("isDefault", out var isDefault) &&
                           (isDefault?.Equals(true.ToString(), StringComparison.OrdinalIgnoreCase) == true ||
                            isDefault?.Equals(DefaultYes, StringComparison.OrdinalIgnoreCase) == true)
            ? DefaultYes
            : DefaultNo;
    }

    public void ApplyDefaultRules(DataTable table, DataRow targetRow)
    {
        EnsureColumns(table);
        if (!ReadText(targetRow, "isDefault").Equals(DefaultYes, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (DataRow row in table.Rows)
        {
            if (ReferenceEquals(row, targetRow))
            {
                continue;
            }

            row["isDefault"] = DefaultNo;
        }
    }

    public void EnsureDefaults(DataTable table)
    {
        EnsureColumns(table);
        foreach (DataRow row in table.Rows)
        {
            row["status"] = string.IsNullOrWhiteSpace(ReadText(row, "status")) ? InactiveStatus : ReadText(row, "status");
            row["isDefault"] = string.IsNullOrWhiteSpace(ReadText(row, "isDefault")) ? DefaultNo : ReadText(row, "isDefault");
        }

        if (!table.Rows.Cast<DataRow>().Any(row => ReadText(row, "isDefault").Equals(DefaultYes, StringComparison.OrdinalIgnoreCase)))
        {
            var active = table.Rows.Cast<DataRow>()
                .FirstOrDefault(row => ReadText(row, "status").Equals(ActiveStatus, StringComparison.OrdinalIgnoreCase));
            if (active is not null)
            {
                active["isDefault"] = DefaultYes;
            }
        }
    }

    public static bool IsCustomerFiler(string? filerStatus) =>
        !string.IsNullOrWhiteSpace(filerStatus) &&
        filerStatus.Contains("non", StringComparison.OrdinalIgnoreCase) == false;

    public static string FormatPercentDisplay(decimal rate) => $"{rate:0.00}%";

    private DataRow? FindScheduleRow(string scheduleReference)
    {
        var normalized = scheduleReference.Trim();
        return LoadTable().Rows
            .Cast<DataRow>()
            .FirstOrDefault(row =>
                ReadText(row, "scheduleCode").Equals(normalized, StringComparison.OrdinalIgnoreCase) ||
                ReadText(row, "scheduleName").Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static TaxScheduleRates ResolveLegacyProductRates(DataRow productRow)
    {
        var manualRate = ReadDecimal(productRow, "manualTaxRate");
        if (manualRate <= 0)
        {
            var taxStructure = ReadText(productRow, "taxStructure");
            if (taxStructure.Contains("15", StringComparison.OrdinalIgnoreCase))
            {
                manualRate = 15m;
            }
            else if (taxStructure.Contains("10", StringComparison.OrdinalIgnoreCase))
            {
                manualRate = 10m;
            }
            else if (taxStructure.Contains("5", StringComparison.OrdinalIgnoreCase))
            {
                manualRate = 5m;
            }
        }

        return new TaxScheduleRates
        {
            ScheduleCode = string.Empty,
            ScheduleName = string.Empty,
            GstRate = manualRate,
            AdtRate = 0
        };
    }

    private static void EnsureColumns(DataTable table)
    {
        AddColumnIfMissing(table, "scheduleName");
        AddColumnIfMissing(table, "scheduleCode");
        AddColumnIfMissing(table, "sortOrder");
        AddColumnIfMissing(table, "description");
        AddColumnIfMissing(table, "gstRateFiler");
        AddColumnIfMissing(table, "gstRateNonFiler");
        AddColumnIfMissing(table, "adtRateFiler");
        AddColumnIfMissing(table, "adtRateNonFiler");
        AddColumnIfMissing(table, "isDefault");
        AddColumnIfMissing(table, "status");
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

    private static string ReadText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static decimal ReadDecimal(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return 0;
        }

        return decimal.TryParse(row[column]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;
    }

    private static int ParseInt(string? text) =>
        int.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private static string NormalizeStatus(string status) =>
        status.Equals(ActiveStatus, StringComparison.OrdinalIgnoreCase) ? ActiveStatus : InactiveStatus;

    private static bool TryParseRate(string text, out decimal rate) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out rate);

    private static string FormatRate(string text) =>
        TryParseRate(text, out var rate) ? rate.ToString("0.##", CultureInfo.InvariantCulture) : "0";

    private static string FormatOptionLabel(string name, string code) =>
        string.IsNullOrWhiteSpace(name) ? code : $"{name} ({code})";
}

public sealed record TaxScheduleOption(
    string Code,
    string Name,
    string DisplayLabel,
    bool IsDefault);
