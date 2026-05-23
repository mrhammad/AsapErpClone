namespace AsapErpClone.Wpf.Models;

public sealed class ProfitLossReport
{
    public decimal GrossSales { get; set; }

    public decimal SalesDiscount { get; set; }

    public decimal NetSales { get; set; }

    public decimal Purchases { get; set; }

    public decimal PurchaseDiscount { get; set; }

    public decimal NetPurchases { get; set; }

    public decimal GrossProfit { get; set; }

    public decimal TotalExpenses { get; set; }

    public decimal NetProfit { get; set; }

    public decimal GrossMarginPercent { get; set; }
}

public sealed class CashFlowReport
{
    public decimal SalesCollections { get; set; }

    public decimal PurchasePayments { get; set; }

    public decimal ExpensePayments { get; set; }

    public decimal TotalInflows { get; set; }

    public decimal TotalOutflows { get; set; }

    public decimal NetCashFlow { get; set; }

    public IReadOnlyList<PaymentAccountBalanceRow> PaymentAccounts { get; set; } = [];
}

public sealed class PaymentAccountBalanceRow
{
    public string AccountName { get; set; } = string.Empty;

    public string AccountType { get; set; } = string.Empty;

    public decimal OpeningBalance { get; set; }

    public decimal CurrentBalance { get; set; }
}

public sealed class ExpenseSummaryReport
{
    public IReadOnlyList<ExpenseCategoryRow> ByCategory { get; set; } = [];

    public IReadOnlyList<ExpenseDailyRow> ByDay { get; set; } = [];

    public decimal TotalExpenses { get; set; }
}

public sealed class ExpenseCategoryRow
{
    public string Category { get; set; } = string.Empty;

    public int Count { get; set; }

    public decimal Amount { get; set; }

    public decimal Percent { get; set; }
}

public sealed class ExpenseDailyRow
{
    public string DateDisplay { get; set; } = string.Empty;

    public int Count { get; set; }

    public decimal Amount { get; set; }
}

public sealed class TrialBalanceReport
{
    public DateTime AsOfDate { get; set; }

    public IReadOnlyList<TrialBalanceRow> Rows { get; set; } = [];

    public decimal TotalDebit { get; set; }

    public decimal TotalCredit { get; set; }

    public decimal Difference => TotalDebit - TotalCredit;

    public bool IsBalanced => Math.Abs(Difference) < 0.01m;
}

public sealed class TrialBalanceRow
{
    public string AccountCode { get; set; } = string.Empty;

    public string AccountName { get; set; } = string.Empty;

    public string AccountType { get; set; } = string.Empty;

    public decimal Debit { get; set; }

    public decimal Credit { get; set; }
}
