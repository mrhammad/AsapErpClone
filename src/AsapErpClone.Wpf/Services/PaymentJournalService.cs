using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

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
        bool isPosted = true,
        DocumentPaymentRecord? paymentDetails = null)
    {
        if (string.IsNullOrWhiteSpace(invoiceNo) || amount <= 0)
        {
            return null;
        }

        _postingSetup.EnsureRequiredAccounts();
        var cashAccount = ResolveCashOrBankAccount(paymentMethod, paymentAccountLabel);
        var receivableAccount = _chartAccountValidation.ResolvePostingAccount("Accounts Receivable", "Asset");

        if (paymentDetails is not null && paymentDetails.TotalDeductions > 0)
        {
            return TryCreatePaymentVoucherWithDeductions(
                voucherPrefix: "PAY-SAL",
                documentNo: invoiceNo,
                paymentDate: paymentDate,
                sourceModule: sourceModule,
                isPosted: isPosted,
                receivableAccount: receivableAccount.AccountName,
                cashAccount: cashAccount,
                grossAmount: amount,
                netToBank: paymentDetails.NetToBank,
                wht: paymentDetails.Wht,
                advanceTax: paymentDetails.AdvanceTax,
                bankCharges: paymentDetails.BankCharges,
                otherDeduction: paymentDetails.OtherDeduction,
                isSale: true);
        }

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

    public string? TryCreateContactOpeningPaymentVoucher(
        string contactKey,
        string customerName,
        decimal amount,
        DateTime paymentDate,
        string paymentMethod,
        string paymentAccountLabel,
        string sourceModule,
        bool isPosted = true,
        DocumentPaymentRecord? paymentDetails = null)
    {
        if (string.IsNullOrWhiteSpace(contactKey) || amount <= 0)
        {
            return null;
        }

        _postingSetup.EnsureRequiredAccounts();
        var isSupplier = paymentDetails?.IsSupplierContact ?? false;
        var cashAccount = ResolveCashOrBankAccount(paymentMethod, paymentAccountLabel);
        var reference = string.IsNullOrWhiteSpace(customerName) ? contactKey : $"{contactKey} ({customerName})";

        // Customer opening balance is a receivable that is collected (Dr Cash, Cr A/R).
        // Supplier opening balance is a payable that is settled (Dr A/P, Cr Cash).
        var contraAccount = isSupplier
            ? _chartAccountValidation.ResolvePostingAccount("Accounts Payable", "Liability")
            : _chartAccountValidation.ResolvePostingAccount("Accounts Receivable", "Asset");

        if (paymentDetails is not null && paymentDetails.TotalDeductions > 0)
        {
            return TryCreatePaymentVoucherWithDeductions(
                voucherPrefix: "PAY-OB",
                documentNo: contactKey,
                paymentDate: paymentDate,
                sourceModule: sourceModule,
                isPosted: isPosted,
                receivableAccount: contraAccount.AccountName,
                cashAccount: cashAccount,
                grossAmount: amount,
                netToBank: paymentDetails.NetToBank,
                wht: paymentDetails.Wht,
                advanceTax: paymentDetails.AdvanceTax,
                bankCharges: paymentDetails.BankCharges,
                otherDeduction: paymentDetails.OtherDeduction,
                isSale: !isSupplier);
        }

        var debitAccount = isSupplier ? contraAccount.AccountName : cashAccount;
        var creditAccount = isSupplier ? cashAccount : contraAccount.AccountName;
        var narration = isSupplier
            ? (isPosted
                ? $"Opening balance payment made to {reference}"
                : $"Opening balance payment made to {reference} (awaiting GL post)")
            : (isPosted
                ? $"Opening balance payment received from {reference}"
                : $"Opening balance payment received from {reference} (awaiting GL post)");

        return TryAppendPaymentVoucher(
            voucherPrefix: "PAY-OB",
            documentNo: contactKey,
            paymentDate: paymentDate,
            debitAccount: debitAccount,
            creditAccount: creditAccount,
            amount: amount,
            narration: narration,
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
        bool isPosted = true,
        DocumentPaymentRecord? paymentDetails = null)
    {
        if (string.IsNullOrWhiteSpace(purchaseNo) || amount <= 0)
        {
            return null;
        }

        _postingSetup.EnsureRequiredAccounts();
        var payableAccount = _chartAccountValidation.ResolvePostingAccount("Accounts Payable", "Liability");
        var cashAccount = ResolveCashOrBankAccount(paymentMethod, paymentAccountLabel);

        if (paymentDetails is not null && paymentDetails.TotalDeductions > 0)
        {
            return TryCreatePaymentVoucherWithDeductions(
                voucherPrefix: "PAY-PUR",
                documentNo: purchaseNo,
                paymentDate: paymentDate,
                sourceModule: sourceModule,
                isPosted: isPosted,
                receivableAccount: payableAccount.AccountName,
                cashAccount: cashAccount,
                grossAmount: amount,
                netToBank: paymentDetails.NetToBank,
                wht: paymentDetails.Wht,
                advanceTax: paymentDetails.AdvanceTax,
                bankCharges: paymentDetails.BankCharges,
                otherDeduction: paymentDetails.OtherDeduction,
                isSale: false);
        }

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

    /// <summary>
    /// Cash/bank received from supplier against a purchase return settlement.
    /// Dr Cash/Bank, Cr Accounts Payable.
    /// </summary>
    public string? TryCreatePurchaseReturnRefundVoucher(
        string returnNo,
        string purchaseNo,
        decimal amount,
        DateTime settlementDate,
        string settlementMethod,
        string paymentAccountLabel,
        string sourceModule)
    {
        if (string.IsNullOrWhiteSpace(returnNo) || amount <= 0)
        {
            return null;
        }

        _postingSetup.EnsureRequiredAccounts();
        var payableAccount = _chartAccountValidation.ResolvePostingAccount("Accounts Payable", "Liability");
        var cashAccount = ResolveCashOrBankAccount(settlementMethod, paymentAccountLabel);
        var purchaseSuffix = string.IsNullOrWhiteSpace(purchaseNo) ? string.Empty : $" for purchase {purchaseNo}";

        return TryAppendPaymentVoucher(
            voucherPrefix: "RET-PUR-REF",
            documentNo: returnNo,
            paymentDate: settlementDate,
            debitAccount: cashAccount,
            creditAccount: payableAccount.AccountName,
            amount: amount,
            narration: $"Supplier refund received on purchase return {returnNo}{purchaseSuffix}",
            sourceModule: sourceModule,
            isAutoPosted: true);
    }

    private string? TryCreatePaymentVoucherWithDeductions(
        string voucherPrefix,
        string documentNo,
        DateTime paymentDate,
        string sourceModule,
        bool isPosted,
        string receivableAccount,
        string cashAccount,
        decimal grossAmount,
        decimal netToBank,
        decimal wht,
        decimal advanceTax,
        decimal bankCharges,
        decimal otherDeduction,
        bool isSale)
    {
        var created = new List<string>();
        var narrationBase = isSale
            ? $"Payment received for sales invoice {documentNo}"
            : $"Payment made for purchase {documentNo}";

        if (netToBank > 0)
        {
            var voucher = TryAppendPaymentVoucher(
                voucherPrefix,
                documentNo,
                paymentDate,
                isSale ? cashAccount : receivableAccount,
                isSale ? receivableAccount : cashAccount,
                netToBank,
                $"{narrationBase} (net to bank)",
                sourceModule,
                isPosted,
                suffix: "NET");
            if (!string.IsNullOrWhiteSpace(voucher))
            {
                created.Add(voucher);
            }
        }

        created.AddRange(AppendDeductionVoucher(voucherPrefix, documentNo, paymentDate, sourceModule, isPosted, receivableAccount, wht, "WHT", "Withholding Tax Receivable", isSale));
        created.AddRange(AppendDeductionVoucher(voucherPrefix, documentNo, paymentDate, sourceModule, isPosted, receivableAccount, advanceTax, "ADV-TAX", "Withholding Tax Receivable", isSale));
        created.AddRange(AppendDeductionVoucher(voucherPrefix, documentNo, paymentDate, sourceModule, isPosted, receivableAccount, bankCharges, "BANK-CHG", "Bank Charges", isSale));
        created.AddRange(AppendDeductionVoucher(voucherPrefix, documentNo, paymentDate, sourceModule, isPosted, receivableAccount, otherDeduction, "OTHER", "Bank Charges", isSale));

        if (created.Count == 0)
        {
            return TryAppendPaymentVoucher(
                voucherPrefix,
                documentNo,
                paymentDate,
                isSale ? cashAccount : receivableAccount,
                isSale ? receivableAccount : cashAccount,
                grossAmount,
                narrationBase,
                sourceModule,
                isPosted);
        }

        return string.Join(", ", created);
    }

    private IEnumerable<string> AppendDeductionVoucher(
        string voucherPrefix,
        string documentNo,
        DateTime paymentDate,
        string sourceModule,
        bool isPosted,
        string offsetAccount,
        decimal amount,
        string suffix,
        string deductionAccountName,
        bool isSale)
    {
        if (amount <= 0)
        {
            yield break;
        }

        if (!TryResolveDeductionAccount(deductionAccountName, out var deductionAccount))
        {
            yield break;
        }

        var voucher = TryAppendPaymentVoucher(
            voucherPrefix,
            documentNo,
            paymentDate,
            isSale ? deductionAccount : offsetAccount,
            isSale ? offsetAccount : deductionAccount,
            amount,
            $"{voucherPrefix} deduction ({suffix}) for {documentNo}",
            sourceModule,
            isPosted,
            suffix: suffix);
        if (!string.IsNullOrWhiteSpace(voucher))
        {
            yield return voucher;
        }
    }

    private bool TryResolveDeductionAccount(string accountName, out string resolved)
    {
        resolved = string.Empty;
        try
        {
            var accountType = accountName.Contains("Tax", StringComparison.OrdinalIgnoreCase) ? "Asset" : "Expense";
            resolved = _chartAccountValidation.ResolvePostingAccount(accountName, accountType).AccountName;
            return true;
        }
        catch
        {
            return false;
        }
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
        bool isAutoPosted,
        string suffix = "")
    {
        var journalSchema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        var journalTable = _recordStore.Load(journalSchema);

        if (HasMatchingPaymentVoucher(journalTable, documentNo, voucherPrefix, amount))
        {
            return null;
        }

        var preferred = string.IsNullOrWhiteSpace(suffix)
            ? $"{voucherPrefix}-{documentNo}"
            : $"{voucherPrefix}-{suffix}-{documentNo}";
        var voucherNo = ResolveUniqueVoucherNumber(journalTable, preferred);
        var row = journalTable.NewRow();
        row["voucherNo"] = voucherNo;
        row["voucherDate"] = TransactionDateTimeHelper.ToStorage(paymentDate);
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
