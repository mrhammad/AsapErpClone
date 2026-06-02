namespace AsapErpClone.Wpf.Models;

public sealed class PaymentAccountLedgerLine
{
    public DateTime OccurredAt { get; init; }

    public string DateDisplay { get; init; } = string.Empty;

    public string Type { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public decimal Debit { get; init; }

    public decimal Credit { get; init; }

    public decimal Balance { get; init; }

    public string DebitDisplay => Debit > 0 ? Debit.ToString("N2") : string.Empty;

    public string CreditDisplay => Credit > 0 ? Credit.ToString("N2") : string.Empty;

    public string BalanceDisplay => Balance.ToString("N2");

    public bool AffectsBalance { get; init; } = true;
}

public sealed class PaymentAccountLedgerResult
{
    public string AccountName { get; init; } = string.Empty;

    public decimal OpeningBalance { get; init; }

    public decimal CurrentBalance { get; init; }

    public IReadOnlyList<PaymentAccountLedgerLine> Lines { get; init; } = [];
}
