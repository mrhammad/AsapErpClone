namespace AsapErpClone.Wpf.Models;

public sealed class StockMovementLedgerLine
{
    public DateTime OccurredAt { get; init; }
    public string DateDisplay { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Reference { get; init; } = string.Empty;
    public string PartyNotes { get; init; } = string.Empty;
    public decimal QtyIn { get; init; }
    public decimal QtyOut { get; init; }
    public string QtyInDisplay => QtyIn > 0 ? $"+{QtyIn:0.##}" : string.Empty;
    public string QtyOutDisplay => QtyOut > 0 ? $"-{QtyOut:0.##}" : string.Empty;
    public decimal Balance { get; init; }
    public string BalanceDisplay => Balance.ToString("0.##");
    public string CreatedByDisplay { get; init; } = "System";
    public bool IsOpeningRow { get; init; }
    public bool IsClosingRow { get; init; }
}

public sealed class StockMovementTypeSummary
{
    public string Label { get; init; } = string.Empty;
    public decimal NetQuantity { get; init; }
    public int TransactionCount { get; init; }
    public string NetDisplay => NetQuantity >= 0 ? $"+{NetQuantity:0.##}" : NetQuantity.ToString("0.##");
}

public sealed class StockMovementLedgerResult
{
    public string Sku { get; init; } = string.Empty;
    public string ProductName { get; init; } = string.Empty;
    public string LocationLabel { get; init; } = "All Locations";
    public decimal CurrentStock { get; init; }
    public decimal TransactionClosingStock { get; init; }
    public decimal ReconciliationDifference { get; init; }
    public bool IsReconciled => Math.Abs(ReconciliationDifference) <= 0.0001m;
    public string ReconciliationDifferenceDisplay =>
        ReconciliationDifference == 0 ? "0" : ReconciliationDifference.ToString("+0.##;-0.##");
    public DateTime FromDate { get; init; }
    public DateTime ToDate { get; init; }
    public IReadOnlyList<StockMovementLedgerLine> Lines { get; init; } = [];
    public IReadOnlyList<StockMovementTypeSummary> TypeSummaries { get; init; } = [];
    public int TransactionCount { get; init; }
}

public sealed class StockMovementLedgerRequest
{
    public string Sku { get; init; } = string.Empty;
    public string ProductName { get; init; } = string.Empty;
    public string? Location { get; init; }
    public DateTime FromDate { get; init; } = new(2020, 1, 1);
    public DateTime ToDate { get; init; } = DateTime.Today;
}
