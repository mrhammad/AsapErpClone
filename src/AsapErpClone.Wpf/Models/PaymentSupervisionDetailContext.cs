namespace AsapErpClone.Wpf.Models;

public sealed class PaymentSupervisionDetailContext
{
    public DocumentPaymentRecord Payment { get; init; } = new();

    public string DocumentTypeLabel { get; init; } = string.Empty;

    public string DocumentTypeBadge { get; init; } = string.Empty;

    public decimal DocumentTotal { get; init; }

    public decimal PaidAmount { get; init; }

    public decimal BalanceDue { get; init; }

    public DateTime? DocumentDate { get; init; }

    public string DocumentDateDisplay { get; init; } = "—";

    public decimal NetAmount => Math.Max(Payment.Amount - Payment.TotalDeductions, 0);
}
