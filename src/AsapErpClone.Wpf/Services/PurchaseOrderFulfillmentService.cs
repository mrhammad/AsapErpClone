using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class PurchaseOrderFulfillmentService
{
    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _lineStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public PurchaseOrderFulfillmentService(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _schemaCatalog = schemaCatalog;
    }

    public PurchaseOrderFulfillmentSummary GetFulfillment(
        string poNo,
        string? excludePurchaseNo = null,
        string? includePurchaseNo = null)
    {
        var summary = new PurchaseOrderFulfillmentSummary { PoNo = poNo };
        if (string.IsNullOrWhiteSpace(poNo))
        {
            return summary;
        }

        var orderedLines = _lineStore.Load("purchase-order-lines.json", poNo);
        foreach (var line in orderedLines.OrderBy(item => item.LineNo))
        {
            summary.Lines.Add(new PurchaseOrderFulfillmentLine
            {
                LineNo = line.LineNo,
                Sku = line.Sku,
                ProductName = line.ProductName,
                OrderedQty = line.Quantity,
                Rate = line.UnitPrice > 0 ? line.UnitPrice : line.UnitCost
            });
        }

        if (summary.Lines.Count == 0)
        {
            var poRow = FindPurchaseOrderRow(poNo);
            if (poRow is not null)
            {
                var orderedQty = ReadDecimal(poRow, "orderedQty");
                if (orderedQty <= 0)
                {
                    orderedQty = ReadDecimal(poRow, "quantity", 1);
                }

                summary.Lines.Add(new PurchaseOrderFulfillmentLine
                {
                    LineNo = 1,
                    Sku = ReadText(poRow, "sku"),
                    ProductName = ReadText(poRow, "productName", poNo),
                    OrderedQty = orderedQty,
                    Rate = ReadDecimal(poRow, "unitCost")
                });
            }
        }

        var receivedByLine = LoadReceivedQuantitiesByLineKey(poNo, excludePurchaseNo, includePurchaseNo);
        foreach (var line in summary.Lines)
        {
            var key = BuildLineKey(line.Sku, line.ProductName);
            line.ReceivedQty = receivedByLine.TryGetValue(key, out var received) ? received : 0m;
            line.PendingQty = Math.Max(line.OrderedQty - line.ReceivedQty, 0m);
        }

        summary.OrderedQty = summary.Lines.Sum(line => line.OrderedQty);
        summary.ReceivedQty = summary.Lines.Sum(line => line.ReceivedQty);
        summary.PendingQty = summary.Lines.Sum(line => line.PendingQty);
        summary.RelatedPurchases.AddRange(LoadRelatedPurchases(poNo));
        summary.Status = ResolveStatus(summary);
        summary.IsFullyReceived = summary.PendingQty <= 0.0001m && summary.OrderedQty > 0;
        return summary;
    }

    public void SyncPurchaseOrderStatus(string poNo, string? latestPurchaseNo = null)
    {
        if (string.IsNullOrWhiteSpace(poNo))
        {
            return;
        }

        var summary = GetFulfillment(poNo, includePurchaseNo: latestPurchaseNo);
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-orders-list", "Purchase Orders");
        var table = _recordStore.Load(schema);
        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(item =>
                item.Table.Columns.Contains("poNo") &&
                string.Equals(item["poNo"]?.ToString(), poNo, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return;
        }

        SetColumn(row, "orderedQty", summary.OrderedQty.ToString("0.##", CultureInfo.InvariantCulture));
        SetColumn(row, "receivedQty", summary.ReceivedQty.ToString("0.##", CultureInfo.InvariantCulture));
        SetColumn(row, "pendingQty", summary.PendingQty.ToString("0.##", CultureInfo.InvariantCulture));
        SetColumn(row, "poStatus", summary.Status);

        if (!string.IsNullOrWhiteSpace(latestPurchaseNo))
        {
            var existing = ReadText(row, "convertedPurchaseNo");
            var purchases = string.IsNullOrWhiteSpace(existing)
                ? new List<string>()
                : existing.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

            if (!purchases.Any(item => item.Equals(latestPurchaseNo, StringComparison.OrdinalIgnoreCase)))
            {
                purchases.Add(latestPurchaseNo);
            }

            SetColumn(row, "convertedPurchaseNo", string.Join(", ", purchases));
        }

        _recordStore.Save(schema, table);
    }

    public IReadOnlyList<DocumentLine> GetRemainingLinesForConversion(string poNo, string? excludePurchaseNo = null)
    {
        var summary = GetFulfillment(poNo, excludePurchaseNo);
        var lines = new List<DocumentLine>();
        var lineNo = 1;
        foreach (var line in summary.Lines.Where(item => item.PendingQty > 0.0001m))
        {
            lines.Add(new DocumentLine
            {
                DocumentNo = string.Empty,
                LineNo = lineNo++,
                Sku = line.Sku,
                ProductName = line.ProductName,
                Quantity = line.PendingQty,
                UnitPrice = line.Rate,
                UnitCost = line.Rate
            });
        }

        return lines;
    }

    private Dictionary<string, decimal> LoadReceivedQuantitiesByLineKey(
        string poNo,
        string? excludePurchaseNo = null,
        string? includePurchaseNo = null)
    {
        var received = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var purchaseNo in LoadRelatedPurchaseNumbers(poNo, includePurchaseNo))
        {
            if (!string.IsNullOrWhiteSpace(excludePurchaseNo) &&
                purchaseNo.Equals(excludePurchaseNo, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var line in _lineStore.Load("purchase-lines.json", purchaseNo))
            {
                var key = BuildLineKey(line.Sku, line.ProductName);
                received[key] = received.TryGetValue(key, out var current) ? current + line.Quantity : line.Quantity;
            }
        }

        return received;
    }

    private List<PurchaseOrderRelatedPurchase> LoadRelatedPurchases(string poNo)
    {
        var purchasesSchema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var purchasesTable = _recordStore.Load(purchasesSchema);
        var results = new List<PurchaseOrderRelatedPurchase>();

        foreach (DataRow row in purchasesTable.Rows)
        {
            var purchaseOrderNo = ReadText(row, "purchaseOrderNo");
            if (!purchaseOrderNo.Equals(poNo, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var purchaseNo = ReadText(row, "purchaseNo");
            var qty = _lineStore.Load("purchase-lines.json", purchaseNo).Sum(line => line.Quantity);
            if (qty <= 0)
            {
                qty = ReadDecimal(row, "quantity", 1);
            }

            results.Add(new PurchaseOrderRelatedPurchase
            {
                PurchaseNo = purchaseNo,
                PurchaseDate = ReadText(row, "purchaseDate"),
                QtyReceived = qty,
                Amount = ReadDecimal(row, "grandTotal"),
                Status = ReadText(row, "status", "Draft")
            });
        }

        return results
            .OrderByDescending(item => item.PurchaseDate, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private IEnumerable<string> LoadRelatedPurchaseNumbers(string poNo, string? includePurchaseNo = null)
    {
        var purchaseNumbers = LoadRelatedPurchases(poNo)
            .Select(item => item.PurchaseNo)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(includePurchaseNo))
        {
            purchaseNumbers.Add(includePurchaseNo.Trim());
        }

        return purchaseNumbers;
    }

    public void ReconcileAllPurchaseOrderStatuses()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-orders-list", "Purchase Orders");
        var table = _recordStore.Load(schema);
        foreach (DataRow row in table.Rows)
        {
            var poNo = ReadText(row, "poNo");
            if (!string.IsNullOrWhiteSpace(poNo))
            {
                SyncPurchaseOrderStatus(poNo);
            }
        }
    }

    private DataRow? FindPurchaseOrderRow(string poNo)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-orders-list", "Purchase Orders");
        var table = _recordStore.Load(schema);
        return table.Rows.Cast<DataRow>()
            .FirstOrDefault(row =>
                row.Table.Columns.Contains("poNo") &&
                string.Equals(row["poNo"]?.ToString(), poNo, StringComparison.OrdinalIgnoreCase));
    }

    private static string ResolveStatus(PurchaseOrderFulfillmentSummary summary)
    {
        if (summary.OrderedQty <= 0)
        {
            return "Pending";
        }

        if (summary.IsFullyReceived || summary.PendingQty <= 0.0001m)
        {
            return "Completed";
        }

        return summary.ReceivedQty > 0 ? "Partial" : "Pending";
    }

    private static string BuildLineKey(string sku, string productName)
    {
        if (!string.IsNullOrWhiteSpace(sku))
        {
            return $"SKU:{sku.Trim()}";
        }

        return $"NAME:{productName.Trim()}";
    }

    private static void SetColumn(DataRow row, string columnName, string value)
    {
        if (row.Table.Columns.Contains(columnName))
        {
            row[columnName] = value;
        }
    }

    private static string ReadText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static decimal ReadDecimal(DataRow row, string column, decimal fallback = 0m)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        return decimal.TryParse(row[column]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }
}

public sealed class PurchaseOrderFulfillmentSummary
{
    public string PoNo { get; init; } = string.Empty;

    public decimal OrderedQty { get; set; }

    public decimal ReceivedQty { get; set; }

    public decimal PendingQty { get; set; }

    public string Status { get; set; } = "Pending";

    public bool IsFullyReceived { get; set; }

    public List<PurchaseOrderFulfillmentLine> Lines { get; } = [];

    public List<PurchaseOrderRelatedPurchase> RelatedPurchases { get; } = [];
}

public sealed class PurchaseOrderFulfillmentLine
{
    public int LineNo { get; init; }

    public string Sku { get; init; } = string.Empty;

    public string ProductName { get; init; } = string.Empty;

    public decimal OrderedQty { get; set; }

    public decimal ReceivedQty { get; set; }

    public decimal PendingQty { get; set; }

    public decimal Rate { get; init; }
}

public sealed class PurchaseOrderRelatedPurchase
{
    public string PurchaseNo { get; init; } = string.Empty;

    public string PurchaseDate { get; init; } = string.Empty;

    public decimal QtyReceived { get; init; }

    public decimal Amount { get; init; }

    public string Status { get; init; } = string.Empty;
}
