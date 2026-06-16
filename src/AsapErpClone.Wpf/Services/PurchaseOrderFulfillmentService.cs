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
                UnitName = line.UnitName,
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
                UnitCost = line.Rate,
                UnitName = line.UnitName
            });
        }

        return lines;
    }

    public IReadOnlyList<PendingPurchaseOrderItem> LoadPendingPurchaseOrders(
        string? supplier = null,
        string? excludePurchaseNo = null)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-orders-list", "Purchase Orders");
        var table = _recordStore.Load(schema);
        var trimmedSupplier = supplier?.Trim();

        return table.Rows
            .Cast<DataRow>()
            .Where(IsPendingPurchaseOrderRow)
            .Where(row =>
            {
                if (string.IsNullOrWhiteSpace(trimmedSupplier))
                {
                    return true;
                }

                return string.Equals(ReadText(row, "supplier"), trimmedSupplier, StringComparison.OrdinalIgnoreCase);
            })
            .Select(MapPendingPurchaseOrderItem)
            .Where(order => !string.IsNullOrWhiteSpace(order.PoNo))
            .Where(order => GetRemainingLinesForConversion(order.PoNo, excludePurchaseNo).Count > 0)
            .OrderByDescending(order => order.PoDate ?? DateTime.MinValue)
            .ThenByDescending(order => order.PoNo, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool IsPendingPurchaseOrderRow(DataRow row)
    {
        if (!row.Table.Columns.Contains("poStatus"))
        {
            return true;
        }

        var status = ReadText(row, "poStatus");
        return !status.Equals("Received", StringComparison.OrdinalIgnoreCase) &&
               !status.Equals("Completed", StringComparison.OrdinalIgnoreCase) &&
               !status.Equals("Closed", StringComparison.OrdinalIgnoreCase) &&
               !status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase);
    }

    private static PendingPurchaseOrderItem MapPendingPurchaseOrderItem(DataRow row)
    {
        return new PendingPurchaseOrderItem
        {
            PoNo = ReadText(row, "poNo"),
            PoDate = ParseDate(ReadText(row, "poDate")),
            ExpectedDate = ParseDate(ReadText(row, "expectedDate")),
            Amount = ReadDecimal(row, "poAmount"),
            Status = ReadText(row, "poStatus", "Draft"),
            Supplier = ReadText(row, "supplier"),
            ReferenceNo = ReadText(row, "referenceNo"),
            TermsDays = ReadText(row, "termsDays", "0"),
            Location = ReadText(row, "location"),
            Shipping = ReadDecimal(row, "shipping"),
            Discount = ReadDecimal(row, "discount"),
            Notes = ReadText(row, "notes")
        };
    }

    private static DateTime? ParseDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed)
            ? parsed.Date
            : null;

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

    public IReadOnlyList<PurchaseOrderDetailLineRow> BuildDetailLineRows(string poNo, string? excludePurchaseNo = null)
    {
        return GetFulfillment(poNo, excludePurchaseNo).Lines
            .Select(line => new PurchaseOrderDetailLineRow
            {
                LineNo = line.LineNo,
                Sku = line.Sku,
                ProductName = line.ProductName,
                Unit = string.IsNullOrWhiteSpace(line.UnitName) ? "Pcs" : line.UnitName,
                OrderedQty = line.OrderedQty,
                ReceivedQty = line.ReceivedQty,
                PendingQty = line.PendingQty,
                Rate = line.Rate,
                Amount = line.OrderedQty * line.Rate,
                LineStatus = ResolveLineStatus(line)
            })
            .ToList();
    }

    public string? ValidateReceiptQuantities(
        string poNo,
        IReadOnlyList<DocumentLine> receiptLines,
        string? excludePurchaseNo = null)
    {
        if (string.IsNullOrWhiteSpace(poNo) || receiptLines.Count == 0)
        {
            return null;
        }

        var summary = GetFulfillment(poNo, excludePurchaseNo);
        foreach (var receiptLine in receiptLines)
        {
            if (receiptLine.Quantity <= 0)
            {
                continue;
            }

            var key = BuildLineKey(receiptLine.Sku, receiptLine.ProductName);
            var fulfillmentLine = summary.Lines.FirstOrDefault(line =>
                BuildLineKey(line.Sku, line.ProductName).Equals(key, StringComparison.OrdinalIgnoreCase));
            if (fulfillmentLine is null)
            {
                return $"Product '{receiptLine.ProductName}' is not on Purchase Order {poNo}.";
            }

            if (receiptLine.Quantity > fulfillmentLine.PendingQty + 0.0001m)
            {
                return
                    $"Cannot receive {receiptLine.Quantity:0.##} for {receiptLine.ProductName}. Only {fulfillmentLine.PendingQty:0.##} is still pending on PO {poNo}.";
            }
        }

        return null;
    }

    public bool ClosePurchaseOrder(string poNo)
    {
        if (string.IsNullOrWhiteSpace(poNo))
        {
            return false;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-orders-list", "Purchase Orders");
        var table = _recordStore.Load(schema);
        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(item =>
                item.Table.Columns.Contains("poNo") &&
                string.Equals(ReadText(item, "poNo"), poNo, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return false;
        }

        SetColumn(row, "poStatus", "Closed");
        _recordStore.Save(schema, table);
        return true;
    }

    public bool CanDeletePurchaseOrder(string poNo) =>
        GetFulfillment(poNo).RelatedPurchases.Count == 0;

    public bool DeletePurchaseOrder(string poNo)
    {
        if (string.IsNullOrWhiteSpace(poNo) || !CanDeletePurchaseOrder(poNo))
        {
            return false;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-orders-list", "Purchase Orders");
        var table = _recordStore.Load(schema);
        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(item =>
                item.Table.Columns.Contains("poNo") &&
                string.Equals(ReadText(item, "poNo"), poNo, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return false;
        }

        table.Rows.Remove(row);
        _recordStore.Save(schema, table);
        _lineStore.Save("purchase-order-lines.json", poNo, []);
        return true;
    }

    private static string ResolveLineStatus(PurchaseOrderFulfillmentLine line)
    {
        if (line.PendingQty <= 0.0001m && line.OrderedQty > 0)
        {
            return "COMPLETED";
        }

        return line.ReceivedQty > 0 ? "PARTIAL" : "PENDING";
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

    public string UnitName { get; init; } = string.Empty;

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

    public string PurchaseDateText =>
        DateTime.TryParse(PurchaseDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed)
            ? parsed.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture)
            : string.IsNullOrWhiteSpace(PurchaseDate) ? "-" : PurchaseDate;

    public string QtyReceivedText => QtyReceived.ToString("0.00", CultureInfo.InvariantCulture);

    public string AmountText => Amount.ToString("0.00", CultureInfo.InvariantCulture);
}

public sealed class PurchaseOrderDetailLineRow
{
    public int LineNo { get; init; }

    public string Sku { get; init; } = string.Empty;

    public string ProductName { get; init; } = string.Empty;

    public string Unit { get; init; } = "Pcs";

    public decimal OrderedQty { get; init; }

    public decimal ReceivedQty { get; init; }

    public decimal PendingQty { get; init; }

    public decimal Rate { get; init; }

    public decimal Amount { get; init; }

    public string LineStatus { get; init; } = "PENDING";

    public string OrderedQtyText => OrderedQty.ToString("0.00", CultureInfo.InvariantCulture);

    public string ReceivedQtyText => ReceivedQty.ToString("0.00", CultureInfo.InvariantCulture);

    public string PendingQtyText => PendingQty.ToString("0.00", CultureInfo.InvariantCulture);

    public string RateText => Rate.ToString("0.00", CultureInfo.InvariantCulture);

    public string AmountText => Amount.ToString("0.00", CultureInfo.InvariantCulture);
}

public sealed class PendingPurchaseOrderItem
{
    public string PoNo { get; init; } = string.Empty;

    public DateTime? PoDate { get; init; }

    public DateTime? ExpectedDate { get; init; }

    public decimal Amount { get; init; }

    public string Status { get; init; } = "Draft";

    public string Supplier { get; init; } = string.Empty;

    public string ReferenceNo { get; init; } = string.Empty;

    public string TermsDays { get; init; } = "0";

    public string Location { get; init; } = string.Empty;

    public decimal Shipping { get; init; }

    public decimal Discount { get; init; }

    public string Notes { get; init; } = string.Empty;

    public string DisplayText
    {
        get
        {
            var parts = new List<string> { PoNo };
            if (!string.IsNullOrWhiteSpace(Supplier))
            {
                parts.Add(Supplier);
            }

            if (!string.IsNullOrWhiteSpace(ReferenceNo))
            {
                parts.Add($"Ref: {ReferenceNo}");
            }

            if (Amount > 0)
            {
                parts.Add(Amount.ToString("0.00", CultureInfo.InvariantCulture));
            }

            return string.Join(" · ", parts);
        }
    }
}

public sealed class PendingPurchaseOrderOption
{
    public string PoNo { get; init; } = string.Empty;

    public string DisplayText { get; init; } = string.Empty;

    public PendingPurchaseOrderItem? Details { get; init; }

    public static PendingPurchaseOrderOption DirectPurchase { get; } = new()
    {
        PoNo = string.Empty,
        DisplayText = "(Direct Purchase - No Purchase Order)"
    };

    public static PendingPurchaseOrderOption FromOrder(PendingPurchaseOrderItem order) => new()
    {
        PoNo = order.PoNo,
        DisplayText = order.DisplayText,
        Details = order
    };
}
