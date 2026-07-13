using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Posts purchases that were saved outside the main add-record flow (e.g. PO / GRN conversion).
/// </summary>
public sealed class PurchaseAutoPostService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ErpWorkflowService _workflowService;
    private readonly ProductLocationInventoryService _productLocationInventory;
    private readonly PurchaseStockReceiptRepairService? _purchaseStockReceiptRepair;

    public PurchaseAutoPostService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        ErpWorkflowService workflowService,
        PurchaseStockReceiptRepairService? purchaseStockReceiptRepair = null)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _workflowService = workflowService;
        _productLocationInventory = new ProductLocationInventoryService(recordStore, schemaCatalog);
        _purchaseStockReceiptRepair = purchaseStockReceiptRepair;
    }

    public PurchaseAutoPostResult TryAutoPost(string purchaseNo)
    {
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            return PurchaseAutoPostResult.Failed("Purchase number is required.");
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var table = _recordStore.Load(schema);
        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(item =>
                item.Table.Columns.Contains("purchaseNo") &&
                ReadText(item, "purchaseNo").Equals(purchaseNo.Trim(), StringComparison.OrdinalIgnoreCase));

        if (row is null)
        {
            return PurchaseAutoPostResult.Failed($"Purchase {purchaseNo} was not found.");
        }

        var result = TryAutoPostRow(schema, table, row);
        if (result.Posted)
        {
            _purchaseStockReceiptRepair?.ApplyMissingReceipts();
            _productLocationInventory.RefreshProductsFromStockLevels();
        }

        return result;
    }

    /// <summary>
    /// Posts draft purchases so stock ledgers and inventory stay in sync.
    /// Stock movement ledger only includes Posted purchases.
    /// </summary>
    public int TryAutoPostAllDrafts()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var table = _recordStore.Load(schema);
        var posted = 0;

        foreach (DataRow row in table.Rows.Cast<DataRow>().ToList())
        {
            var result = TryAutoPostRow(schema, table, row);
            if (result.Posted)
            {
                posted++;
            }
        }

        if (posted > 0)
        {
            _purchaseStockReceiptRepair?.ApplyMissingReceipts();
            _productLocationInventory.RefreshProductsFromStockLevels();
        }

        return posted;
    }

    private PurchaseAutoPostResult TryAutoPostRow(ModuleSchema schema, DataTable table, DataRow row)
    {
        if (ReadText(row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase))
        {
            return PurchaseAutoPostResult.AlreadyPosted();
        }

        var purchaseNo = ReadText(row, "purchaseNo");
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            return PurchaseAutoPostResult.Failed("Purchase number is required.");
        }

        var total = ReadDecimal(row, "grandTotal");
        if (total <= 0)
        {
            return PurchaseAutoPostResult.Failed($"Purchase {purchaseNo} has no amount to post.");
        }

        if (HasPendingPayment(row))
        {
            return PurchaseAutoPostResult.Deferred("Posting deferred until payment is approved.");
        }

        try
        {
            var result = _workflowService.Post(schema, table, row);
            return PurchaseAutoPostResult.Succeeded(result.Summary);
        }
        catch (Exception ex)
        {
            return PurchaseAutoPostResult.Failed(ex.Message);
        }
    }

    private static bool HasPendingPayment(DataRow row) =>
        row.Table.Columns.Contains("pendingPaymentFlag") &&
        ReadText(row, "pendingPaymentFlag").Equals("Yes", StringComparison.OrdinalIgnoreCase);

    private static string ReadText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }

    private static decimal ReadDecimal(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return 0m;
        }

        return decimal.TryParse(
            row[column]?.ToString(),
            NumberStyles.Any,
            CultureInfo.InvariantCulture,
            out var value)
            ? value
            : 0m;
    }
}

public sealed class PurchaseAutoPostResult
{
    public bool Posted { get; init; }
    public bool IsAlreadyPosted { get; init; }
    public bool IsDeferred { get; init; }
    public string Summary { get; init; } = string.Empty;
    public string? ErrorMessage { get; init; }

    public static PurchaseAutoPostResult Succeeded(string summary) =>
        new() { Posted = true, Summary = summary };

    public static PurchaseAutoPostResult AlreadyPosted() =>
        new() { IsAlreadyPosted = true, Summary = "Purchase was already posted." };

    public static PurchaseAutoPostResult Deferred(string summary) =>
        new() { IsDeferred = true, Summary = summary };

    public static PurchaseAutoPostResult Failed(string message) =>
        new() { ErrorMessage = message };
}
