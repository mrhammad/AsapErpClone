using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Posts sales/purchase return GL entries immediately when a return is saved.
/// </summary>
public sealed class ReturnPostingService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ChartOfAccountValidationService _chartAccountValidation;
    private readonly ChartOfAccountPostingSetupService _postingSetup;

    public ReturnPostingService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _chartAccountValidation = new ChartOfAccountValidationService(recordStore, schemaCatalog);
        _postingSetup = new ChartOfAccountPostingSetupService(recordStore, schemaCatalog);
    }

    public ReturnPostingResult PostSalesReturn(
        string returnNo,
        DateTime returnDate,
        string invoiceNo,
        decimal returnAmount,
        decimal costAmount)
    {
        if (string.IsNullOrWhiteSpace(returnNo) || returnAmount <= 0)
        {
            return ReturnPostingResult.Skipped;
        }

        _postingSetup.EnsureRequiredAccounts();
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        var created = new List<string>();

        if (!HasReturnVoucher(returnNo, "RET-SAL"))
        {
            var revenueAccount = _chartAccountValidation.ResolvePostingAccount("Sales Revenue", "Revenue");
            var receivableAccount = _chartAccountValidation.ResolvePostingAccount("Accounts Receivable", "Asset");
            created.Add(AppendVoucher(
                $"RET-SAL-{returnNo}",
                returnDate,
                returnNo,
                revenueAccount.AccountName,
                receivableAccount.AccountName,
                returnAmount,
                $"Sales return {returnNo} for invoice {invoiceNo}",
                schema.Id,
                returnNo));
        }

        if (costAmount > 0 && !HasReturnVoucher(returnNo, "RET-COGS"))
        {
            var inventoryAccount = _chartAccountValidation.ResolvePostingAccount("Inventory", "Asset");
            var cogsAccount = _chartAccountValidation.ResolvePostingAccount("Cost of Goods Sold", "Expense");
            created.Add(AppendVoucher(
                $"RET-COGS-{returnNo}",
                returnDate,
                returnNo,
                inventoryAccount.AccountName,
                cogsAccount.AccountName,
                costAmount,
                $"COGS reversal for sales return {returnNo}",
                schema.Id,
                returnNo));
        }

        return created.Count == 0
            ? ReturnPostingResult.Skipped
            : new ReturnPostingResult(true, created);
    }

    public ReturnPostingResult PostPurchaseReturn(string returnNo, DateTime returnDate, decimal returnAmount)
    {
        if (string.IsNullOrWhiteSpace(returnNo) || returnAmount <= 0)
        {
            return ReturnPostingResult.Skipped;
        }

        if (HasReturnVoucher(returnNo, "RET-PUR"))
        {
            return ReturnPostingResult.Skipped;
        }

        _postingSetup.EnsureRequiredAccounts();
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        var payableAccount = _chartAccountValidation.ResolvePostingAccount("Accounts Payable", "Liability");
        var inventoryAccount = _chartAccountValidation.ResolvePostingAccount("Inventory", "Asset");
        var voucherNo = AppendVoucher(
            $"RET-PUR-{returnNo}",
            returnDate,
            returnNo,
            payableAccount.AccountName,
            inventoryAccount.AccountName,
            returnAmount,
            $"Purchase return {returnNo}",
            schema.Id,
            returnNo);

        return new ReturnPostingResult(true, [voucherNo]);
    }

    public static decimal CalculateReturnCost(IEnumerable<DocumentLine> lines) =>
        lines.Sum(line => line.Quantity * (line.UnitCost > 0 ? line.UnitCost : line.UnitPrice));

    private bool HasReturnVoucher(string documentNo, string prefix)
    {
        var journalSchema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        var journalTable = _recordStore.Load(journalSchema);
        foreach (DataRow row in journalTable.Rows)
        {
            var voucherNo = ReportDataHelper.ReadText(row, "voucherNo");
            var sourceDocument = ReportDataHelper.ReadText(row, "sourceDocument");
            if (sourceDocument.Equals(documentNo, StringComparison.OrdinalIgnoreCase) &&
                voucherNo.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private string AppendVoucher(
        string voucherNo,
        DateTime voucherDate,
        string reference,
        string debitAccount,
        string creditAccount,
        decimal amount,
        string narration,
        string sourceModule,
        string sourceDocument)
    {
        var journalSchema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        var journalTable = _recordStore.Load(journalSchema);
        var resolvedVoucherNo = ResolveUniqueVoucherNumber(journalTable, voucherNo);
        var row = journalTable.NewRow();
        row["voucherNo"] = resolvedVoucherNo;
        row["voucherDate"] = TransactionDateTimeHelper.ToStorage(voucherDate);
        row["reference"] = reference;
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
            row["sourceDocument"] = sourceDocument;
        }

        if (journalTable.Columns.Contains("isAutoPosted"))
        {
            row["isAutoPosted"] = "true";
        }

        journalTable.Rows.Add(row);
        _recordStore.Save(journalSchema, journalTable);
        return resolvedVoucherNo;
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

public sealed record ReturnPostingResult(bool Posted, IReadOnlyList<string> VoucherNumbers)
{
    public static ReturnPostingResult Skipped { get; } = new(false, []);
}
