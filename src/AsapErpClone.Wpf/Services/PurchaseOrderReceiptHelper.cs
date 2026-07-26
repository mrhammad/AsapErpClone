using System.Globalization;
using System.Windows;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Views;

namespace AsapErpClone.Wpf.Services;

public static class PurchaseOrderReceiptHelper
{
    public static bool TryCreateReceipt(
        Window owner,
        string poNo,
        IDictionary<string, string> poValues,
        DocumentLineStore lineStore,
        DocumentCalculationService calculationService,
        PurchaseOrderFulfillmentService fulfillment,
        PurchaseRecordService purchaseRecord,
        out string savedPurchaseNo,
        PurchaseAutoPostService? purchaseAutoPost = null,
        PaymentRecordingService? paymentRecording = null,
        DocumentPaymentStore? documentPaymentStore = null)
    {
        savedPurchaseNo = string.Empty;
        if (string.IsNullOrWhiteSpace(poNo))
        {
            MessageBox.Show(owner, "PO No is required for conversion.", "Create Purchase / GRN", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        var summary = fulfillment.GetFulfillment(poNo);
        if (summary.IsFullyReceived)
        {
            MessageBox.Show(owner, $"Purchase Order {poNo} is already fully received.", "Create Purchase / GRN", MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        var purchaseNo = purchaseRecord.GenerateNextPurchaseNo();
        var remainingLines = fulfillment.GetRemainingLinesForConversion(poNo, purchaseNo);
        if (remainingLines.Count == 0)
        {
            MessageBox.Show(
                owner,
                $"Purchase Order {poNo} has no remaining quantity to receive.",
                "Create Purchase / GRN",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return false;
        }

        var purchaseLines = remainingLines
            .Select((line, index) => CloneLine(line, purchaseNo, index + 1))
            .ToList();

        var defaults = new Dictionary<string, string>
        {
            ["purchaseNo"] = purchaseNo,
            ["supplier"] = ReadValue(poValues, "supplier"),
            ["referenceInvoiceNo"] = ReadValue(poValues, "referenceNo", poNo),
            ["purchaseDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["termDays"] = ReadValue(poValues, "termsDays", "0"),
            ["warehouse"] = ReadValue(poValues, "location"),
            ["purchaseOrderNo"] = poNo,
            ["status"] = "Received",
            ["discount"] = ReadValue(poValues, "discount", "0"),
            ["shippingCharges"] = ReadValue(poValues, "shipping", "0"),
            ["notes"] = ReadValue(poValues, "notes")
        };

        var wizard = new PurchaseWizardWindow(
            isEditMode: false,
            lineStore,
            calculationService,
            defaults,
            purchaseLines) { Owner = owner };

        if (ModelessDialogRunner.Show(wizard) != true)
        {
            return false;
        }

        savedPurchaseNo = purchaseRecord.SaveNewPurchaseHeader(wizard.Values, purchaseNo);

        if (paymentRecording is not null && documentPaymentStore is not null)
        {
            purchaseRecord.TryRecordPendingPaymentOnSave(
                paymentRecording,
                documentPaymentStore,
                wizard.Values,
                savedPurchaseNo);
        }

        fulfillment.SyncPurchaseOrderStatus(poNo, savedPurchaseNo);

        var postMessage = string.Empty;
        if (purchaseAutoPost is not null)
        {
            var postResult = purchaseAutoPost.TryAutoPost(savedPurchaseNo);
            if (postResult.Posted && !string.IsNullOrWhiteSpace(postResult.Summary))
            {
                postMessage = $"{Environment.NewLine}{Environment.NewLine}Stock updated: {postResult.Summary}";
            }
            else if (!string.IsNullOrWhiteSpace(postResult.ErrorMessage))
            {
                MessageBox.Show(
                    owner,
                    $"Purchase {savedPurchaseNo} was saved, but stock was not updated because posting failed:{Environment.NewLine}{postResult.ErrorMessage}{Environment.NewLine}{Environment.NewLine}Open the purchase and post it manually, or edit and save again.",
                    "Purchase posting",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            else if (postResult.IsDeferred && !string.IsNullOrWhiteSpace(postResult.Summary))
            {
                postMessage = $"{Environment.NewLine}{Environment.NewLine}{postResult.Summary}";
            }
        }

        var updated = fulfillment.GetFulfillment(poNo);
        var statusMessage = updated.IsFullyReceived
            ? $"Purchase {savedPurchaseNo} was created from PO {poNo}. The purchase order is now fully received."
            : $"Purchase {savedPurchaseNo} was created from PO {poNo}. {updated.PendingQty:0.##} quantity is still pending on this PO.";
        statusMessage += postMessage;
        MessageBox.Show(owner, statusMessage, "Purchase / GRN Created", MessageBoxButton.OK, MessageBoxImage.Information);
        return true;
    }

    private static DocumentLine CloneLine(DocumentLine source, string purchaseNo, int lineNo)
    {
        return new DocumentLine
        {
            DocumentNo = purchaseNo,
            LineNo = lineNo,
            Sku = source.Sku,
            ProductName = source.ProductName,
            Quantity = source.Quantity,
            UnitPrice = source.UnitPrice,
            UnitCost = source.UnitCost,
            ConversionFactor = source.ConversionFactor,
            ItemDiscount = source.ItemDiscount,
            AdtRate = source.AdtRate,
            HsCode = source.HsCode,
            UnitName = source.UnitName,
            BatchNumber = source.BatchNumber,
            ExpiryDate = source.ExpiryDate,
            GstRate = source.GstRate,
            Warehouse = source.Warehouse
        };
    }

    private static string ReadValue(IDictionary<string, string> values, string key, string fallback = "") =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;
}
