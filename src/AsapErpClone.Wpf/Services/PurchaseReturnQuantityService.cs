using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class PurchaseReturnQuantityService
{
    private const string PurchaseReturnLinesFile = "purchase-return-lines.json";

    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _lineStore;
    private readonly ModuleSchemaCatalog? _schemaCatalog;

    public PurchaseReturnQuantityService(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        ModuleSchemaCatalog? schemaCatalog = null)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyDictionary<string, decimal> LoadReturnedQuantitiesByLineKey(
        string purchaseNo,
        string? excludeReturnNo = null)
    {
        var returned = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            return returned;
        }

        var returnsTable = _recordStore.Load(ResolvePurchaseReturnsSchema());
        foreach (DataRow row in returnsTable.Rows)
        {
            if (ReadText(row, "status").Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var returnNo = ReadText(row, "returnNo");
            if (string.IsNullOrWhiteSpace(returnNo))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(excludeReturnNo) &&
                returnNo.Equals(excludeReturnNo.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var rowPurchaseNo = ReadText(row, "referenceBill");
            if (!rowPurchaseNo.Equals(purchaseNo.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var lines = _lineStore.Load(PurchaseReturnLinesFile, returnNo);
            foreach (var line in lines)
            {
                if (line.Quantity <= 0)
                {
                    continue;
                }

                var key = BuildLineKey(line.Sku, line.ProductName);
                returned[key] = returned.GetValueOrDefault(key) + line.Quantity;
            }
        }

        return returned;
    }

    public static string BuildLineKey(string sku, string productName)
    {
        if (!string.IsNullOrWhiteSpace(sku))
        {
            return $"sku:{sku.Trim()}";
        }

        return $"name:{productName.Trim()}";
    }

    private ModuleSchema ResolvePurchaseReturnsSchema()
    {
        if (_schemaCatalog is not null)
        {
            return _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        }

        return new ModuleSchema
        {
            Id = "purchase-returns",
            Title = "Purchase Returns",
            StorageFile = "purchase-returns.json",
            Fields =
            [
                new FieldSchema { Key = "returnNo", Label = "Return No", Required = true },
                new FieldSchema { Key = "referenceBill", Label = "Invoice No" },
                new FieldSchema { Key = "returnAmount", Label = "Return Amount", Type = "currency" },
                new FieldSchema { Key = "status", Label = "Status" }
            ]
        };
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
