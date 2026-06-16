using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services.Reports;

public sealed class CashFlowReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly PaymentAccountLookupService _paymentAccountLookup;
    private readonly DocumentPaymentStore _paymentStore;

    public CashFlowReportService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _paymentAccountLookup = new PaymentAccountLookupService(recordStore, schemaCatalog);
        _paymentStore = new DocumentPaymentStore();
    }

    public ReportTableResult Build(DateRangeFilter filter)
    {
        filter = ReportFilterHelper.WithResolvedDates(filter);
        var rows = new List<CashFlowLine>();

        foreach (DataRow row in LoadJournalRows().Rows.Cast<DataRow>())
        {
            var date = ResolveVoucherDateTime(row);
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

            if (!_paymentAccountLookup.MatchesPaymentAccountFilter(filter.OptionOne, debitAccount) &&
                !_paymentAccountLookup.MatchesPaymentAccountFilter(filter.OptionOne, creditAccount))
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
                Col2 = ReportDataHelper.FormatTransactionDate(line.Date),
                Col3 = ReportDataHelper.FormatTransactionTime(line.Date),
                Col4 = line.Account,
                Col5 = line.Description,
                Col6 = line.PaymentMethod,
                Col7 = line.PaymentDetails,
                Col8 = line.Debit > 0 ? ReportDataHelper.FormatAmount(line.Debit) : string.Empty,
                Col9 = line.Credit > 0 ? ReportDataHelper.FormatAmount(line.Credit) : string.Empty,
                Col10 = ReportDataHelper.FormatAmount(runningAccount),
                Col11 = ReportDataHelper.FormatAmount(runningTotal)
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
                new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col2), Width = 110 },
                new() { Header = "Time", BindingPath = nameof(ReportTableRow.Col3), Width = 90 },
                new() { Header = "Account", BindingPath = nameof(ReportTableRow.Col4), Width = 160 },
                new() { Header = "Description", BindingPath = nameof(ReportTableRow.Col5), IsStarWidth = true },
                new() { Header = "Payment Method", BindingPath = nameof(ReportTableRow.Col6), Width = 120 },
                new() { Header = "Payment Details", BindingPath = nameof(ReportTableRow.Col7), Width = 160 },
                new() { Header = "Debit", BindingPath = nameof(ReportTableRow.Col8), Width = 100 },
                new() { Header = "Credit", BindingPath = nameof(ReportTableRow.Col9), Width = 100 },
                new() { Header = "Account B/L", BindingPath = nameof(ReportTableRow.Col10), Width = 110 },
                new() { Header = "Total Balance", BindingPath = nameof(ReportTableRow.Col11), Width = 110 }
            ],
            Rows = tableRows,
            FooterSummary = $"{tableRows.Count} transaction(s) | Credit: {tableRows.Sum(r => Parse(r.Col9)):N2} | Debit: {tableRows.Sum(r => Parse(r.Col8)):N2}"
        };
    }

    private DateTime ResolveVoucherDateTime(DataRow row)
    {
        var date = ReportDataHelper.ReadDateTime(row, "voucherDate") ?? DateTime.Today;
        if (TransactionDateTimeHelper.HasMeaningfulTime(date))
        {
            return date;
        }

        var enriched = TryResolvePaymentDateTime(row, ReportDataHelper.ReadDecimal(row, "amount"));
        if (enriched.HasValue)
        {
            return enriched.Value;
        }

        if (ReportDataHelper.ReadDateTime(row, "postedOn") is { } postedOn &&
            TransactionDateTimeHelper.HasMeaningfulTime(postedOn) &&
            postedOn.Date == date.Date)
        {
            return postedOn;
        }

        return date;
    }

    private DateTime? TryResolvePaymentDateTime(DataRow row, decimal amount)
    {
        var voucherNo = ReportDataHelper.ReadText(row, "voucherNo");
        if (!voucherNo.StartsWith("PAY-", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var reference = ReportDataHelper.ReadText(row, "reference");
        if (string.IsNullOrWhiteSpace(reference))
        {
            return null;
        }

        var candidates = _paymentStore.LoadAll()
            .Where(payment => payment.DocumentNo.Equals(reference, StringComparison.OrdinalIgnoreCase))
            .Where(payment => payment.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase))
            .ToList();

        DocumentPaymentRecord? match = null;
        if (amount > 0)
        {
            match = candidates.FirstOrDefault(payment =>
                       payment.Amount == amount || payment.NetToBank == amount)
                   ?? candidates.FirstOrDefault();
        }
        else
        {
            match = candidates.FirstOrDefault();
        }

        if (match is null)
        {
            return null;
        }

        return match.CreditDate ?? match.ApprovedAt ?? match.PaymentDate;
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
