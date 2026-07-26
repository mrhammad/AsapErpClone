using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class PurchaseRecordService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly DocumentLineStore? _lineStore;

    public PurchaseRecordService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public PurchaseRecordService(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _schemaCatalog = schemaCatalog;
    }

    public ModuleSchema PurchasesSchema =>
        _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");

    public string GenerateNextPurchaseNo()
    {
        var purchases = _recordStore.Load(PurchasesSchema);
        var max = 0;
        foreach (DataRow row in purchases.Rows)
        {
            if (!purchases.Columns.Contains("purchaseNo"))
            {
                continue;
            }

            var raw = row["purchaseNo"]?.ToString() ?? string.Empty;
            var digits = new string(raw.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            if (int.TryParse(digits, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
            {
                max = Math.Max(max, value);
            }
        }

        return $"PUR-{DateTime.Today:yyyy}-{(max + 1):0000}";
    }

    public bool PurchaseHeaderExists(string purchaseNo)
    {
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            return false;
        }

        var purchases = _recordStore.Load(PurchasesSchema);
        return purchases.Rows.Cast<DataRow>()
            .Any(row =>
                row.Table.Columns.Contains("purchaseNo") &&
                string.Equals(row["purchaseNo"]?.ToString()?.Trim(), purchaseNo.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public string EnsureNewPurchaseNo(string? preferredPurchaseNo)
    {
        var purchaseNo = preferredPurchaseNo?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(purchaseNo) || PurchaseHeaderExists(purchaseNo))
        {
            return GenerateNextPurchaseNo();
        }

        return purchaseNo;
    }

    public string SaveNewPurchaseHeader(IDictionary<string, string?> values, string? fallbackPurchaseNo = null)
    {
        var purchasesTable = _recordStore.Load(PurchasesSchema);
        var purchaseNo = values.TryGetValue("purchaseNo", out var purchaseNoValue)
            ? purchaseNoValue?.Trim() ?? string.Empty
            : string.Empty;
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            purchaseNo = fallbackPurchaseNo?.Trim() ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(purchaseNo) || FindPurchaseRow(purchasesTable, purchaseNo) is not null)
        {
            purchaseNo = GenerateNextPurchaseNo();
        }

        values["purchaseNo"] = purchaseNo;

        var row = purchasesTable.NewRow();
        foreach (var field in PurchasesSchema.Fields)
        {
            row[field.Key] = values.TryGetValue(field.Key, out var fieldValue)
                ? fieldValue ?? string.Empty
                : string.Empty;
        }

        purchasesTable.Rows.Add(row);
        _recordStore.Save(PurchasesSchema, purchasesTable);
        SyncLinkedPurchaseOrder(values, purchaseNo);
        return purchaseNo;
    }

    /// <summary>
    /// Records a pending payment when a purchase is saved with addPayment=true outside MainWindow
    /// (e.g. PO conversion). Mirrors MainWindow.RecordDocumentPaymentOnSave for purchases.
    /// </summary>
    public bool TryRecordPendingPaymentOnSave(
        PaymentRecordingService paymentRecording,
        DocumentPaymentStore paymentStore,
        IDictionary<string, string?> values,
        string purchaseNo)
    {
        var addPayment = ReadValue(values, "addPayment").Equals("true", StringComparison.OrdinalIgnoreCase);
        if (!addPayment)
        {
            return false;
        }

        var paymentAmount = ParseDecimal(ReadValue(values, "paymentAmount", "0"));
        if (paymentAmount <= 0m || string.IsNullOrWhiteSpace(purchaseNo))
        {
            return false;
        }

        var documentType = DocumentPaymentStore.PurchaseDocumentType;
        if (paymentStore.SumApprovedAmount(documentType, purchaseNo) > 0m ||
            paymentStore.GetLatestPending(documentType, purchaseNo) is not null)
        {
            return false;
        }

        var purchasesTable = _recordStore.Load(PurchasesSchema);
        var row = FindPurchaseRow(purchasesTable, purchaseNo);
        if (row is null)
        {
            return false;
        }

        var paymentMethod = ReadValue(values, "paymentMethod", "Cash");
        var paymentAccount = PaymentAccountLookupService.ExtractAccountName(ReadValue(values, "paymentAccount"));
        if (PaymentAccountLookupService.IsPlaceholderAccount(paymentAccount))
        {
            paymentAccount = string.Empty;
        }

        var referenceNo = ReadValue(values, "paymentReferenceNo", purchaseNo);
        var paymentDate = TransactionDateTimeHelper.TryParseNullable(ReadValue(values, "paymentDate"))
            ?? TransactionDateTimeHelper.TryParseNullable(ReadValue(values, "purchaseDate"))
            ?? DateTime.Today;

        paymentRecording.RecordPendingPayment(
            documentType,
            row,
            "purchaseNo",
            "supplier",
            "grandTotal",
            paymentAmount,
            paymentDate,
            paymentMethod,
            paymentAccount,
            referenceNo,
            "Recorded with document creation",
            chequeNumber: null,
            chequeBankName: null,
            chequeExpectedCreditDate: null);

        _recordStore.Save(PurchasesSchema, purchasesTable);
        return true;
    }

    private static string ReadValue(IDictionary<string, string?> values, string key, string fallback = "") =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;

    private static decimal ParseDecimal(string text) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0m;

    private void SyncLinkedPurchaseOrder(IDictionary<string, string?> values, string purchaseNo)
    {
        if (_lineStore is null)
        {
            return;
        }

        var poNo = values.TryGetValue("purchaseOrderNo", out var poNoValue)
            ? poNoValue?.Trim() ?? string.Empty
            : string.Empty;
        if (string.IsNullOrWhiteSpace(poNo))
        {
            return;
        }

        new PurchaseOrderFulfillmentService(_recordStore, _lineStore, _schemaCatalog)
            .SyncPurchaseOrderStatus(poNo, purchaseNo);
    }

    public void UpdatePurchaseHeader(IDictionary<string, string?> values)
    {
        var purchaseNo = values.TryGetValue("purchaseNo", out var purchaseNoValue)
            ? purchaseNoValue?.Trim() ?? string.Empty
            : string.Empty;
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            return;
        }

        var purchasesTable = _recordStore.Load(PurchasesSchema);
        var row = FindPurchaseRow(purchasesTable, purchaseNo);
        if (row is null)
        {
            SaveNewPurchaseHeader(values, purchaseNo);
            return;
        }

        foreach (var field in PurchasesSchema.Fields)
        {
            row[field.Key] = values.TryGetValue(field.Key, out var fieldValue)
                ? fieldValue ?? string.Empty
                : string.Empty;
        }

        _recordStore.Save(PurchasesSchema, purchasesTable);
    }

    private static DataRow? FindPurchaseRow(DataTable table, string purchaseNo) =>
        table.Rows.Cast<DataRow>()
            .FirstOrDefault(row =>
                row.Table.Columns.Contains("purchaseNo") &&
                string.Equals(row["purchaseNo"]?.ToString()?.Trim(), purchaseNo, StringComparison.OrdinalIgnoreCase));
}
