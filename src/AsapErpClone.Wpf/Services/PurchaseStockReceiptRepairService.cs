using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Re-applies inbound stock for posted purchases that were skipped because the product
/// was marked Service / Non Stock at posting time.
/// </summary>
public sealed class PurchaseStockReceiptRepairService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly DocumentLineStore _documentLineStore;
    private readonly ErpWorkflowService _workflowService;
    private readonly ProductMasterLookupService _productMasterLookup;
    private readonly DataPersistenceOptions _options = DataPersistenceRuntime.Options;

    public PurchaseStockReceiptRepairService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        DocumentLineStore documentLineStore,
        ErpWorkflowService workflowService)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _documentLineStore = documentLineStore;
        _workflowService = workflowService;
        _productMasterLookup = new ProductMasterLookupService(recordStore, schemaCatalog);
    }

    public int ApplyMissingReceipts()
    {
        var ledger = LoadLedger();
        var purchasesSchema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var purchasesTable = _recordStore.Load(purchasesSchema);
        var applied = 0;

        foreach (DataRow purchaseRow in purchasesTable.Rows)
        {
            if (!ReadText(purchaseRow, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var purchaseNo = ReadText(purchaseRow, "purchaseNo");
            if (string.IsNullOrWhiteSpace(purchaseNo))
            {
                continue;
            }

            var warehouse = ReadText(purchaseRow, "warehouse");
            if (string.IsNullOrWhiteSpace(warehouse))
            {
                warehouse = new LocationLookupService(_recordStore).ResolveDefaultLocation();
            }

            var lines = _documentLineStore.Load("purchase-lines.json", purchaseNo);
            foreach (var line in lines)
            {
                if (line.Quantity <= 0)
                {
                    continue;
                }

                var lineSku = _productMasterLookup.ResolveSku(line.Sku, line.ProductName);
                if (string.IsNullOrWhiteSpace(lineSku) || ShouldTrackStock(lineSku))
                {
                    continue;
                }

                var ledgerKey = BuildLedgerKey(purchaseNo, line.LineNo);
                if (ledger.Contains(ledgerKey))
                {
                    continue;
                }

                var lineWarehouse = string.IsNullOrWhiteSpace(line.Warehouse) ? warehouse : line.Warehouse;
                _workflowService.ApplyInboundStockReceipt(
                    lineSku,
                    string.IsNullOrWhiteSpace(line.ProductName) ? lineSku : line.ProductName,
                    lineWarehouse,
                    line.Quantity);

                NormalizeProductForInventoryReceipt(lineSku);

                ledger.Add(ledgerKey);
                applied++;
            }
        }

        if (applied > 0)
        {
            SaveLedger(ledger);
        }

        return applied;
    }

    private bool ShouldTrackStock(string sku)
    {
        var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var productsTable = _recordStore.Load(productsSchema);
        foreach (DataRow row in productsTable.Rows)
        {
            if (!ReadText(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var stockType = ReadText(row, "stockType");
            var productType = ReadText(row, "productType");
            return !stockType.Equals("Non Stock", StringComparison.OrdinalIgnoreCase) &&
                   !productType.Equals("Service", StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private void NormalizeProductForInventoryReceipt(string sku)
    {
        var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var productsTable = _recordStore.Load(productsSchema);
        foreach (DataRow row in productsTable.Rows)
        {
            if (!ReadText(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var stockType = ReadText(row, "stockType");
            var productType = ReadText(row, "productType");
            if (!stockType.Equals("Non Stock", StringComparison.OrdinalIgnoreCase) &&
                !productType.Equals("Service", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (row.Table.Columns.Contains("stockType"))
            {
                row["stockType"] = "Stock Item";
            }

            if (row.Table.Columns.Contains("productType"))
            {
                row["productType"] = "Single";
            }

            _recordStore.Save(productsSchema, productsTable);
            return;
        }
    }

    private static string BuildLedgerKey(string purchaseNo, int lineNo) =>
        $"{purchaseNo.Trim()}|{lineNo.ToString(CultureInfo.InvariantCulture)}";

    private HashSet<string> LoadLedger()
    {
        EnsureSqlAvailable();
        return LoadLedgerFromSql();
    }

    private void SaveLedger(IEnumerable<string> entries)
    {
        var ordered = entries.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
        SaveLedgerToSql(ordered);
    }

    private void EnsureSqlAvailable()
    {
        if (!SqlPersistenceHelpers.CanUseSql(_options))
        {
            throw new InvalidOperationException(
                "SQL Server is required for purchase stock receipt repair. Configure a valid sqlConnectionString.");
        }
    }

    private HashSet<string> LoadLedgerFromSql()
    {
        EnsureLedgerTable();
        var results = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT [LedgerKey] FROM [dbo].[PurchaseStockReceiptLedger]";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (!reader.IsDBNull(0))
            {
                results.Add(reader.GetString(0));
            }
        }

        return results;
    }

    private void SaveLedgerToSql(IReadOnlyList<string> entries)
    {
        EnsureLedgerTable();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var transaction = connection.BeginTransaction();

        using (var deleteCommand = connection.CreateCommand())
        {
            deleteCommand.Transaction = transaction;
            deleteCommand.CommandText = "DELETE FROM [dbo].[PurchaseStockReceiptLedger]";
            deleteCommand.ExecuteNonQuery();
        }

        if (entries.Count > 0)
        {
            using var insertCommand = connection.CreateCommand();
            insertCommand.Transaction = transaction;
            insertCommand.CommandText = @"
INSERT INTO [dbo].[PurchaseStockReceiptLedger] ([LedgerKey])
VALUES (@ledgerKey)";
            insertCommand.Parameters.Add(new Microsoft.Data.SqlClient.SqlParameter("@ledgerKey", System.Data.SqlDbType.NVarChar, 200));

            foreach (var entry in entries)
            {
                insertCommand.Parameters["@ledgerKey"].Value = entry;
                insertCommand.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    private void EnsureLedgerTable()
    {
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        SqlPersistenceHelpers.EnsureCustomTable(connection, "PurchaseStockReceiptLedger", @"
IF OBJECT_ID(N'[dbo].[PurchaseStockReceiptLedger]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PurchaseStockReceiptLedger](
        [LedgerKey] NVARCHAR(200) NOT NULL PRIMARY KEY
    );
END");
    }

    private static string ReadText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }
}
