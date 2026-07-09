using System.Data;
using System.Globalization;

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

        if (ReadText(row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase))
        {
            return PurchaseAutoPostResult.AlreadyPosted();
        }

        if (HasPendingPayment(row))
        {
            return PurchaseAutoPostResult.Deferred("Posting deferred until payment is approved.");
        }

        try
        {
            var result = _workflowService.Post(schema, table, row);
            _purchaseStockReceiptRepair?.ApplyMissingReceipts();
            _productLocationInventory.RefreshProductsFromStockLevels();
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
