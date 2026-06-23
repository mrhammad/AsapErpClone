using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class SalesOrderFulfillmentService
{
    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _lineStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public SalesOrderFulfillmentService(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<PendingSalesOrderItem> LoadPendingOrdersForCustomer(
        string customer,
        string? excludeInvoiceNo = null)
    {
        if (string.IsNullOrWhiteSpace(customer))
        {
            return [];
        }

        var convertedOrderNos = LoadConvertedOrderNumbers(excludeInvoiceNo);
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-orders", "Sales Orders");
        var table = _recordStore.Load(schema);

        return table.Rows
            .Cast<DataRow>()
            .Where(row =>
                string.Equals(ReadText(row, "customer"), customer.Trim(), StringComparison.OrdinalIgnoreCase))
            .Where(IsPendingSalesOrder)
            .Where(row =>
            {
                var orderNo = ReadText(row, "orderNo");
                return !string.IsNullOrWhiteSpace(orderNo) &&
                       !convertedOrderNos.Contains(orderNo) &&
                       _lineStore.Load("sales-orders-lines.json", orderNo).Count > 0;
            })
            .Select(MapPendingSalesOrder)
            .OrderByDescending(order => order.OrderDate ?? DateTime.MinValue)
            .ThenByDescending(order => order.OrderNo, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void SyncSalesOrderStatus(string orderNo, string invoiceNo)
    {
        if (string.IsNullOrWhiteSpace(orderNo) || string.IsNullOrWhiteSpace(invoiceNo))
        {
            return;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("sales-orders", "Sales Orders");
        var table = _recordStore.Load(schema);
        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(item =>
                item.Table.Columns.Contains("orderNo") &&
                string.Equals(ReadText(item, "orderNo"), orderNo, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return;
        }

        SetColumn(row, "orderStatus", "Completed");

        var conversionNote = $"Converted to invoice {invoiceNo} on {DateTime.Today:yyyy-MM-dd}.";
        var existingNotes = ReadText(row, "notes");
        if (!existingNotes.Contains(conversionNote, StringComparison.OrdinalIgnoreCase))
        {
            SetColumn(
                row,
                "notes",
                string.IsNullOrWhiteSpace(existingNotes)
                    ? conversionNote
                    : $"{existingNotes}{Environment.NewLine}{conversionNote}");
        }

        _recordStore.Save(schema, table);
    }

    public static bool IsPendingSalesOrder(DataRow row)
    {
        var status = ReadText(row, "orderStatus");
        return !status.Equals("Completed", StringComparison.OrdinalIgnoreCase) &&
               !status.Equals("Invoiced", StringComparison.OrdinalIgnoreCase) &&
               !status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase);
    }

    private HashSet<string> LoadConvertedOrderNumbers(string? excludeInvoiceNo)
    {
        var converted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var table = _recordStore.Load(salesSchema);

        foreach (DataRow row in table.Rows)
        {
            var invoiceNo = ReadText(row, "invoiceNo");
            if (!string.IsNullOrWhiteSpace(excludeInvoiceNo) &&
                invoiceNo.Equals(excludeInvoiceNo, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var salesOrderNo = ReadText(row, "salesOrderNo");
            if (!string.IsNullOrWhiteSpace(salesOrderNo))
            {
                converted.Add(salesOrderNo);
            }
        }

        return converted;
    }

    private static PendingSalesOrderItem MapPendingSalesOrder(DataRow row)
    {
        return new PendingSalesOrderItem
        {
            OrderNo = ReadText(row, "orderNo"),
            CustomerPo = ReadText(row, "customerPo"),
            OrderDate = ParseDate(ReadText(row, "orderDate")),
            Customer = ReadText(row, "customer"),
            Location = ReadText(row, "location"),
            SalesPerson = ReadText(row, "salesPerson"),
            Shipping = ReadDecimal(row, "shippingCharges"),
            Discount = ReadDecimal(row, "discount"),
            OrderTotal = ReadDecimal(row, "orderTotal"),
            Status = ReadText(row, "orderStatus", "Draft"),
            Notes = ReadText(row, "notes")
        };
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

    private static DateTime? ParseDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed)
            ? parsed.Date
            : null;
}

public sealed class PendingSalesOrderItem
{
    public string OrderNo { get; init; } = string.Empty;

    public string CustomerPo { get; init; } = string.Empty;

    public DateTime? OrderDate { get; init; }

    public string Customer { get; init; } = string.Empty;

    public string Location { get; init; } = string.Empty;

    public string SalesPerson { get; init; } = string.Empty;

    public decimal Shipping { get; init; }

    public decimal Discount { get; init; }

    public decimal OrderTotal { get; init; }

    public string Status { get; init; } = "Draft";

    public string Notes { get; init; } = string.Empty;

    public string DisplayText
    {
        get
        {
            var parts = new List<string> { OrderNo };
            if (!string.IsNullOrWhiteSpace(CustomerPo))
            {
                parts.Add($"PO: {CustomerPo}");
            }

            if (OrderTotal > 0)
            {
                parts.Add(OrderTotal.ToString("0.00", CultureInfo.InvariantCulture));
            }

            if (OrderDate.HasValue)
            {
                parts.Add(OrderDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            }

            return string.Join(" · ", parts);
        }
    }
}

public sealed class PendingSalesOrderOption
{
    public string OrderNo { get; init; } = string.Empty;

    public string DisplayText { get; init; } = string.Empty;

    public PendingSalesOrderItem? Details { get; init; }

    public static PendingSalesOrderOption DirectInvoice { get; } = new()
    {
        OrderNo = string.Empty,
        DisplayText = "(Direct Invoice - No Sales Order)"
    };

    public static PendingSalesOrderOption FromOrder(PendingSalesOrderItem order) => new()
    {
        OrderNo = order.OrderNo,
        DisplayText = order.DisplayText,
        Details = order
    };
}
