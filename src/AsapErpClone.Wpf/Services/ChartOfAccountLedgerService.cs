using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ChartOfAccountLedgerService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly PaymentAccountLedgerService _paymentAccountLedgerService;

    public ChartOfAccountLedgerService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        PaymentAccountLedgerService paymentAccountLedgerService)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _paymentAccountLedgerService = paymentAccountLedgerService;
    }

    public bool HasLinkedPaymentAccount(string chartAccountName)
    {
        var paymentSchema = _schemaCatalog.GetSchemaOrDefault("accounting-payment-accounts", "Payment Accounts");
        var paymentTable = _recordStore.Load(paymentSchema);
        foreach (DataRow paymentRow in paymentTable.Rows)
        {
            var linkedAccountName = PaymentAccountLookupService.ExtractChartAccountName(ReadText(paymentRow, "linkedAccount"));
            if (linkedAccountName.Equals(chartAccountName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public ChartOfAccountLedgerResult Build(string chartAccountName, decimal openingBalance)
    {
        if (HasLinkedPaymentAccount(chartAccountName))
        {
            return BuildFromLinkedPaymentAccounts(chartAccountName, openingBalance);
        }

        return BuildFromJournalVouchers(chartAccountName, openingBalance);
    }

    private ChartOfAccountLedgerResult BuildFromLinkedPaymentAccounts(string chartAccountName, decimal openingBalance)
    {
        var lines = new List<ChartOfAccountLedgerLine>();
        var paymentSchema = _schemaCatalog.GetSchemaOrDefault("accounting-payment-accounts", "Payment Accounts");
        var paymentTable = _recordStore.Load(paymentSchema);
        var transactionLines = new List<(DateTime OccurredAt, string PaymentAccount, PaymentAccountLedgerLine Line)>();
        var paymentOpeningTotal = 0m;

        foreach (DataRow paymentRow in paymentTable.Rows)
        {
            var linkedAccountName = PaymentAccountLookupService.ExtractChartAccountName(ReadText(paymentRow, "linkedAccount"));
            if (!linkedAccountName.Equals(chartAccountName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            paymentOpeningTotal += ReadDecimal(paymentRow, "openingBalance");

            var paymentValues = paymentSchema.Fields.ToDictionary(
                field => field.Key,
                field => ReadText(paymentRow, field.Key),
                StringComparer.OrdinalIgnoreCase);
            var ledger = _paymentAccountLedgerService.Build(paymentValues);
            var paymentAccountName = ReadText(paymentRow, "accountName");
            foreach (var line in ledger.Lines)
            {
                // Payment-account OPENING rows are consolidated into the chart OPENING
                // line below (avoid double-counting).
                if (line.Type.Equals("OPENING", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                transactionLines.Add((line.OccurredAt, paymentAccountName, line));
            }
        }

        // Prefer payment-account openings when present; otherwise keep the chart opening
        // (must not be wiped when payment accounts were added with opening 0).
        var effectiveOpening = paymentOpeningTotal != 0m ? paymentOpeningTotal : openingBalance;
        var runningBalance = effectiveOpening;

        lines.Add(new ChartOfAccountLedgerLine
        {
            OccurredAt = DateTime.Today.AddYears(-10),
            DateDisplay = TransactionDateTimeHelper.FormatDisplay(DateTime.Today.AddYears(-10)),
            Type = "OPENING",
            Counterparty = "Chart of Accounts",
            Description = "Opening balance",
            Debit = 0,
            Credit = effectiveOpening,
            RunningBalance = runningBalance
        });

        foreach (var entry in transactionLines.OrderBy(item => item.OccurredAt))
        {
            var line = entry.Line;
            if (line.AffectsBalance)
            {
                runningBalance += line.Credit - line.Debit;
            }

            lines.Add(new ChartOfAccountLedgerLine
            {
                OccurredAt = line.OccurredAt,
                DateDisplay = line.DateDisplay,
                Type = line.Type,
                Counterparty = entry.PaymentAccount,
                Description = line.Description,
                Debit = line.Debit,
                Credit = line.Credit,
                RunningBalance = runningBalance
            });
        }

        return new ChartOfAccountLedgerResult
        {
            AccountName = chartAccountName,
            UsesPaymentAccounts = true,
            Lines = lines
        };
    }

    private ChartOfAccountLedgerResult BuildFromJournalVouchers(string chartAccountName, decimal openingBalance)
    {
        var lines = new List<ChartOfAccountLedgerLine>();
        var runningBalance = openingBalance;

        lines.Add(new ChartOfAccountLedgerLine
        {
            OccurredAt = DateTime.Today.AddYears(-10),
            DateDisplay = TransactionDateTimeHelper.FormatDisplay(DateTime.Today.AddYears(-10)),
            Type = "OPENING",
            Counterparty = "Chart of Accounts",
            Description = "Opening balance",
            Debit = openingBalance >= 0 ? openingBalance : 0,
            Credit = openingBalance < 0 ? Math.Abs(openingBalance) : 0,
            RunningBalance = runningBalance
        });

        var journalSchema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        var journalTable = _recordStore.Load(journalSchema);
        var entries = new List<(DateTime Date, string VoucherNo, string Reference, string Counterparty, string Narration, decimal Debit, decimal Credit)>();

        foreach (DataRow row in journalTable.Rows)
        {
            var amount = ReadDecimal(row, "amount");
            if (amount <= 0)
            {
                continue;
            }

            var debitAccount = ReadText(row, "debitAccount");
            var creditAccount = ReadText(row, "creditAccount");
            var isDebit = debitAccount.Equals(chartAccountName, StringComparison.OrdinalIgnoreCase);
            var isCredit = creditAccount.Equals(chartAccountName, StringComparison.OrdinalIgnoreCase);
            if (!isDebit && !isCredit)
            {
                continue;
            }

            var date = ReportDataHelper.ReadDate(row, "voucherDate") ?? DateTime.Today;
            entries.Add((
                date,
                ReadText(row, "voucherNo"),
                ReadText(row, "reference"),
                isDebit ? creditAccount : debitAccount,
                ReadText(row, "narration"),
                isDebit ? amount : 0,
                isCredit ? amount : 0));
        }

        foreach (var entry in entries.OrderBy(item => item.Date).ThenBy(item => item.VoucherNo, StringComparer.OrdinalIgnoreCase))
        {
            runningBalance += entry.Debit - entry.Credit;
            lines.Add(new ChartOfAccountLedgerLine
            {
                OccurredAt = entry.Date,
                DateDisplay = TransactionDateTimeHelper.FormatDisplay(entry.Date),
                Type = ResolveJournalType(entry.VoucherNo),
                Counterparty = entry.Counterparty,
                Description = BuildJournalDescription(entry.VoucherNo, entry.Reference, entry.Narration),
                Debit = entry.Debit,
                Credit = entry.Credit,
                RunningBalance = runningBalance
            });
        }

        return new ChartOfAccountLedgerResult
        {
            AccountName = chartAccountName,
            UsesPaymentAccounts = false,
            Lines = lines
        };
    }

    private static string ResolveJournalType(string voucherNo)
    {
        if (string.IsNullOrWhiteSpace(voucherNo))
        {
            return "JOURNAL";
        }

        if (voucherNo.StartsWith("SAL", StringComparison.OrdinalIgnoreCase))
        {
            return "SALE";
        }

        if (voucherNo.StartsWith("COGS", StringComparison.OrdinalIgnoreCase))
        {
            return "COGS";
        }

        if (voucherNo.StartsWith("PUR", StringComparison.OrdinalIgnoreCase))
        {
            return "PURCHASE";
        }

        if (voucherNo.StartsWith("PAY", StringComparison.OrdinalIgnoreCase))
        {
            return "PAYMENT";
        }

        return "JOURNAL";
    }

    private static string BuildJournalDescription(string voucherNo, string reference, string narration)
    {
        if (!string.IsNullOrWhiteSpace(narration))
        {
            return narration;
        }

        if (!string.IsNullOrWhiteSpace(reference))
        {
            return $"{voucherNo} ({reference})";
        }

        return voucherNo;
    }

    private static string ReadText(DataRow row, string column) =>
        row.Table.Columns.Contains(column) ? row[column]?.ToString()?.Trim() ?? string.Empty : string.Empty;

    private static decimal ReadDecimal(DataRow row, string column)
    {
        return decimal.TryParse(ReadText(row, column), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }
}
