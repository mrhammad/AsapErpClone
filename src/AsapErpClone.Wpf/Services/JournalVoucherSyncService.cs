using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class JournalVoucherSyncService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public JournalVoucherSyncService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public void MarkVouchersPostedForDocument(string sourceDocument)
    {
        if (string.IsNullOrWhiteSpace(sourceDocument))
        {
            return;
        }

        var journalSchema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        var journalTable = _recordStore.Load(journalSchema);
        var changed = false;

        foreach (DataRow row in journalTable.Rows)
        {
            if (!ReportDataHelper.ReadText(row, "sourceDocument")
                    .Equals(sourceDocument, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (journalTable.Columns.Contains("isAutoPosted"))
            {
                row["isAutoPosted"] = "true";
                changed = true;
            }

            var narration = ReportDataHelper.ReadText(row, "narration");
            if (narration.Contains("awaiting GL post", StringComparison.OrdinalIgnoreCase))
            {
                row["narration"] = narration.Replace(
                    "(awaiting GL post)",
                    "(posted)",
                    StringComparison.OrdinalIgnoreCase);
                changed = true;
            }
        }

        if (changed)
        {
            _recordStore.Save(journalSchema, journalTable);
        }
    }

    public int TryPostDraftSalesInvoices(ErpWorkflowService workflowService)
    {
        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var salesTable = _recordStore.Load(salesSchema);
        var posted = 0;

        foreach (DataRow row in salesTable.Rows)
        {
            if (ReportDataHelper.ReadText(row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (ReportDataHelper.ReadDecimal(row, "invoiceTotal") <= 0)
            {
                continue;
            }

            try
            {
                workflowService.Post(salesSchema, salesTable, row);
                MarkVouchersPostedForDocument(ReportDataHelper.ReadText(row, "invoiceNo"));
                posted++;
            }
            catch
            {
                // Leave as draft when posting still cannot complete (e.g. stock/customer constraints).
            }
        }

        if (posted > 0)
        {
            _recordStore.Save(salesSchema, salesTable);
        }

        return posted;
    }

    public int SyncMissingVouchers()
    {
        var journalSchema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        var journalTable = _recordStore.Load(journalSchema);
        var existingVoucherNumbers = journalTable.Rows.Cast<DataRow>()
            .Select(row => ReportDataHelper.ReadText(row, "voucherNo"))
            .Where(voucherNo => !string.IsNullOrWhiteSpace(voucherNo))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var saleDocumentsWithVoucher = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cogsDocumentsWithVoucher = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var purchaseDocumentsWithVoucher = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IndexExistingVouchers(journalTable, saleDocumentsWithVoucher, cogsDocumentsWithVoucher, purchaseDocumentsWithVoucher);

        var added = 0;
        added += SyncSalesDocuments(journalTable, existingVoucherNumbers, saleDocumentsWithVoucher, cogsDocumentsWithVoucher);
        added += SyncPurchaseDocuments(journalTable, existingVoucherNumbers, purchaseDocumentsWithVoucher);
        added += MigrateLegacyAccountingFile(journalTable, existingVoucherNumbers);

        if (added > 0)
        {
            _recordStore.Save(journalSchema, journalTable);
        }

        return added;
    }

    public int SyncPaymentVouchers(ChartOfAccountValidationService chartAccountValidation)
    {
        var paymentJournal = new PaymentJournalService(_recordStore, _schemaCatalog, chartAccountValidation);
        var added = 0;
        added += SyncSalePaymentDocuments(paymentJournal);
        added += SyncPurchasePaymentDocuments(paymentJournal);
        return added;
    }

    public int SyncReturnVouchers(ChartOfAccountValidationService chartAccountValidation)
    {
        var journalSchema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        var journalTable = _recordStore.Load(journalSchema);
        var existingVoucherNumbers = journalTable.Rows.Cast<DataRow>()
            .Select(row => ReportDataHelper.ReadText(row, "voucherNo"))
            .Where(voucherNo => !string.IsNullOrWhiteSpace(voucherNo))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var added = 0;
        added += SyncSalesReturnDocuments(journalTable, existingVoucherNumbers, chartAccountValidation);
        added += SyncPurchaseReturnDocuments(journalTable, existingVoucherNumbers, chartAccountValidation);

        if (added > 0)
        {
            _recordStore.Save(journalSchema, journalTable);
        }

        return added;
    }

    private int SyncSalePaymentDocuments(PaymentJournalService paymentJournal)
    {
        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var salesTable = _recordStore.Load(salesSchema);
        var added = 0;

        foreach (DataRow row in salesTable.Rows)
        {
            var invoiceNo = ReportDataHelper.ReadText(row, "invoiceNo");
            var paymentAmount = ReportDataHelper.ReadDecimal(row, "paymentAmount");
            if (string.IsNullOrWhiteSpace(invoiceNo) || paymentAmount <= 0)
            {
                continue;
            }

            var paymentDate = ReportDataHelper.ReadDate(row, "paymentDate")
                ?? ReportDataHelper.ReadDate(row, "invoiceDate")
                ?? DateTime.Today;
            var isPosted = ReportDataHelper.ReadText(row, "postingStatus")
                .Equals("Posted", StringComparison.OrdinalIgnoreCase);

            try
            {
                if (paymentJournal.TryCreateSalePaymentVoucher(
                        invoiceNo,
                        paymentAmount,
                        paymentDate,
                        ReportDataHelper.ReadText(row, "paymentMethod"),
                        ReportDataHelper.ReadText(row, "paymentAccount"),
                        salesSchema.Id,
                        isPosted: isPosted) is not null)
                {
                    added++;
                }
            }
            catch (InvalidOperationException)
            {
                // Skip invoices whose payment accounts are not configured yet.
            }
        }

        return added;
    }

    private int SyncPurchasePaymentDocuments(PaymentJournalService paymentJournal)
    {
        var purchaseSchema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var purchaseTable = _recordStore.Load(purchaseSchema);
        var added = 0;

        foreach (DataRow row in purchaseTable.Rows)
        {
            var purchaseNo = ReportDataHelper.ReadText(row, "purchaseNo");
            var paymentAmount = ReportDataHelper.ReadDecimal(row, "paymentAmount");
            if (string.IsNullOrWhiteSpace(purchaseNo) || paymentAmount <= 0)
            {
                continue;
            }

            var paymentDate = ReportDataHelper.ReadDate(row, "paymentDate")
                ?? ReportDataHelper.ReadDate(row, "purchaseDate")
                ?? DateTime.Today;
            var isPosted = ReportDataHelper.ReadText(row, "postingStatus")
                .Equals("Posted", StringComparison.OrdinalIgnoreCase);

            try
            {
                if (paymentJournal.TryCreatePurchasePaymentVoucher(
                        purchaseNo,
                        paymentAmount,
                        paymentDate,
                        ReportDataHelper.ReadText(row, "paymentMethod"),
                        ReportDataHelper.ReadText(row, "paymentAccount"),
                        purchaseSchema.Id,
                        isPosted: isPosted) is not null)
                {
                    added++;
                }
            }
            catch (InvalidOperationException)
            {
                // Skip purchases whose payment accounts are not configured yet.
            }
        }

        return added;
    }

    private int SyncSalesReturnDocuments(
        DataTable journalTable,
        ISet<string> existingVoucherNumbers,
        ChartOfAccountValidationService chartAccountValidation)
    {
        var returnsSchema = _schemaCatalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        var returnsTable = _recordStore.Load(returnsSchema);
        var added = 0;

        foreach (DataRow row in returnsTable.Rows)
        {
            var returnNo = ReportDataHelper.ReadText(row, "returnNo");
            var returnAmount = ReportDataHelper.ReadDecimal(row, "returnAmount");
            if (string.IsNullOrWhiteSpace(returnNo) || returnAmount <= 0)
            {
                continue;
            }

            var returnDate = ReportDataHelper.ReadDate(row, "returnDate") ?? DateTime.Today;
            var invoiceNo = ReportDataHelper.ReadText(row, "invoiceNo", returnNo);
            if (DocumentHasReturnVoucher(journalTable, returnNo, "RET-SAL"))
            {
                continue;
            }

            var revenueAccount = chartAccountValidation.ResolvePostingAccount("Sales Revenue", "Revenue");
            var receivableAccount = chartAccountValidation.ResolvePostingAccount("Accounts Receivable", "Asset");

            var voucherNo = ResolveUniqueVoucherNumber(existingVoucherNumbers, $"RET-SAL-{returnNo}", $"RET-SAL-{returnNo}");
            AddVoucherRow(
                journalTable,
                voucherNo,
                returnDate,
                returnNo,
                revenueAccount.AccountName,
                receivableAccount.AccountName,
                returnAmount,
                $"Sales return {returnNo} for invoice {invoiceNo}",
                returnsSchema.Id,
                returnNo,
                isAutoPosted: true);
            added++;

            var costAmount = ResolveSalesReturnCostAmount(returnNo, invoiceNo);
            if (costAmount > 0 && !DocumentHasReturnVoucher(journalTable, returnNo, "RET-COGS"))
            {
                var inventoryAccount = chartAccountValidation.ResolvePostingAccount("Inventory", "Asset");
                var cogsAccount = chartAccountValidation.ResolvePostingAccount("Cost of Goods Sold", "Expense");
                var cogsVoucherNo = ResolveUniqueVoucherNumber(existingVoucherNumbers, $"RET-COGS-{returnNo}", $"RET-COGS-{returnNo}");
                AddVoucherRow(
                    journalTable,
                    cogsVoucherNo,
                    returnDate,
                    returnNo,
                    inventoryAccount.AccountName,
                    cogsAccount.AccountName,
                    costAmount,
                    $"COGS reversal for sales return {returnNo}",
                    returnsSchema.Id,
                    returnNo,
                    isAutoPosted: true);
                added++;
            }
        }

        return added;
    }

    private decimal ResolveSalesReturnCostAmount(string returnNo, string invoiceNo)
    {
        var lineStore = new DocumentLineStore("AsapErpClone");
        var lines = lineStore.Load("sales-return-lines.json", returnNo);
        if (lines.Count == 0)
        {
            return 0;
        }

        return ReturnPostingService.CalculateReturnCost(lines);
    }

    private int SyncPurchaseReturnDocuments(
        DataTable journalTable,
        ISet<string> existingVoucherNumbers,
        ChartOfAccountValidationService chartAccountValidation)
    {
        var returnsSchema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        var returnsTable = _recordStore.Load(returnsSchema);
        var added = 0;

        foreach (DataRow row in returnsTable.Rows)
        {
            var returnNo = ReportDataHelper.ReadText(row, "returnNo");
            var returnAmount = ReportDataHelper.ReadDecimal(row, "returnAmount");
            if (string.IsNullOrWhiteSpace(returnNo) || returnAmount <= 0)
            {
                continue;
            }

            if (DocumentHasReturnVoucher(journalTable, returnNo, "RET-PUR"))
            {
                continue;
            }

            var returnDate = ReportDataHelper.ReadDate(row, "returnDate") ?? DateTime.Today;
            var payableAccount = chartAccountValidation.ResolvePostingAccount("Accounts Payable", "Liability");
            var inventoryAccount = chartAccountValidation.ResolvePostingAccount("Inventory", "Asset");

            var voucherNo = ResolveUniqueVoucherNumber(existingVoucherNumbers, $"RET-PUR-{returnNo}", $"RET-PUR-{returnNo}");
            AddVoucherRow(
                journalTable,
                voucherNo,
                returnDate,
                returnNo,
                payableAccount.AccountName,
                inventoryAccount.AccountName,
                returnAmount,
                $"Purchase return {returnNo}",
                returnsSchema.Id,
                returnNo,
                isAutoPosted: true);
            added++;
        }

        return added;
    }

    private static bool DocumentHasReturnVoucher(DataTable journalTable, string documentNo, string prefix)
    {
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

    private static void IndexExistingVouchers(
        DataTable journalTable,
        ISet<string> saleDocumentsWithVoucher,
        ISet<string> cogsDocumentsWithVoucher,
        ISet<string> purchaseDocumentsWithVoucher)
    {
        foreach (DataRow row in journalTable.Rows)
        {
            var voucherNo = ReportDataHelper.ReadText(row, "voucherNo");
            var sourceDocument = ReportDataHelper.ReadText(row, "sourceDocument");
            var narration = ReportDataHelper.ReadText(row, "narration");
            if (string.IsNullOrWhiteSpace(sourceDocument))
            {
                continue;
            }

            if (voucherNo.StartsWith("PAY-", StringComparison.OrdinalIgnoreCase) ||
                voucherNo.StartsWith("RET-", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (voucherNo.Contains("COGS", StringComparison.OrdinalIgnoreCase) ||
                narration.Contains("COGS", StringComparison.OrdinalIgnoreCase))
            {
                cogsDocumentsWithVoucher.Add(sourceDocument);
                continue;
            }

            if (narration.Contains("purchase", StringComparison.OrdinalIgnoreCase) ||
                voucherNo.Contains("PUR", StringComparison.OrdinalIgnoreCase))
            {
                purchaseDocumentsWithVoucher.Add(sourceDocument);
                continue;
            }

            if (narration.Contains("sales invoice", StringComparison.OrdinalIgnoreCase) ||
                voucherNo.Contains("SAL", StringComparison.OrdinalIgnoreCase))
            {
                saleDocumentsWithVoucher.Add(sourceDocument);
            }
        }
    }

    private int SyncSalesDocuments(
        DataTable journalTable,
        ISet<string> existingVoucherNumbers,
        ISet<string> saleDocumentsWithVoucher,
        ISet<string> cogsDocumentsWithVoucher)
    {
        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var salesTable = _recordStore.Load(salesSchema);
        var added = 0;

        foreach (DataRow row in salesTable.Rows)
        {
            var invoiceNo = ReportDataHelper.ReadText(row, "invoiceNo");
            if (string.IsNullOrWhiteSpace(invoiceNo))
            {
                continue;
            }

            var total = ReportDataHelper.ReadDecimal(row, "invoiceTotal");
            if (total <= 0)
            {
                continue;
            }

            var invoiceDate = ReportDataHelper.ReadDate(row, "invoiceDate") ?? DateTime.Today;
            var isPosted = ReportDataHelper.ReadText(row, "postingStatus")
                .Equals("Posted", StringComparison.OrdinalIgnoreCase);
            var journalReference = ReportDataHelper.ReadText(row, "journalReference");

            if (!saleDocumentsWithVoucher.Contains(invoiceNo))
            {
                var voucherNo = ResolveUniqueVoucherNumber(
                    existingVoucherNumbers,
                    !string.IsNullOrWhiteSpace(journalReference) ? journalReference : $"AUTO-SAL-{invoiceNo}",
                    $"SAL-{invoiceNo}");

                AddVoucherRow(
                    journalTable,
                    voucherNo,
                    invoiceDate,
                    invoiceNo,
                    "Accounts Receivable",
                    "Sales Revenue",
                    total,
                    isPosted
                        ? $"Auto-posted sales invoice {invoiceNo}"
                        : $"Sales invoice {invoiceNo} (awaiting GL post)",
                    "sales-list",
                    invoiceNo,
                    isAutoPosted: isPosted);
                saleDocumentsWithVoucher.Add(invoiceNo);
                added++;
            }

            var costAmount = ReportDataHelper.ReadDecimal(row, "costAmount");
            if (costAmount > 0 && !cogsDocumentsWithVoucher.Contains(invoiceNo))
            {
                var cogsVoucherNo = ResolveUniqueVoucherNumber(
                    existingVoucherNumbers,
                    $"AUTO-COGS-{invoiceNo}",
                    $"COGS-{invoiceNo}");

                AddVoucherRow(
                    journalTable,
                    cogsVoucherNo,
                    invoiceDate,
                    invoiceNo,
                    "Cost of Goods Sold",
                    "Inventory",
                    costAmount,
                    $"COGS entry for sales invoice {invoiceNo}",
                    "sales-list",
                    invoiceNo,
                    isAutoPosted: isPosted);
                cogsDocumentsWithVoucher.Add(invoiceNo);
                added++;
            }
        }

        return added;
    }

    private int SyncPurchaseDocuments(
        DataTable journalTable,
        ISet<string> existingVoucherNumbers,
        ISet<string> purchaseDocumentsWithVoucher)
    {
        var purchaseSchema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var purchaseTable = _recordStore.Load(purchaseSchema);
        var added = 0;

        foreach (DataRow row in purchaseTable.Rows)
        {
            var purchaseNo = ReportDataHelper.ReadText(row, "purchaseNo");
            if (string.IsNullOrWhiteSpace(purchaseNo))
            {
                continue;
            }

            var total = ReportDataHelper.ReadDecimal(row, "grandTotal");
            if (total <= 0)
            {
                continue;
            }

            if (purchaseDocumentsWithVoucher.Contains(purchaseNo))
            {
                continue;
            }

            var purchaseDate = ReportDataHelper.ReadDate(row, "purchaseDate") ?? DateTime.Today;
            var isPosted = ReportDataHelper.ReadText(row, "postingStatus")
                .Equals("Posted", StringComparison.OrdinalIgnoreCase);
            var journalReference = ReportDataHelper.ReadText(row, "journalReference");

            var voucherNo = ResolveUniqueVoucherNumber(
                existingVoucherNumbers,
                !string.IsNullOrWhiteSpace(journalReference) ? journalReference : $"AUTO-PUR-{purchaseNo}",
                $"PUR-{purchaseNo}");

            AddVoucherRow(
                journalTable,
                voucherNo,
                purchaseDate,
                purchaseNo,
                "Inventory",
                "Accounts Payable",
                total,
                isPosted
                    ? $"Auto-posted purchase {purchaseNo}"
                    : $"Purchase {purchaseNo} (awaiting GL post)",
                "purchases-list",
                purchaseNo,
                isAutoPosted: isPosted);
            purchaseDocumentsWithVoucher.Add(purchaseNo);
            added++;
        }

        return added;
    }

    private static string ResolveUniqueVoucherNumber(
        ISet<string> existingVoucherNumbers,
        string preferred,
        string fallback)
    {
        if (existingVoucherNumbers.Add(preferred))
        {
            return preferred;
        }

        if (existingVoucherNumbers.Add(fallback))
        {
            return fallback;
        }

        var unique = $"{fallback}-{DateTime.Now:HHmmss}";
        existingVoucherNumbers.Add(unique);
        return unique;
    }

    private int MigrateLegacyAccountingFile(DataTable journalTable, ISet<string> existingVoucherNumbers)
    {
        var legacyPath = Path.Combine(
            Path.GetDirectoryName(_recordStore.ResolveDataPath(
                _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers")))!,
            "accounting.json");

        if (!File.Exists(legacyPath))
        {
            return 0;
        }

        var legacySchema = new ModuleSchema
        {
            Id = "legacy-accounting",
            Title = "Legacy Accounting",
            StorageFile = "accounting.json",
            Fields =
            [
                new FieldSchema { Key = "referenceNo", Label = "Reference No" },
                new FieldSchema { Key = "date", Label = "Date" },
                new FieldSchema { Key = "debitAccount", Label = "Debit Account" },
                new FieldSchema { Key = "creditAccount", Label = "Credit Account" },
                new FieldSchema { Key = "amount", Label = "Amount" },
                new FieldSchema { Key = "narration", Label = "Narration" }
            ]
        };

        var legacyTable = _recordStore.Load(legacySchema);
        var added = 0;

        foreach (DataRow row in legacyTable.Rows)
        {
            var voucherNo = ReportDataHelper.ReadText(row, "referenceNo");
            if (string.IsNullOrWhiteSpace(voucherNo) || !existingVoucherNumbers.Add(voucherNo))
            {
                continue;
            }

            var voucherDate = ReportDataHelper.ReadDate(row, "date") ?? DateTime.Today;
            AddVoucherRow(
                journalTable,
                voucherNo,
                voucherDate,
                voucherNo,
                ReportDataHelper.ReadText(row, "debitAccount"),
                ReportDataHelper.ReadText(row, "creditAccount"),
                ReportDataHelper.ReadDecimal(row, "amount"),
                ReportDataHelper.ReadText(row, "narration"),
                string.Empty,
                voucherNo,
                isAutoPosted: false);
            added++;
        }

        return added;
    }

    private static void AddVoucherRow(
        DataTable journalTable,
        string voucherNo,
        DateTime voucherDate,
        string reference,
        string debitAccount,
        string creditAccount,
        decimal amount,
        string narration,
        string sourceModule,
        string sourceDocument,
        bool isAutoPosted)
    {
        var row = journalTable.NewRow();
        row["voucherNo"] = voucherNo;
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
            row["isAutoPosted"] = isAutoPosted ? "true" : "false";
        }

        journalTable.Rows.Add(row);
    }
}
