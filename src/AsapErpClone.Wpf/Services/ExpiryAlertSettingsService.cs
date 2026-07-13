using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Reads/writes expiry alert settings from MS SQL table
/// <c>mod_settings_expiry_alerts</c> via the module record store.
/// Default row is seeded at app startup and by SQL migration/bootstrap.
/// </summary>
public sealed class ExpiryAlertSettingsService
{
    public const string ModuleId = "settings-expiry-alerts";
    public const string SqlTableName = "mod_settings_expiry_alerts";
    private const string WarningDaysField = "warningDays";

    public static readonly int[] SupportedWarningDays = [15, 30, 45];

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public ExpiryAlertSettingsService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public int GetWarningDays()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault(ModuleId, "Expiry Alert Settings");
        var table = _recordStore.Load(schema);
        if (EnsureDefaultRow(table))
        {
            TryPersist(schema, table);
        }

        if (table.Rows.Count == 0)
        {
            return 30;
        }

        return ParseWarningDays(table.Rows[0][WarningDaysField]?.ToString(), 30);
    }

    public string GetWarningDaysLabel() => $"{GetWarningDays()} days";

    /// <summary>
    /// Ensures the default warning period exists in SQL for the current database.
    /// Safe to call repeatedly; inserts only when the table has no rows.
    /// </summary>
    public void EnsureDefaultPersisted()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault(ModuleId, "Expiry Alert Settings");
        var table = _recordStore.Load(schema);
        if (!EnsureDefaultRow(table))
        {
            return;
        }

        TryPersist(schema, table);
    }

    private void TryPersist(ModuleSchema schema, DataTable table)
    {
        try
        {
            _recordStore.Save(schema, table);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("modified in another window", StringComparison.OrdinalIgnoreCase))
        {
            // Another window/session already seeded this setting into SQL.
        }
    }

    public static int ParseWarningDays(string? value, int fallback = 30)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var digits = new string(value.Trim().TakeWhile(ch => char.IsDigit(ch)).ToArray());
        if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) &&
            SupportedWarningDays.Contains(parsed))
        {
            return parsed;
        }

        return fallback;
    }

    public static string FormatWarningDaysOption(int days) => $"{days} days";

    private static bool EnsureDefaultRow(DataTable table)
    {
        if (table.Rows.Count > 0)
        {
            return false;
        }

        if (!table.Columns.Contains(WarningDaysField))
        {
            table.Columns.Add(WarningDaysField, typeof(string));
        }

        var row = table.NewRow();
        row[WarningDaysField] = FormatWarningDaysOption(30);
        table.Rows.Add(row);
        return true;
    }
}
