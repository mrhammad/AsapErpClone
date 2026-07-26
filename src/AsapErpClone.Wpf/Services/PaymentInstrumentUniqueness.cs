using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Prevents duplicate cheque numbers and bank-transfer reference numbers
/// across DocumentPayments and sales invoices (internal sales + POS).
/// </summary>
public static class PaymentInstrumentUniqueness
{
    public static string? TryValidate(
        DocumentPaymentStore paymentStore,
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        string paymentMethod,
        string? chequeNumber,
        string? referenceNo,
        string? excludePaymentId = null,
        string? excludeInvoiceNo = null)
    {
        if (!DocumentPaymentStore.IsChequeMethod(paymentMethod) &&
            !DocumentPaymentStore.IsBankTransferMethod(paymentMethod))
        {
            return null;
        }

        var instrument = DocumentPaymentStore.IsChequeMethod(paymentMethod)
            ? FirstNonEmpty(chequeNumber, referenceNo)
            : (referenceNo ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(instrument))
        {
            return DocumentPaymentStore.IsChequeMethod(paymentMethod)
                ? "Cheque number is required."
                : "Bank transfer reference # is required.";
        }

        // Auto-filled invoice number as placeholder is unique by document; skip duplicate check.
        if (!string.IsNullOrWhiteSpace(excludeInvoiceNo) &&
            instrument.Equals(excludeInvoiceNo.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var paymentDuplicate = paymentStore.FindDuplicateChequeOrBankTransfer(
            paymentMethod,
            chequeNumber,
            referenceNo,
            excludePaymentId);
        if (paymentDuplicate is not null)
        {
            return DocumentPaymentStore.IsChequeMethod(paymentMethod)
                ? DocumentPaymentStore.FormatChequeDuplicateMessage(instrument, paymentDuplicate)
                : DocumentPaymentStore.FormatBankTransferDuplicateMessage(instrument, paymentDuplicate);
        }

        var invoiceDuplicate = FindSalesInvoiceUsingInstrument(
            recordStore,
            schemaCatalog,
            paymentMethod,
            instrument,
            excludeInvoiceNo);
        if (invoiceDuplicate is not null)
        {
            var label = DocumentPaymentStore.IsChequeMethod(paymentMethod)
                ? "Cheque number"
                : "Bank transfer reference";
            return $"{label} \"{instrument}\" is already used on sales invoice {invoiceDuplicate}.";
        }

        return null;
    }

    private static string? FindSalesInvoiceUsingInstrument(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        string paymentMethod,
        string instrument,
        string? excludeInvoiceNo)
    {
        var schema = schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        DataTable table;
        try
        {
            table = recordStore.Load(schema);
        }
        catch
        {
            return null;
        }

        if (!table.Columns.Contains("paymentReferenceNo") || !table.Columns.Contains("paymentMethod"))
        {
            return null;
        }

        foreach (DataRow row in table.Rows)
        {
            if (row.RowState == DataRowState.Deleted)
            {
                continue;
            }

            var invoiceNo = ReadText(row, "invoiceNo");
            if (!string.IsNullOrWhiteSpace(excludeInvoiceNo) &&
                invoiceNo.Equals(excludeInvoiceNo.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var method = ReadText(row, "paymentMethod");
            var reference = ReadText(row, "paymentReferenceNo");
            if (string.IsNullOrWhiteSpace(reference) ||
                !reference.Equals(instrument, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (DocumentPaymentStore.IsChequeMethod(paymentMethod) &&
                DocumentPaymentStore.IsChequeMethod(method))
            {
                return invoiceNo;
            }

            if (DocumentPaymentStore.IsBankTransferMethod(paymentMethod) &&
                DocumentPaymentStore.IsBankTransferMethod(method))
            {
                return invoiceNo;
            }
        }

        return null;
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;

    private static string ReadText(DataRow row, string column) =>
        row.Table.Columns.Contains(column) ? row[column]?.ToString()?.Trim() ?? string.Empty : string.Empty;
}
