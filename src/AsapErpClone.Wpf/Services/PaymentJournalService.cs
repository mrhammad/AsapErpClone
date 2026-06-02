using System.Data;
using System.Globalization;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Creates journal vouchers for customer/supplier payments against chart of accounts.
/// </summary>
public sealed class PaymentJournalService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ChartOfAccountValidationService _chartAccountValidation;
    private readonly ChartOfAccountPostingSetupService _postingSetup;
    private readonly PaymentAccountLookupService _paymentAccountLookup;

    public PaymentJournalService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        ChartOfAccountValidationService chartAccountValidation)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _chartAccountValidation = chartAccountValidation;
        _postingSetup = new ChartOfAccountPostingSetupService(recordStore, schemaCatalog);
        _paymentAccountLookup = new PaymentAccountLookupService(recordStore, schemaCatalog);
    }

    public string? TryCreateSalePaymentVoucher(
        string invoiceNo,
        decimal amount,
        DateTime paymentDate,
        string paymentMethod,
        string paymentAccountLabel,
        string sourceModule,
        bool isPosted = true)
    {
        if (string.IsNullOrWhiteSpace(invoiceNo) || amount <= 0)
        {
            return null;
        }

        _postingSetup.EnsureRequiredAccounts();
        var cashAccount = ResolveCashOrBankAccount(paymentMethod, paymentAccountLabel);
        var receivableAccount = _chartAccountValidation.ResolvePostingAccount("Accounts Receivable", "Asset");

        return TryAppendPaymentVoucher(
            voucherPrefix: "PAY-SAL",
            documentNo: invoiceNo,
            paymentDate: paymentDate,
            debitAccount: cashAccount,
            creditAccount: receivableAccount.AccountName,
            amount: amount,
            narration: isPosted
                ? $"Payment received for sales invoice {invoiceNo}"
                : $"Payment received for sales invoice {invoiceNo} (awaiting GL post)",
            sourceModule: sourceModule,
            isAutoPosted: isPosted);
    }

    public string? TryCreatePurchasePaymentVoucher(
        string purchaseNo,
        decimal amount,
        DateTime paymentDate,
        string paymentMethod,
        string paymentAccountLabel,
        string sourceModule,
        bool isPosted = true)
    {
        if (string.IsNullOrWhiteSpace(purchaseNo) || amount <= 0)
        {
            return null;
        }

        _postingSetup.EnsureRequiredAccounts();
        var payableAccount = _chartAccountValidation.ResolvePostingAccount("Accounts Payable", "Liability");
        var cashAccount = ResolveCashOrBankAccount(paymentMethod, paymentAccountLabel);

        return TryAppendPaymentVoucher(
            voucherPrefix: "PAY-PUR",
            documentNo: purchaseNo,
            paymentDate: paymentDate,
            debitAccount: payableAccount.AccountName,
            creditAccount: cashAccount,
            amount: amount,
            narration: isPosted
                ? $"Payment made for purchase {purchaseNo}"
                : $"Payment made for purchase {purchaseNo} (awaiting GL post)",
            sourceModule: sourceModule,
            isAutoPosted: isPosted);
    }

    private string ResolveCashOrBankAccount(string paymentMethod, string paymentAccountLabel)
    {
        var linkedChartAccount = _paymentAccountLookup.TryResolveLinkedChartAccountName(paymentAccountLabel);
        if (!string.IsNullOrWhiteSpace(linkedChartAccount))
        {
            return _chartAccountValidation.ResolvePostingAccount(linkedChartAccount, "Asset").AccountName;
        }

        if (_paymentAccountLookup.IsKnownPaymentAccount(paymentAccountLabel))
        {
            return ResolveDefaultCashOrBankByMethod(paymentMethod);
        }

        var parsedName = ParseAccountNameFromLabel(paymentAccountLabel);
        if (!string.IsNullOrWhiteSpace(parsedName))
        {
            try
            {
                return _chartAccountValidation.ResolvePostingAccount(parsedName, "Asset").AccountName;
            }
            catch (InvalidOperationException)
            {
                return ResolveDefaultCashOrBankByMethod(paymentMethod);
            }
        }

        return ResolveDefaultCashOrBankByMethod(paymentMethod);
    }

    private string ResolveDefaultCashOrBankByMethod(string paymentMethod)
    {
        var useBank = paymentMethod.Contains("bank", StringComparison.OrdinalIgnoreCase) ||
                      paymentMethod.Contains("card", StringComparison.OrdinalIgnoreCase) ||
                      paymentMethod.Contains("transfer", StringComparison.OrdinalIgnoreCase) ||
                      paymentMethod.Contains("cheque", StringComparison.OrdinalIgnoreCase) ||
                      paymentMethod.Contains("check", StringComparison.OrdinalIgnoreCase) ||
                      paymentMethod.Contains("wallet", StringComparison.OrdinalIgnoreCase);

        var preferred = useBank ? "Bank" : "Cash";
        try
        {
            return _chartAccountValidation.ResolvePostingAccount(preferred, "Asset").AccountName;
        }
        catch
        {
            return _chartAccountValidation.ResolvePostingAccount("Cash", "Asset").AccountName;
        }
    }

    public static string ParseAccountNameFromLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label))
        {
            return string.Empty;
        }

        var trimmed = label.Trim();
        if (trimmed.Equals("POS", StringComparison.OrdinalIgnoreCase))
        {
            return "Cash";
        }

        return PaymentAccountLookupService.ExtractChartAccountName(trimmed);
    }

    private string? TryAppendPaymentVoucher(
        string voucherPrefix,
        string documentNo,
        DateTime paymentDate,
        string debitAccount,
        string creditAccount,
        decimal amount,
        string narration,
        string sourceModule,
        bool isAutoPosted)
    {
        var journalSchema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        var journalTable = _recordStore.Load(journalSchema);

        if (HasMatchingPaymentVoucher(journalTable, documentNo, voucherPrefix, amount))
        {
            return null;
        }

        var voucherNo = ResolveUniqueVoucherNumber(journalTable, $"{voucherPrefix}-{documentNo}");
        var row = journalTable.NewRow();
        row["voucherNo"] = voucherNo;
        row["voucherDate"] = paymentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        row["reference"] = documentNo;
        row["debitAccount"] = debitAccount;
        row["creditAccount"] = creditAccount;
        row["amount"] = amount.ToString("0.00", CultureInfo.InvariantCulture);
        row["narration"] = narration;

        if (journalTable.Columns.Contains("sourceModule"))
        {
            row["sourceModule"] = sourceModule;
        }

        if (journalTable.Columns.Contains("sourceDocument"))
        {
            row["sourceDocument"] = documentNo;
        }

        if (journalTable.Columns.Contains("isAutoPosted"))
        {
            row["isAutoPosted"] = isAutoPosted ? "true" : "false";
        }

        journalTable.Rows.Add(row);
        _recordStore.Save(journalSchema, journalTable);
        return voucherNo;
    }

    private static bool HasMatchingPaymentVoucher(
        DataTable journalTable,
        string documentNo,
        string voucherPrefix,
        decimal amount)
    {
        foreach (DataRow row in journalTable.Rows)
        {
            if (!ReportDataHelper.ReadText(row, "sourceDocument")
                    .Equals(documentNo, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var voucherNo = ReportDataHelper.ReadText(row, "voucherNo");
            var narration = ReportDataHelper.ReadText(row, "narration");
            if (!voucherNo.StartsWith(voucherPrefix, StringComparison.OrdinalIgnoreCase) &&
                !narration.Contains("Payment", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (ReportDataHelper.ReadDecimal(row, "amount") == amount)
            {
                return true;
            }
        }

        return false;
    }

    private static string ResolveUniqueVoucherNumber(DataTable journalTable, string preferred)
    {
        var existing = journalTable.Rows.Cast<DataRow>()
            .Select(row => ReportDataHelper.ReadText(row, "voucherNo"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (existing.Add(preferred))
        {
            return preferred;
        }

        var unique = $"{preferred}-{DateTime.Now:HHmmss}";
        existing.Add(unique);
        return unique;
    }
}
