using System.Data;
using System.Globalization;
using System.Text.Json;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Re-applies inbound stock for posted purchases that were skipped because the product
/// was marked Service / Non Stock at posting time.
/// </summary>
public sealed class PurchaseStockReceiptRepairService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly DocumentLineStore _documentLineStore;
    private readonly ErpWorkflowService _workflowService;
    private readonly ProductMasterLookupService _productMasterLookup;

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
        var path = ResolveLedgerPath();
        if (!File.Exists(path))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var json = File.ReadAllText(path);
            var entries = JsonSerializer.Deserialize<List<string>>(json, SerializerOptions) ?? [];
            return entries.ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveLedger(IEnumerable<string> entries)
    {
        var path = ResolveLedgerPath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(entries.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList(), SerializerOptions);
        File.WriteAllText(path, json);
    }

    private string ResolveLedgerPath()
    {
        var sampleSchema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var dataDirectory = Path.GetDirectoryName(_recordStore.ResolveDataPath(sampleSchema))!;
        return Path.Combine(dataDirectory, "purchase-stock-receipt-repairs.json");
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
