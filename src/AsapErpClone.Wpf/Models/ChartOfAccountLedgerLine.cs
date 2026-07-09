namespace AsapErpClone.Wpf.Models;

public sealed class ChartOfAccountLedgerLine
{
    public DateTime OccurredAt { get; init; }
    public string DateDisplay { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Counterparty { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public decimal Debit { get; init; }
    public decimal Credit { get; init; }
    public decimal RunningBalance { get; init; }
}

public sealed class ChartOfAccountLedgerResult
{
    public string AccountName { get; init; } = string.Empty;
    public bool UsesPaymentAccounts { get; init; }
    public IReadOnlyList<ChartOfAccountLedgerLine> Lines { get; init; } = [];
}
