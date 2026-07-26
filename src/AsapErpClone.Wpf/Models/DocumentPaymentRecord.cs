namespace AsapErpClone.Wpf.Models;

public sealed class DocumentPaymentRecord
{
    public string PaymentId { get; set; } = string.Empty;

    public string DocumentType { get; set; } = string.Empty;

    public string DocumentNo { get; set; } = string.Empty;

    public string PartyName { get; set; } = string.Empty;

    public string ContactRole { get; set; } = string.Empty;

    public decimal Amount { get; set; }

    public DateTime PaymentDate { get; set; }

    public string PaymentMethod { get; set; } = string.Empty;

    public string PaymentAccount { get; set; } = string.Empty;

    public string ReferenceNo { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    public string Status { get; set; } = "Pending";

    public string ChequeNumber { get; set; } = string.Empty;

    public string ChequeBankName { get; set; } = string.Empty;

    public DateTime? ChequeExpectedCreditDate { get; set; }

    public DateTime? CreditDate { get; set; }

    public string ApprovalNotes { get; set; } = string.Empty;

    public decimal Wht { get; set; }

    public decimal AdvanceTax { get; set; }

    public decimal BankCharges { get; set; }

    public decimal OtherDeduction { get; set; }

    public DateTime RecordedAt { get; set; }

    public DateTime? ApprovedAt { get; set; }

    public bool IsCheque =>
        !string.IsNullOrWhiteSpace(PaymentMethod) &&
        PaymentMethod.Contains("cheque", StringComparison.OrdinalIgnoreCase);

    public bool IsSupplierContact =>
        ContactRole.Equals("Supplier", StringComparison.OrdinalIgnoreCase);

    public decimal TotalDeductions => Wht + AdvanceTax + BankCharges + OtherDeduction;

    public decimal NetToBank => Math.Max(Amount - TotalDeductions, 0);

    public string DisplayReference =>
        IsCheque && !string.IsNullOrWhiteSpace(ChequeNumber)
            ? ChequeNumber
            : ReferenceNo;
}

public sealed class PaymentApprovalResult
{
    public bool Approved { get; init; }

    public DateTime CreditDate { get; init; }

    public string ApprovalNotes { get; init; } = string.Empty;

    public decimal Wht { get; init; }

    public decimal AdvanceTax { get; init; }

    public decimal BankCharges { get; init; }

    public decimal OtherDeduction { get; init; }
}
