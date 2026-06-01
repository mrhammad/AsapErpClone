using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class SalesReturnQuantityService
{
    private const string SalesReturnLinesFile = "sales-return-lines.json";

    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _lineStore;
    private readonly ModuleSchemaCatalog? _schemaCatalog;

    public SalesReturnQuantityService(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        ModuleSchemaCatalog? schemaCatalog = null)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyDictionary<string, decimal> LoadReturnedQuantitiesByLineKey(
        string invoiceNo,
        string? excludeReturnNo = null)
    {
        var returned = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(invoiceNo))
        {
            return returned;
        }

        var returnsTable = _recordStore.Load(ResolveSalesReturnsSchema());
        foreach (DataRow row in returnsTable.Rows)
        {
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

            var rowInvoiceNo = ReadText(row, "invoiceNo");
            if (!rowInvoiceNo.Equals(invoiceNo.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var lines = _lineStore.Load(SalesReturnLinesFile, returnNo);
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

    private ModuleSchema ResolveSalesReturnsSchema()
    {
        if (_schemaCatalog is not null)
        {
            return _schemaCatalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        }

        return new ModuleSchema
        {
            Id = "sales-returns",
            Title = "Sales Returns",
            StorageFile = "sales-returns.json",
            Fields =
            [
                new FieldSchema { Key = "returnNo", Label = "Return No", Required = true },
                new FieldSchema { Key = "invoiceNo", Label = "Invoice No" },
                new FieldSchema { Key = "returnAmount", Label = "Return Amount", Type = "currency" }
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
