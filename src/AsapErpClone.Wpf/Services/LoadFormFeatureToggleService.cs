using System.Data;

namespace AsapErpClone.Wpf.Services;

public sealed class LoadFormFeatureToggleService
{
    public const string ModuleId = "settings-load-form-control";
    private const string EnabledField = "loadFormEnabled";

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public LoadFormFeatureToggleService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public bool IsEnabled()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault(ModuleId, "Load Form Controls");
        var table = _recordStore.Load(schema);
        EnsureDefaultRow(table);
        return table.Rows.Count == 0 || ReadBool(table.Rows[0], EnabledField, true);
    }

    public void EnsureDefaultPersisted()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault(ModuleId, "Load Form Controls");
        var table = _recordStore.Load(schema);
        if (!EnsureDefaultRow(table))
        {
            return;
        }

        try
        {
            _recordStore.Save(schema, table);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("modified in another window", StringComparison.OrdinalIgnoreCase))
        {
            // Another window/session already seeded this setting.
        }
    }

    private static bool EnsureDefaultRow(DataTable table)
    {
        if (table.Rows.Count > 0)
        {
            return false;
        }

        if (!table.Columns.Contains(EnabledField))
        {
            table.Columns.Add(EnabledField, typeof(string));
        }

        var row = table.NewRow();
        row[EnabledField] = "true";
        table.Rows.Add(row);
        return true;
    }

    private static bool ReadBool(DataRow row, string column, bool fallback)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var text = row[column]?.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        return text.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               text.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
               text == "1";
    }
}
