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

    public int SyncMissingVouchers()
    {
        var journalSchema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        var journalTable = _recordStore.Load(journalSchema);
        var existingVoucherNumbers = journalTable.Rows.Cast<DataRow>()
            .Select(row => ReportDataHelper.ReadText(row, "voucherNo"))
            .Where(voucherNo => !string.IsNullOrWhiteSpace(voucherNo))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var added = 0;
        added += SyncPostedSales(journalTable, existingVoucherNumbers);
        added += SyncPostedPurchases(journalTable, existingVoucherNumbers);
        added += MigrateLegacyAccountingFile(journalTable, existingVoucherNumbers);

        if (added > 0)
        {
            _recordStore.Save(journalSchema, journalTable);
        }

        return added;
    }

    private int SyncPostedSales(DataTable journalTable, ISet<string> existingVoucherNumbers)
    {
        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var salesTable = _recordStore.Load(salesSchema);
        var added = 0;

        foreach (DataRow row in salesTable.Rows)
        {
            if (!ReportDataHelper.ReadText(row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var journalReference = ReportDataHelper.ReadText(row, "journalReference");
            if (string.IsNullOrWhiteSpace(journalReference))
            {
                continue;
            }

            if (!existingVoucherNumbers.Add(journalReference))
            {
                continue;
            }

            var invoiceNo = ReportDataHelper.ReadText(row, "invoiceNo");
            var total = ReportDataHelper.ReadDecimal(row, "invoiceTotal");
            var invoiceDate = ReportDataHelper.ReadDate(row, "invoiceDate") ?? DateTime.Today;

            AddVoucherRow(
                journalTable,
                journalReference,
                invoiceDate,
                invoiceNo,
                "Accounts Receivable",
                "Sales Revenue",
                total,
                $"Auto-posted sales invoice {invoiceNo}",
                "sales-list",
                invoiceNo,
                isAutoPosted: true);
            added++;
        }

        return added;
    }

    private int SyncPostedPurchases(DataTable journalTable, ISet<string> existingVoucherNumbers)
    {
        var purchaseSchema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var purchaseTable = _recordStore.Load(purchaseSchema);
        var added = 0;

        foreach (DataRow row in purchaseTable.Rows)
        {
            if (!ReportDataHelper.ReadText(row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var journalReference = ReportDataHelper.ReadText(row, "journalReference");
            if (string.IsNullOrWhiteSpace(journalReference))
            {
                continue;
            }

            if (!existingVoucherNumbers.Add(journalReference))
            {
                continue;
            }

            var purchaseNo = ReportDataHelper.ReadText(row, "purchaseNo");
            var total = ReportDataHelper.ReadDecimal(row, "grandTotal");
            var purchaseDate = ReportDataHelper.ReadDate(row, "purchaseDate") ?? DateTime.Today;

            AddVoucherRow(
                journalTable,
                journalReference,
                purchaseDate,
                purchaseNo,
                "Inventory",
                "Accounts Payable",
                total,
                $"Auto-posted purchase {purchaseNo}",
                "purchases-list",
                purchaseNo,
                isAutoPosted: true);
            added++;
        }

        return added;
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
        row["voucherDate"] = voucherDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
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
