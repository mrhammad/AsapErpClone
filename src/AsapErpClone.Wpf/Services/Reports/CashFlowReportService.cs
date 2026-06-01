using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services.Reports;

public sealed class CashFlowReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public CashFlowReportService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public ReportTableResult Build(DateRangeFilter filter)
    {
        filter = ReportFilterHelper.WithResolvedDates(filter);
        var rows = new List<CashFlowLine>();

        foreach (DataRow row in LoadJournalRows().Rows.Cast<DataRow>())
        {
            var date = ReportDataHelper.ReadDate(row, "voucherDate") ?? DateTime.Today;
            if (!ReportFilterHelper.InDateRange(date, filter))
            {
                continue;
            }

            var debitAccount = ReportDataHelper.ReadText(row, "debitAccount");
            var creditAccount = ReportDataHelper.ReadText(row, "creditAccount");
            var amount = ReportDataHelper.ReadDecimal(row, "amount");
            var narration = ReportDataHelper.ReadText(row, "narration");
            var reference = ReportDataHelper.ReadText(row, "reference");
            var voucherNo = ReportDataHelper.ReadText(row, "voucherNo");
            var transactionType = ResolveTransactionType(voucherNo, narration);

            if (!ReportFilterHelper.MatchesOption(filter.OptionOne, debitAccount, "All") &&
                !ReportFilterHelper.MatchesOption(filter.OptionOne, creditAccount, "All"))
            {
                continue;
            }

            if (!ReportFilterHelper.MatchesOption(filter.OptionFour, transactionType, "All"))
            {
                continue;
            }

            if (!ReportFilterHelper.MatchesOption(filter.OptionTwo, ExtractLocation(narration), "All Locations"))
            {
                continue;
            }

            var isReceipt = voucherNo.StartsWith("PAY-", StringComparison.OrdinalIgnoreCase) ||
                            narration.Contains("payment", StringComparison.OrdinalIgnoreCase) ||
                            creditAccount.Contains("Cash", StringComparison.OrdinalIgnoreCase) ||
                            creditAccount.Contains("Bank", StringComparison.OrdinalIgnoreCase);

            rows.Add(new CashFlowLine
            {
                Date = date,
                Account = isReceipt ? creditAccount : debitAccount,
                Description = string.IsNullOrWhiteSpace(narration) ? reference : narration,
                PaymentMethod = ResolvePaymentMethod(narration),
                PaymentDetails = reference,
                Debit = isReceipt ? 0 : amount,
                Credit = isReceipt ? amount : 0
            });
        }

        decimal runningAccount = 0;
        decimal runningTotal = 0;
        var tableRows = new List<ReportTableRow>();
        foreach (var line in rows.OrderBy(line => line.Date).ThenBy(line => line.Account, StringComparer.OrdinalIgnoreCase))
        {
            runningAccount += line.Credit - line.Debit;
            runningTotal += line.Credit - line.Debit;
            tableRows.Add(new ReportTableRow
            {
                Col2 = line.Date.ToString("dd/MM/yyyy hh:mm tt", CultureInfo.InvariantCulture),
                Col3 = line.Account,
                Col4 = line.Description,
                Col5 = line.PaymentMethod,
                Col6 = line.PaymentDetails,
                Col7 = line.Debit > 0 ? ReportDataHelper.FormatAmount(line.Debit) : string.Empty,
                Col8 = line.Credit > 0 ? ReportDataHelper.FormatAmount(line.Credit) : string.Empty,
                Col9 = ReportDataHelper.FormatAmount(runningAccount),
                Col10 = ReportDataHelper.FormatAmount(runningTotal)
            });
        }

        tableRows = ReportDataHelper.ApplySearch(tableRows, filter.GridSearch);

        return new ReportTableResult
        {
            ListTitle = "Cash Flow Report",
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(
                filter,
                ("Account", filter.OptionOne),
                ("Location", filter.OptionTwo),
                ("Transaction Type", filter.OptionFour)),
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 45 },
                new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col2), Width = 150 },
                new() { Header = "Account", BindingPath = nameof(ReportTableRow.Col3), Width = 160 },
                new() { Header = "Description", BindingPath = nameof(ReportTableRow.Col4), IsStarWidth = true },
                new() { Header = "Payment Method", BindingPath = nameof(ReportTableRow.Col5), Width = 120 },
                new() { Header = "Payment Details", BindingPath = nameof(ReportTableRow.Col6), Width = 160 },
                new() { Header = "Debit", BindingPath = nameof(ReportTableRow.Col7), Width = 100 },
                new() { Header = "Credit", BindingPath = nameof(ReportTableRow.Col8), Width = 100 },
                new() { Header = "Account B/L", BindingPath = nameof(ReportTableRow.Col9), Width = 110 },
                new() { Header = "Total Balance", BindingPath = nameof(ReportTableRow.Col10), Width = 110 }
            ],
            Rows = tableRows,
            FooterSummary = $"{tableRows.Count} transaction(s) | Credit: {tableRows.Sum(r => Parse(r.Col8)):N2} | Debit: {tableRows.Sum(r => Parse(r.Col7)):N2}"
        };
    }

    private DataTable LoadJournalRows()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        return _recordStore.Load(schema);
    }

    private static string ResolveTransactionType(string voucherNo, string narration)
    {
        if (voucherNo.StartsWith("PAY-", StringComparison.OrdinalIgnoreCase))
        {
            return "Payment";
        }

        if (voucherNo.StartsWith("SAL", StringComparison.OrdinalIgnoreCase) ||
            narration.Contains("sales", StringComparison.OrdinalIgnoreCase))
        {
            return "Sale";
        }

        if (voucherNo.StartsWith("PUR", StringComparison.OrdinalIgnoreCase) ||
            narration.Contains("purchase", StringComparison.OrdinalIgnoreCase))
        {
            return "Purchase";
        }

        return "Journal";
    }

    private static string ResolvePaymentMethod(string narration)
    {
        if (narration.Contains("cheque", StringComparison.OrdinalIgnoreCase))
        {
            return "Cheque";
        }

        if (narration.Contains("cash", StringComparison.OrdinalIgnoreCase))
        {
            return "Cash";
        }

        if (narration.Contains("bank", StringComparison.OrdinalIgnoreCase))
        {
            return "Bank";
        }

        return string.Empty;
    }

    private static string ExtractLocation(string narration) => narration;

    private static decimal Parse(string text) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private sealed class CashFlowLine
    {
        public DateTime Date { get; init; }
        public string Account { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string PaymentMethod { get; init; } = string.Empty;
        public string PaymentDetails { get; init; } = string.Empty;
        public decimal Debit { get; init; }
        public decimal Credit { get; init; }
    }
}
