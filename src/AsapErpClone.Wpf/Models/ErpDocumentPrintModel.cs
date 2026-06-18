namespace AsapErpClone.Wpf.Models;

public static class ErpDocumentPrintLayouts
{
    public const string Default = "default";

    public const string SalesInvoice = "sales-invoice";

    public const string PurchaseInvoice = "purchase-invoice";
}

public sealed class ErpDocumentPrintModel
{
    public string Layout { get; init; } = ErpDocumentPrintLayouts.Default;

    public string DocumentTitle { get; init; } = string.Empty;

    public string DocumentNumber { get; init; } = string.Empty;

    public string PartyLabel { get; init; } = "Party";

    public string PartyName { get; init; } = string.Empty;

    public string PartyAccount { get; init; } = string.Empty;

    public string CompanyName { get; init; } = string.Empty;

    public string CompanyAddress { get; init; } = string.Empty;

    public string CurrencyCode { get; init; } = "PKR";

    public string InvoiceDateDisplay { get; init; } = string.Empty;

    public string DueDateDisplay { get; init; } = string.Empty;

    public string PaymentTermsDisplay { get; init; } = string.Empty;

    public string PaymentStatus { get; init; } = string.Empty;

    public decimal SubtotalAmount { get; init; }

    public decimal TaxAmount { get; init; }

    public decimal DiscountAmount { get; init; }

    public decimal ShippingAmount { get; init; }

    public decimal GrandTotalAmount { get; init; }

    public decimal PaidAmount { get; init; }

    public decimal BalanceDueAmount { get; init; }

    public string AmountInWords { get; init; } = string.Empty;

    public string DocumentHeaderTitle { get; init; } = string.Empty;

    public string PartySectionLabel { get; init; } = string.Empty;

    public string DateFieldLabel { get; init; } = string.Empty;

    public string ReferenceNumber { get; init; } = string.Empty;

    public IReadOnlyList<ErpDocumentPrintField> HeaderFields { get; init; } = [];

    public IReadOnlyList<DocumentLine> Lines { get; init; } = [];

    public IReadOnlyList<ErpDocumentPrintAmountLine> AmountLines { get; init; } = [];

    public string Notes { get; init; } = string.Empty;

    public bool UsesStructuredInvoiceLayout =>
        Layout.Equals(ErpDocumentPrintLayouts.SalesInvoice, StringComparison.OrdinalIgnoreCase) ||
        Layout.Equals(ErpDocumentPrintLayouts.PurchaseInvoice, StringComparison.OrdinalIgnoreCase);

    public bool UsesSalesInvoiceLayout => UsesStructuredInvoiceLayout;
}

public sealed class ErpDocumentPrintField
{
    public string Label { get; init; } = string.Empty;

    public string Value { get; init; } = string.Empty;
}

public sealed class ErpDocumentPrintAmountLine
{
    public string Label { get; init; } = string.Empty;

    public string Value { get; init; } = string.Empty;

    public bool IsGrandTotal { get; init; }
}
