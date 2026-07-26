using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ContactOpeningBalanceService
{
    private readonly DocumentPaymentStore _paymentStore;

    public ContactOpeningBalanceService(DocumentPaymentStore paymentStore)
    {
        _paymentStore = paymentStore;
    }

    public static string ResolveDocumentKey(IDictionary<string, string?> values)
    {
        var code = ReadValue(values, "contactCode");
        if (!string.IsNullOrWhiteSpace(code))
        {
            return code.Trim();
        }

        var name = ReadValue(values, "contactName");
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name.Trim();
        }

        return ReadValue(values, "businessName").Trim();
    }

    public static string ResolveDocumentKey(DataRow row)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DataColumn column in row.Table.Columns)
        {
            values[column.ColumnName] = row[column]?.ToString();
        }

        return ResolveDocumentKey(values);
    }

    public static bool IsCustomerContact(string? contactType)
    {
        if (string.IsNullOrWhiteSpace(contactType))
        {
            return false;
        }

        return contactType.Contains("Customer", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSupplierContact(string? contactType)
    {
        if (string.IsNullOrWhiteSpace(contactType))
        {
            return false;
        }

        return contactType.Contains("Supplier", StringComparison.OrdinalIgnoreCase);
    }

    public static bool SupportsOpeningPayment(string? contactType) =>
        IsCustomerContact(contactType) || IsSupplierContact(contactType);

    public static decimal GetReceivableOpening(IDictionary<string, string?> values) =>
        Math.Max(0m, ReadDecimal(values, "opening"));

    public decimal SumApprovedOpeningPayments(string documentKey) =>
        _paymentStore
            .GetForDocument(DocumentPaymentStore.ContactOpeningDocumentType, documentKey)
            .Where(payment => payment.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase))
            .Sum(payment => payment.Amount);

    public decimal GetOutstandingOpening(IDictionary<string, string?> values)
    {
        var opening = GetReceivableOpening(values);
        if (opening <= 0)
        {
            return 0;
        }

        var documentKey = ResolveDocumentKey(values);
        if (string.IsNullOrWhiteSpace(documentKey))
        {
            return opening;
        }

        return Math.Max(0m, opening - SumApprovedOpeningPayments(documentKey));
    }

    public DocumentPaymentRecord? GetLatestPending(string documentKey) =>
        _paymentStore.GetLatestPending(DocumentPaymentStore.ContactOpeningDocumentType, documentKey);

    public bool ShouldShowOpeningPaymentButton(IDictionary<string, string?> values)
    {
        if (!SupportsOpeningPayment(ReadValue(values, "contactType")))
        {
            return false;
        }

        if (GetReceivableOpening(values) <= 0)
        {
            return false;
        }

        var documentKey = ResolveDocumentKey(values);
        if (string.IsNullOrWhiteSpace(documentKey))
        {
            return false;
        }

        return GetOutstandingOpening(values) > 0;
    }

    public bool CanRecordOpeningPayment(IDictionary<string, string?> values)
    {
        if (!ShouldShowOpeningPaymentButton(values))
        {
            return false;
        }

        var documentKey = ResolveDocumentKey(values);
        return GetLatestPending(documentKey) is null;
    }

    public bool CanReceiveOpeningPayment(IDictionary<string, string?> values) =>
        CanRecordOpeningPayment(values);

    private static string ReadValue(IDictionary<string, string?> values, string key)
    {
        return values.TryGetValue(key, out var value) ? value?.Trim() ?? string.Empty : string.Empty;
    }

    private static decimal ReadDecimal(IDictionary<string, string?> values, string key)
    {
        var text = ReadValue(values, key);
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0m;
    }
}
