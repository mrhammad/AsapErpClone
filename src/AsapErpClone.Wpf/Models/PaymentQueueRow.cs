using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Models;

public sealed class PaymentQueueRow
{
    public DocumentPaymentRecord Payment { get; init; } = new();

    public string PaymentId => Payment.PaymentId;

    public string DocumentNo => Payment.DocumentNo;

    public string PartyName => Payment.PartyName;

    public string TypeLabel =>
        Payment.DocumentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase)
            ? "SALE"
            : Payment.DocumentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase)
                ? "OPENING"
                : "PURCHASE";

    public string MethodLabel => string.IsNullOrWhiteSpace(Payment.PaymentMethod)
        ? "—"
        : Payment.PaymentMethod.ToUpperInvariant();

    public string ChequeRefDisplay =>
        Payment.IsCheque && !string.IsNullOrWhiteSpace(Payment.ChequeNumber)
            ? string.IsNullOrWhiteSpace(Payment.ChequeBankName)
                ? Payment.ChequeNumber
                : $"{Payment.ChequeNumber} ({Payment.ChequeBankName})"
            : string.IsNullOrWhiteSpace(Payment.ReferenceNo) ? "—" : Payment.ReferenceNo;

    public decimal Amount => Payment.Amount;

    public string PayDateDisplay => TransactionDateTimeHelper.FormatGridDateTime(Payment.PaymentDate);

    public string CreditDateDisplay =>
        Payment.CreditDate.HasValue
            ? TransactionDateTimeHelper.FormatGridDateTime(Payment.CreditDate.Value)
            : Payment.ChequeExpectedCreditDate.HasValue
                ? TransactionDateTimeHelper.FormatGridDateTime(Payment.ChequeExpectedCreditDate.Value)
                : "—";

    public string StatusLabel => string.IsNullOrWhiteSpace(Payment.Status) ? "PENDING" : Payment.Status.ToUpperInvariant();

    public bool IsPending => Payment.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase);

    public bool CanApproveOrReject => IsPending;
}
