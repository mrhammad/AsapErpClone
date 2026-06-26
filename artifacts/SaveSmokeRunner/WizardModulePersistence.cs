using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace SaveSmokeRunner;

internal static class WizardModulePersistence
{
    public static void AddRecord(
        JsonRecordStore store,
        ModuleSchema schema,
        IReadOnlyDictionary<string, string?> values,
        string keyField,
        string keyValue)
    {
        var table = store.Load(schema);
        var row = table.NewRow();
        foreach (var field in schema.Fields)
        {
            if (!table.Columns.Contains(field.Key))
            {
                continue;
            }

            row[field.Key] = values.TryGetValue(field.Key, out var value)
                ? value ?? string.Empty
                : string.Empty;
        }

        if (table.Columns.Contains(keyField))
        {
            row[keyField] = keyValue;
        }

        if (schema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            ApplyContactDefaults(row, table, keyValue);
        }
        else if (schema.Id.Equals("accounting-fiscal-years", StringComparison.OrdinalIgnoreCase))
        {
            var mutableValues = ToMutableValues(values);
            FiscalYearService.ApplyValuesToRow(row, mutableValues);
            FiscalYearService.ApplyActivationRules(table, row);
        }
        else if (schema.Id.Equals("accounting-tax-schedules", StringComparison.OrdinalIgnoreCase))
        {
            var taxService = new TaxScheduleService(store, new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog());
            var mutableValues = ToMutableValues(values);
            taxService.ApplyValuesToRow(row, mutableValues);
            taxService.ApplyDefaultRules(table, row);
        }

        table.Rows.Add(row);
        store.Save(schema, table);
    }

    public static void AssertExists(
        JsonRecordStore store,
        ModuleSchema schema,
        string keyField,
        string keyValue)
    {
        var table = store.Load(schema);
        if (!table.Columns.Contains(keyField))
        {
            throw new InvalidOperationException($"Module {schema.Id} has no column '{keyField}'.");
        }

        var found = table.Rows.Cast<DataRow>().Any(row =>
            string.Equals(row[keyField]?.ToString(), keyValue, StringComparison.OrdinalIgnoreCase));
        if (!found)
        {
            throw new InvalidOperationException(
                $"Record {keyField}={keyValue} not found in {schema.Id} after wizard save.");
        }
    }

    public static void DeleteIfExists(
        JsonRecordStore store,
        ModuleSchema schema,
        string keyField,
        string keyValue)
    {
        var table = store.Load(schema);
        if (!table.Columns.Contains(keyField))
        {
            return;
        }

        var rows = table.Rows.Cast<DataRow>()
            .Where(row => string.Equals(row[keyField]?.ToString(), keyValue, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (rows.Count == 0)
        {
            return;
        }

        foreach (var row in rows)
        {
            row.Delete();
        }

        store.Save(schema, table);
    }

    private static Dictionary<string, string?> ToMutableValues(IReadOnlyDictionary<string, string?> values) =>
        values.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);

    private static void ApplyContactDefaults(DataRow row, DataTable table, string contactCode)
    {
        if (table.Columns.Contains("contactCode") && string.IsNullOrWhiteSpace(row["contactCode"]?.ToString()))
        {
            row["contactCode"] = contactCode;
        }

        if (table.Columns.Contains("contactName") && string.IsNullOrWhiteSpace(row["contactName"]?.ToString()))
        {
            var first = table.Columns.Contains("firstName") ? row["firstName"]?.ToString() ?? string.Empty : string.Empty;
            var last = table.Columns.Contains("lastName") ? row["lastName"]?.ToString() ?? string.Empty : string.Empty;
            row["contactName"] = $"{first} {last}".Trim();
        }

        if (table.Columns.Contains("businessType") && string.IsNullOrWhiteSpace(row["businessType"]?.ToString()))
        {
            row["businessType"] = "Individual";
        }

        if (table.Columns.Contains("status") && string.IsNullOrWhiteSpace(row["status"]?.ToString()))
        {
            row["status"] = "Active";
        }

        if (table.Columns.Contains("filer") && string.IsNullOrWhiteSpace(row["filer"]?.ToString()))
        {
            row["filer"] = "Filer";
        }

        if (table.Columns.Contains("opening") && string.IsNullOrWhiteSpace(row["opening"]?.ToString()))
        {
            row["opening"] = "0.00";
        }
    }

    public static string ReadRowText(DataRow row, string column)
    {
        return row.Table.Columns.Contains(column)
            ? row[column]?.ToString()?.Trim() ?? string.Empty
            : string.Empty;
    }

    public static decimal ReadDecimal(DataRow row, string column)
    {
        var text = ReadRowText(row, column).Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }
}
