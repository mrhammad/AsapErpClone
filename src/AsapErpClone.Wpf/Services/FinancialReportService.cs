using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class FinancialReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public FinancialReportService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public ProfitLossReport BuildProfitAndLoss(DateRangeFilter filter)
    {
        var sales = LoadSalesInRange(filter);
        var purchases = LoadPurchasesInRange(filter);

        var grossSales = sales.Sum(row => row.Total);
        var salesDiscount = sales.Sum(row => row.Discount);
        var netSales = grossSales - salesDiscount;
        var purchaseTotal = purchases.Sum(row => row.Total);
        var purchaseDiscount = purchases.Sum(row => row.Discount);
        var netPurchases = purchaseTotal - purchaseDiscount;
        var expenses = SumExpenseVouchers(filter);
        var grossProfit = netSales - netPurchases;
        var netProfit = grossProfit - expenses;

        return new ProfitLossReport
        {
            GrossSales = grossSales,
            SalesDiscount = salesDiscount,
            NetSales = netSales,
            Purchases = purchaseTotal,
            PurchaseDiscount = purchaseDiscount,
            NetPurchases = netPurchases,
            GrossProfit = grossProfit,
            TotalExpenses = expenses,
            NetProfit = netProfit,
            GrossMarginPercent = netSales > 0 ? (grossProfit / netSales) * 100m : 0m
        };
    }

    public CashFlowReport BuildCashFlow(DateRangeFilter filter)
    {
        var salesCollections = LoadSalesInRange(filter).Sum(row => row.Paid);
        var purchasePayments = LoadPurchasesInRange(filter).Sum(row => row.Paid);
        var expensePayments = SumExpenseVouchers(filter);
        var inflows = salesCollections;
        var outflows = purchasePayments + expensePayments;

        var paymentSchema = _schemaCatalog.GetSchemaOrDefault("accounting-payment-accounts", "Payment Accounts");
        var accounts = _recordStore.Load(paymentSchema).Rows.Cast<DataRow>()
            .Select(row => new PaymentAccountBalanceRow
            {
                AccountName = ReportDataHelper.ReadText(row, "accountName"),
                AccountType = ReportDataHelper.ReadText(row, "bankName", ReportDataHelper.ReadText(row, "linkedAccount")),
                OpeningBalance = 0,
                CurrentBalance = ReportDataHelper.ReadDecimal(row, "balance")
            })
            .OrderBy(row => row.AccountName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new CashFlowReport
        {
            SalesCollections = salesCollections,
            PurchasePayments = purchasePayments,
            ExpensePayments = expensePayments,
            TotalInflows = inflows,
            TotalOutflows = outflows,
            NetCashFlow = inflows - outflows,
            PaymentAccounts = accounts
        };
    }

    public ExpenseSummaryReport BuildExpenseSummary(DateRangeFilter filter)
    {
        var vouchers = LoadJournalVouchersInRange(filter)
            .Where(voucher => voucher.IsExpense)
            .ToList();

        var total = vouchers.Sum(voucher => voucher.Amount);
        var byCategory = vouchers
            .GroupBy(voucher => voucher.Category, StringComparer.OrdinalIgnoreCase)
            .Select(group => new ExpenseCategoryRow
            {
                Category = group.Key,
                Count = group.Count(),
                Amount = group.Sum(voucher => voucher.Amount),
                Percent = total > 0 ? (group.Sum(voucher => voucher.Amount) / total) * 100m : 0m
            })
            .OrderByDescending(row => row.Amount)
            .ToList();

        var byDay = vouchers
            .GroupBy(voucher => voucher.Date.Date)
            .OrderByDescending(group => group.Key)
            .Select(group => new ExpenseDailyRow
            {
                DateDisplay = ReportDataHelper.FormatDate(group.Key),
                Count = group.Count(),
                Amount = group.Sum(voucher => voucher.Amount)
            })
            .ToList();

        return new ExpenseSummaryReport
        {
            ByCategory = byCategory,
            ByDay = byDay,
            TotalExpenses = total
        };
    }

    public TrialBalanceReport BuildTrialBalance(DateTime asOfDate)
    {
        var accounts = LoadDetailAccounts();
        var balances = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        foreach (var account in accounts)
        {
            balances[account.Name] = account.OpeningBalance;
        }

        foreach (var voucher in LoadJournalVouchersUpTo(asOfDate))
        {
            if (!balances.ContainsKey(voucher.DebitAccount))
            {
                balances[voucher.DebitAccount] = 0;
            }

            if (!balances.ContainsKey(voucher.CreditAccount))
            {
                balances[voucher.CreditAccount] = 0;
            }

            balances[voucher.DebitAccount] += voucher.Amount;
            balances[voucher.CreditAccount] -= voucher.Amount;
        }

        var rows = accounts.Select(account =>
        {
            balances.TryGetValue(account.Name, out var balance);
            var debit = balance > 0 ? balance : 0;
            var credit = balance < 0 ? Math.Abs(balance) : 0;
            return new TrialBalanceRow
            {
                AccountCode = account.Code,
                AccountName = account.Name,
                AccountType = account.Type,
                Debit = debit,
                Credit = credit
            };
        }).Where(row => row.Debit > 0 || row.Credit > 0)
          .OrderBy(row => row.AccountCode, StringComparer.OrdinalIgnoreCase)
          .ToList();

        return new TrialBalanceReport
        {
            AsOfDate = asOfDate,
            Rows = rows,
            TotalDebit = rows.Sum(row => row.Debit),
            TotalCredit = rows.Sum(row => row.Credit)
        };
    }

    public ReportTableResult BuildTrialBalanceTable(DateTime asOfDate)
    {
        var report = BuildTrialBalance(asOfDate);
        var rows = ReportDataHelper.Renumber(report.Rows.Select(row => new ReportTableRow
        {
            Col2 = row.AccountCode,
            Col3 = row.AccountName,
            Col4 = row.AccountType,
            Col5 = ReportDataHelper.FormatAmount(row.Debit),
            Col6 = ReportDataHelper.FormatAmount(row.Credit)
        }).ToList());

        rows.Add(new ReportTableRow
        {
            Col3 = "Total",
            Col5 = ReportDataHelper.FormatAmount(report.TotalDebit),
            Col6 = ReportDataHelper.FormatAmount(report.TotalCredit)
        });

        return new ReportTableResult
        {
            ListTitle = $"Trial Balance as of {ReportDataHelper.FormatDate(asOfDate)}",
            FilterSummary = report.IsBalanced
                ? "Balanced"
                : $"NOT BALANCED (Diff: {ReportDataHelper.FormatAmount(report.Difference)})",
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
                new() { Header = "Code", BindingPath = nameof(ReportTableRow.Col2), Width = 90 },
                new() { Header = "Account Name", BindingPath = nameof(ReportTableRow.Col3), IsStarWidth = true },
                new() { Header = "Type", BindingPath = nameof(ReportTableRow.Col4), Width = 110 },
                new() { Header = "Debit", BindingPath = nameof(ReportTableRow.Col5), Width = 110, StringFormat = "N2" },
                new() { Header = "Credit", BindingPath = nameof(ReportTableRow.Col6), Width = 110, StringFormat = "N2" }
            ],
            Rows = rows,
            FooterSummary = report.IsBalanced
                ? "Trial balance is balanced."
                : $"NOT BALANCED (Diff: {ReportDataHelper.FormatAmount(report.Difference)})"
        };
    }

    public ReportTableResult BuildExpenseCategoryTable(DateRangeFilter filter)
    {
        var report = BuildExpenseSummary(filter);
        var rows = ReportDataHelper.Renumber(report.ByCategory.Select(row => new ReportTableRow
        {
            Col2 = row.Category,
            Col3 = row.Count.ToString(CultureInfo.InvariantCulture),
            Col4 = ReportDataHelper.FormatAmount(row.Amount),
            Col5 = $"{row.Percent:0.#}%"
        }).ToList());

        return new ReportTableResult
        {
            ListTitle = "Expenses by Category",
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(filter),
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
                new() { Header = "Category", BindingPath = nameof(ReportTableRow.Col2), IsStarWidth = true },
                new() { Header = "Count", BindingPath = nameof(ReportTableRow.Col3), Width = 80 },
                new() { Header = "Amount", BindingPath = nameof(ReportTableRow.Col4), Width = 110, StringFormat = "N2" },
                new() { Header = "%", BindingPath = nameof(ReportTableRow.Col5), Width = 80 }
            ],
            Rows = rows,
            FooterSummary = $"Total: {ReportDataHelper.FormatAmount(report.TotalExpenses)}"
        };
    }

    public ReportTableResult BuildExpenseDailyTable(DateRangeFilter filter)
    {
        var report = BuildExpenseSummary(filter);
        var rows = ReportDataHelper.Renumber(report.ByDay.Select(row => new ReportTableRow
        {
            Col2 = row.DateDisplay,
            Col3 = row.Count.ToString(CultureInfo.InvariantCulture),
            Col4 = ReportDataHelper.FormatAmount(row.Amount)
        }).ToList());

        return new ReportTableResult
        {
            ListTitle = "Daily Expenses",
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(filter),
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
                new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col2), Width = 120 },
                new() { Header = "Count", BindingPath = nameof(ReportTableRow.Col3), Width = 80 },
                new() { Header = "Amount", BindingPath = nameof(ReportTableRow.Col4), Width = 110, StringFormat = "N2" }
            ],
            Rows = rows,
            FooterSummary = $"Total: {ReportDataHelper.FormatAmount(report.TotalExpenses)}"
        };
    }

    public ReportTableResult BuildPaymentAccountsTable()
    {
        var report = BuildCashFlow(new DateRangeFilter());
        var rows = ReportDataHelper.Renumber(report.PaymentAccounts.Select(row => new ReportTableRow
        {
            Col2 = row.AccountName,
            Col3 = row.AccountType,
            Col4 = ReportDataHelper.FormatAmount(row.OpeningBalance),
            Col5 = ReportDataHelper.FormatAmount(row.CurrentBalance)
        }).ToList());

        return new ReportTableResult
        {
            ListTitle = "Payment Account Balances",
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
                new() { Header = "Account Name", BindingPath = nameof(ReportTableRow.Col2), IsStarWidth = true },
                new() { Header = "Type", BindingPath = nameof(ReportTableRow.Col3), Width = 120 },
                new() { Header = "Opening Balance", BindingPath = nameof(ReportTableRow.Col4), Width = 130, StringFormat = "N2" },
                new() { Header = "Current Balance", BindingPath = nameof(ReportTableRow.Col5), Width = 130, StringFormat = "N2" }
            ],
            Rows = rows,
            FooterSummary = $"Total Cash Balance: {ReportDataHelper.FormatAmount(report.PaymentAccounts.Sum(account => account.CurrentBalance))}"
        };
    }

    private decimal SumExpenseVouchers(DateRangeFilter filter) =>
        LoadJournalVouchersInRange(filter)
            .Where(voucher => voucher.IsExpense)
            .Sum(voucher => voucher.Amount);

    private List<DocumentAmountRow> LoadSalesInRange(DateRangeFilter filter) =>
        LoadAmountRows(
            _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales"),
            "invoiceDate",
            "invoiceTotal",
            "discount",
            "paymentAmount",
            filter);

    private List<DocumentAmountRow> LoadPurchasesInRange(DateRangeFilter filter) =>
        LoadAmountRows(
            _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases"),
            "purchaseDate",
            "grandTotal",
            "discount",
            "paymentAmount",
            filter);

    private List<DocumentAmountRow> LoadAmountRows(
        ModuleSchema schema,
        string dateColumn,
        string totalColumn,
        string discountColumn,
        string paidColumn,
        DateRangeFilter filter)
    {
        return _recordStore.Load(schema).Rows.Cast<DataRow>()
            .Where(row => InDateRange(ReportDataHelper.ReadDate(row, dateColumn) ?? DateTime.Today, filter))
            .Select(row => new DocumentAmountRow
            {
                Total = ReportDataHelper.ReadDecimal(row, totalColumn),
                Discount = ReportDataHelper.ReadDecimal(row, discountColumn),
                Paid = ReportDataHelper.ReadDecimal(row, paidColumn)
            })
            .ToList();
    }

    private List<AccountInfo> LoadDetailAccounts()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("accounting-chart-of-accounts", "Chart of Accounts");
        return _recordStore.Load(schema).Rows.Cast<DataRow>()
            .Where(row =>
                ReportDataHelper.ReadText(row, "accountClass").Contains("Detail", StringComparison.OrdinalIgnoreCase) &&
                ReportDataHelper.ReadText(row, "status", "Active").Equals("Active", StringComparison.OrdinalIgnoreCase))
            .Select(row => new AccountInfo
            {
                Code = ReportDataHelper.ReadText(row, "accountCode"),
                Name = ReportDataHelper.ReadText(row, "accountName"),
                Type = ReportDataHelper.ReadText(row, "accountType"),
                OpeningBalance = ReportDataHelper.ReadDecimal(row, "openingBalance")
            })
            .ToList();
    }

    private List<JournalVoucherInfo> LoadJournalVouchersInRange(DateRangeFilter filter) =>
        LoadJournalVouchersUpTo(filter.ToDate ?? DateTime.Today)
            .Where(voucher => !filter.FromDate.HasValue || voucher.Date.Date >= filter.FromDate.Value.Date)
            .ToList();

    private List<JournalVoucherInfo> LoadJournalVouchersUpTo(DateTime asOfDate)
    {
        var expenseAccounts = LoadDetailAccounts()
            .Where(account => account.Type.Equals("Expense", StringComparison.OrdinalIgnoreCase))
            .Select(account => account.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var schema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        return _recordStore.Load(schema).Rows.Cast<DataRow>()
            .Select(row =>
            {
                var debit = ReportDataHelper.ReadText(row, "debitAccount");
                var credit = ReportDataHelper.ReadText(row, "creditAccount");
                var amount = ReportDataHelper.ReadDecimal(row, "amount");
                var date = ReportDataHelper.ReadDate(row, "voucherDate") ?? DateTime.Today;
                var isExpense = expenseAccounts.Contains(debit) || expenseAccounts.Contains(credit);
                var category = expenseAccounts.Contains(debit) ? debit : credit;
                return new JournalVoucherInfo
                {
                    Date = date,
                    Amount = amount,
                    DebitAccount = debit,
                    CreditAccount = credit,
                    IsExpense = isExpense,
                    Category = string.IsNullOrWhiteSpace(category) ? "General" : category
                };
            })
            .Where(voucher => voucher.Date.Date <= asOfDate.Date)
            .ToList();
    }

    private static bool InDateRange(DateTime date, DateRangeFilter filter)
    {
        if (filter.FromDate.HasValue && date.Date < filter.FromDate.Value.Date)
        {
            return false;
        }

        if (filter.ToDate.HasValue && date.Date > filter.ToDate.Value.Date)
        {
            return false;
        }

        return true;
    }

    private sealed class DocumentAmountRow
    {
        public decimal Total { get; init; }
        public decimal Discount { get; init; }
        public decimal Paid { get; init; }
    }

    private sealed class AccountInfo
    {
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Type { get; init; } = string.Empty;
        public decimal OpeningBalance { get; init; }
    }

    private sealed class JournalVoucherInfo
    {
        public DateTime Date { get; init; }
        public decimal Amount { get; init; }
        public string DebitAccount { get; init; } = string.Empty;
        public string CreditAccount { get; init; } = string.Empty;
        public bool IsExpense { get; init; }
        public string Category { get; init; } = string.Empty;
    }
}
