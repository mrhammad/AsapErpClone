namespace AsapErpClone.Wpf.Models;

public sealed class ContactLedgerLine
{
    public DateTime OccurredAt { get; init; }
    public string DateTimeDisplay { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Reference { get; init; } = string.Empty;
    public decimal Debit { get; init; }
    public decimal Credit { get; init; }
    public string DebitDisplay => Debit > 0 ? Debit.ToString("N2") : string.Empty;
    public string CreditDisplay => Credit > 0 ? Credit.ToString("N2") : string.Empty;
    public decimal BalanceAmount { get; init; }
    public string BalanceSide { get; init; } = "Dr";
    public string BalanceDisplay => $"{BalanceAmount:N2} {BalanceSide}";
    public bool IsClosingRow { get; init; }
}

public sealed class ContactLedgerResult
{
    public string ContactName { get; init; } = string.Empty;
    public string ContactType { get; init; } = string.Empty;
    public bool IsSupplierPerspective { get; init; }
    public IReadOnlyList<ContactLedgerLine> Lines { get; init; } = [];
    public decimal TotalDebit { get; init; }
    public decimal TotalCredit { get; init; }
    public decimal ClosingBalance { get; init; }
    public string ClosingSide { get; init; } = "Dr";
    public string ClosingDisplay => $"{ClosingBalance:N2} {ClosingSide}";
    public decimal SignedClosingBalance =>
        ClosingSide.Equals("Dr", StringComparison.OrdinalIgnoreCase)
            ? ClosingBalance
            : -ClosingBalance;
}
