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
    private readonly StockLevelReconciliationService _stockLevelReconciliation;
    private readonly PurchaseStockReceiptRepairService? _purchaseStockReceiptRepair;
    private readonly DocumentPaymentStore? _paymentStore;
    private readonly PaymentRecordingService? _paymentRecording;

    public PurchaseAutoPostService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        ErpWorkflowService workflowService,
        PurchaseStockReceiptRepairService? purchaseStockReceiptRepair = null,
        DocumentPaymentStore? paymentStore = null,
        PaymentRecordingService? paymentRecording = null,
        StockLevelReconciliationService? stockLevelReconciliation = null,
        DocumentLineStore? documentLineStore = null,
        StockMovementLineStore? stockMovementLineStore = null)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _workflowService = workflowService;
        _productLocationInventory = new ProductLocationInventoryService(recordStore, schemaCatalog);
        _stockLevelReconciliation = stockLevelReconciliation ?? CreateStockLevelReconciliation(
            recordStore,
            schemaCatalog,
            documentLineStore,
            stockMovementLineStore);
        _purchaseStockReceiptRepair = purchaseStockReceiptRepair;
        _paymentStore = paymentStore;
        _paymentRecording = paymentRecording;
    }

    private static StockLevelReconciliationService CreateStockLevelReconciliation(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        DocumentLineStore? documentLineStore,
        StockMovementLineStore? stockMovementLineStore)
    {
        var lineStore = documentLineStore ?? new DocumentLineStore("AsapErpClone");
        var movementStore = stockMovementLineStore ?? new StockMovementLineStore("AsapErpClone");
        var locationLookup = new LocationLookupService(recordStore, schemaCatalog);
        var movementLedger = new ProductStockMovementLedgerService(
            recordStore,
            lineStore,
            movementStore,
            schemaCatalog);
        return new StockLevelReconciliationService(
            recordStore,
            schemaCatalog,
            movementLedger,
            locationLookup);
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
            AlignStockAfterPurchasePost();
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
            AlignStockAfterPurchasePost();
        }

        return posted;
    }

    private void AlignStockAfterPurchasePost()
    {
        _purchaseStockReceiptRepair?.ApplyMissingReceipts();
        try
        {
            // Ledger from posted documents is authoritative; snap Stock Levels to it.
            _stockLevelReconciliation.ReconcileStockLevels();
        }
        catch
        {
            // Best-effort; MainWindow also reconciles when Stock Levels is opened.
        }

        _productLocationInventory.RefreshProductsFromStockLevels();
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
            // Purchase payments are never held for supervision: approve any pending
            // purchase payment (cash out + payable reduction + GL) before posting.
            ApprovePendingPurchasePayments(schema, row, purchaseNo);

            if (HasPendingPayment(row))
            {
                return PurchaseAutoPostResult.Deferred("Posting deferred until payment is approved.");
            }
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

    private void ApprovePendingPurchasePayments(ModuleSchema schema, DataRow row, string purchaseNo)
    {
        if (_paymentRecording is null || _paymentStore is null || string.IsNullOrWhiteSpace(purchaseNo))
        {
            return;
        }

        var pendingPayments = _paymentStore
            .GetForDocument(DocumentPaymentStore.PurchaseDocumentType, purchaseNo)
            .Where(payment => payment.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var pending in pendingPayments)
        {
            var approval = new PaymentApprovalResult
            {
                Approved = true,
                CreditDate = pending.PaymentDate,
                ApprovalNotes = "Auto-approved at entry.",
                Wht = 0m,
                AdvanceTax = 0m,
                BankCharges = 0m,
                OtherDeduction = 0m
            };

            _paymentRecording.ApprovePayment(
                pending,
                approval,
                row,
                "grandTotal",
                payment =>
                {
                    try
                    {
                        return _workflowService.RecordPurchasePayment(
                            row,
                            schema,
                            payment.Amount,
                            TransactionDateTimeHelper.ResolveDocumentPaymentLedgerDate(
                                payment,
                                TransactionDateTimeHelper.TryParseNullable(ReadText(row, "purchaseDate")) ?? DateTime.Now),
                            payment.PaymentMethod,
                            payment.PaymentAccount,
                            paymentDetails: payment);
                    }
                    catch
                    {
                        return null;
                    }
                });

            var supplier = ReadText(row, "supplier");
            _workflowService.AdjustContactBalance(supplier, "Supplier", -pending.Amount);
        }

        if (row.Table.Columns.Contains("pendingPaymentFlag"))
        {
            row["pendingPaymentFlag"] = string.Empty;
        }

        if (row.Table.Columns.Contains("pendingPaymentId"))
        {
            row["pendingPaymentId"] = string.Empty;
        }
    }

    private bool HasPendingPayment(DataRow row)
    {
        if (row.Table.Columns.Contains("pendingPaymentFlag") &&
            ReadText(row, "pendingPaymentFlag").Equals("Yes", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var purchaseNo = ReadText(row, "purchaseNo");
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            return HasAddPaymentWithoutApproval(row, purchaseNo);
        }

        if (_paymentStore?.GetLatestPending(DocumentPaymentStore.PurchaseDocumentType, purchaseNo) is not null)
        {
            return true;
        }

        return HasAddPaymentWithoutApproval(row, purchaseNo);
    }

    private bool HasAddPaymentWithoutApproval(DataRow row, string purchaseNo)
    {
        if (!ReadText(row, "addPayment").Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (ReadDecimal(row, "paymentAmount") <= 0m)
        {
            return false;
        }

        if (_paymentStore is null || string.IsNullOrWhiteSpace(purchaseNo))
        {
            return true;
        }

        return _paymentStore.SumApprovedAmount(DocumentPaymentStore.PurchaseDocumentType, purchaseNo) <= 0m;
    }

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
