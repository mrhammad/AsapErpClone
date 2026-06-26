using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class JsonToSqlImporterService
{
    private readonly DataPersistenceOptions _options;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public JsonToSqlImporterService(DataPersistenceOptions options, ModuleSchemaCatalog schemaCatalog)
    {
        _options = options;
        _schemaCatalog = schemaCatalog;
    }

    public void ImportAll()
    {
        if (!SqlPersistenceHelpers.CanUseSql(_options))
        {
            return;
        }

        foreach (var module in _schemaCatalog.Modules)
        {
            ImportModule(module);
        }

        ImportDocumentLines("sales-lines.json");
        ImportDocumentLines("purchase-lines.json");
        ImportStockMovementLines();
        ImportDocumentPayments();
        ImportLoadFormInvoices();
        SetMarker("json-import-completed", DateTime.UtcNow.ToString("O"));
    }

    private void ImportModule(ModuleSchema module)
    {
        var store = new JsonRecordStore(_options.AppName);
        var sourceTable = ReadJsonTableOnly(store, module);
        if (sourceTable.Rows.Count == 0)
        {
            return;
        }

        var writer = new JsonRecordStore(_options.AppName);
        writer.Save(module, sourceTable);
    }

    private static DataTable ReadJsonTableOnly(JsonRecordStore store, ModuleSchema module)
    {
        var table = new DataTable(module.Title);
        foreach (var field in module.Fields)
        {
            table.Columns.Add(field.Key, typeof(string));
        }

        var fullPath = store.ResolveDataPath(module);
        if (!File.Exists(fullPath))
        {
            return table;
        }

        using var stream = File.OpenRead(fullPath);
        using var doc = System.Text.Json.JsonDocument.Parse(stream);
        if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
        {
            return table;
        }

        foreach (var element in doc.RootElement.EnumerateArray())
        {
            if (element.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                continue;
            }

            var row = table.NewRow();
            foreach (var field in module.Fields)
            {
                row[field.Key] = element.TryGetProperty(field.Key, out var property)
                    ? property.ToString()
                    : string.Empty;
            }

            table.Rows.Add(row);
        }

        return table;
    }

    private void ImportDocumentLines(string storageFile)
    {
        var lineStore = new DocumentLineStore(_options.AppName);
        var lines = lineStore.LoadAll(storageFile);
        var byDocument = lines
            .GroupBy(item => item.DocumentNo ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var group in byDocument)
        {
            lineStore.Save(storageFile, group.Key, group.OrderBy(item => item.LineNo).ToList());
        }
    }

    private void ImportStockMovementLines()
    {
        var stockStore = new StockMovementLineStore(_options.AppName);
        var adjustmentKeys = EnumerateDocumentKeysFromJson("stock-adjustment-lines.json");
        foreach (var key in adjustmentKeys)
        {
            var rows = stockStore.LoadAdjustmentLines(key);
            stockStore.SaveAdjustmentLines(key, rows);
        }

        var transferKeys = EnumerateDocumentKeysFromJson("stock-transfer-lines.json");
        foreach (var key in transferKeys)
        {
            var rows = stockStore.LoadTransferLines(key);
            stockStore.SaveTransferLines(key, rows);
        }
    }

    private void ImportDocumentPayments()
    {
        var paymentStore = new DocumentPaymentStore(_options.AppName);
        var rows = paymentStore.LoadAll();
        paymentStore.SaveAll(rows);
    }

    private void ImportLoadFormInvoices()
    {
        var store = new LoadFormInvoiceStore(_options.AppName);
        var keys = EnumerateLoadFormKeysFromJson();
        foreach (var key in keys)
        {
            var rows = store.Load(key);
            store.Save(key, rows);
        }
    }

    private HashSet<string> EnumerateDocumentKeysFromJson(string storageFile)
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            _options.AppName,
            "Data",
            storageFile);
        if (!File.Exists(root))
        {
            return [];
        }

        try
        {
            using var stream = File.OpenRead(root);
            var rows = System.Text.Json.JsonSerializer.Deserialize<List<DocumentLine>>(stream) ?? [];
            return rows.Select(item => item.DocumentNo ?? string.Empty)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return [];
        }
    }

    private HashSet<string> EnumerateLoadFormKeysFromJson()
    {
        var file = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            _options.AppName,
            "Data",
            "load-form-invoices.json");
        if (!File.Exists(file))
        {
            return [];
        }

        try
        {
            using var stream = File.OpenRead(file);
            var rows = System.Text.Json.JsonSerializer.Deserialize<List<LoadFormInvoiceEntry>>(stream) ?? [];
            return rows.Select(item => item.LoadFormNo ?? string.Empty)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return [];
        }
    }

    private void SetMarker(string key, string value)
    {
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"
MERGE [dbo].[MigrationMarkers] AS target
USING (SELECT @key AS [MarkerKey], @value AS [MarkerValue]) AS source
ON target.[MarkerKey] = source.[MarkerKey]
WHEN MATCHED THEN
    UPDATE SET [MarkerValue] = source.[MarkerValue], [UpdatedAt] = SYSUTCDATETIME()
WHEN NOT MATCHED THEN
    INSERT ([MarkerKey], [MarkerValue], [UpdatedAt])
    VALUES (source.[MarkerKey], source.[MarkerValue], SYSUTCDATETIME());";
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@value", value);
        command.ExecuteNonQuery();
    }
}
