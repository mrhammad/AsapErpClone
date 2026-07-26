using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class PaymentAccountLedgerService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly DocumentPaymentStore _paymentStore;

    public PaymentAccountLedgerService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _paymentStore = new DocumentPaymentStore();
    }

    public PaymentAccountLedgerResult Build(IDictionary<string, string> accountValues)
    {
        var accountName = ReadValue(accountValues, "accountName");
        var opening = ParseDecimal(ReadValue(accountValues, "openingBalance", "0"));

        var rawEntries = new List<LedgerEntry>();
        if (opening != 0)
        {
            rawEntries.Add(new LedgerEntry(
                DateTime.Today.AddYears(-10),
                "OPENING",
                "Opening balance",
                opening < 0 ? Math.Abs(opening) : 0,
                opening > 0 ? opening : 0,
                true));
        }

        var coveredDocuments = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var payment in _paymentStore.LoadAll())
        {
            if (!AccountMatches(payment.PaymentAccount, accountName))
            {
                continue;
            }

            coveredDocuments.Add($"{payment.DocumentType}|{payment.DocumentNo}");
            rawEntries.Add(MapDocumentPayment(payment));
        }

        rawEntries.AddRange(BuildLegacySalePayments(accountName, coveredDocuments));
        rawEntries.AddRange(BuildLegacyPurchasePayments(accountName, coveredDocuments));
        rawEntries.AddRange(BuildSaleReturnRefunds(accountName));
        rawEntries.AddRange(BuildPurchaseReturnRefunds(accountName));

        var sorted = rawEntries
            .OrderBy(entry => entry.OccurredAt)
            .ToList();

        return BuildResult(accountName, opening, sorted);
    }

    public bool SyncStoredBalances(ModuleSchema schema, DataTable table)
    {
        if (!table.Columns.Contains("balance"))
        {
            return false;
        }

        var changed = false;
        foreach (DataRow row in table.Rows)
        {
            var values = schema.Fields.ToDictionary(
                field => field.Key,
                field => ReadText(row, field.Key),
                StringComparer.OrdinalIgnoreCase);
            var computed = Build(values).CurrentBalance;
            var formatted = computed.ToString("0.00", CultureInfo.InvariantCulture);
            if (!AmountsEqual(ReadText(row, "balance"), computed))
            {
                row["balance"] = formatted;
                changed = true;
            }
        }

        return changed;
    }

    private IEnumerable<LedgerEntry> BuildLegacySalePayments(string accountName, HashSet<string> coveredDocuments)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var table = _recordStore.Load(schema);

        foreach (DataRow row in table.Rows)
        {
            if (!AccountMatches(ReadText(row, "paymentAccount"), accountName))
            {
                continue;
            }

            var invoiceNo = ReadText(row, "invoiceNo");
            if (string.IsNullOrWhiteSpace(invoiceNo))
            {
                continue;
            }

            var key = $"{DocumentPaymentStore.SaleDocumentType}|{invoiceNo}";
            if (coveredDocuments.Contains(key))
            {
                continue;
            }

            var amount = ReadDecimal(row, "paymentAmount");
            if (amount <= 0)
            {
                continue;
            }

            var customer = ReadText(row, "customer");
            var method = ReadText(row, "paymentMethod");
            var reference = ReadText(row, "paymentReferenceNo");
            var chequeSuffix = method.Contains("cheque", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(reference)
                ? $" via Cheque #{reference}"
                : string.IsNullOrWhiteSpace(method) ? string.Empty : $" via {method}";

            yield return new LedgerEntry(
                ResolveDateTime(row, "paymentDate", ResolveDateTime(row, "invoiceDate")),
                "RECEIPT",
                $"Payment received for Invoice: {invoiceNo} from {customer}{chequeSuffix}",
                0,
                amount,
                true);
        }
    }

    private IEnumerable<LedgerEntry> BuildLegacyPurchasePayments(string accountName, HashSet<string> coveredDocuments)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var table = _recordStore.Load(schema);

        foreach (DataRow row in table.Rows)
        {
            if (!AccountMatches(ReadText(row, "paymentAccount"), accountName))
            {
                continue;
            }

            var purchaseNo = ReadText(row, "purchaseNo");
            if (string.IsNullOrWhiteSpace(purchaseNo))
            {
                continue;
            }

            var key = $"{DocumentPaymentStore.PurchaseDocumentType}|{purchaseNo}";
            if (coveredDocuments.Contains(key))
            {
                continue;
            }

            var amount = ReadDecimal(row, "paymentAmount");
            if (amount <= 0)
            {
                continue;
            }

            var supplier = ReadText(row, "supplier");
            var method = ReadText(row, "paymentMethod");
            var reference = ReadText(row, "paymentReferenceNo");
            var chequeSuffix = method.Contains("cheque", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(reference)
                ? $" via Cheque #{reference}"
                : string.IsNullOrWhiteSpace(method) ? string.Empty : $" via {method}";

            yield return new LedgerEntry(
                ResolveDateTime(row, "paymentDate", ResolveDateTime(row, "purchaseDate")),
                "PAYMENT",
                $"Payment made for Purchase: {purchaseNo} to {supplier}{chequeSuffix}",
                amount,
                0,
                true);
        }
    }

    private IEnumerable<LedgerEntry> BuildSaleReturnRefunds(string accountName)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        var table = _recordStore.Load(schema);

        foreach (DataRow row in table.Rows)
        {
            if (!AccountMatches(ReadText(row, "paymentAccount"), accountName))
            {
                continue;
            }

            var amount = ReadDecimal(row, "refundAmount");
            if (amount <= 0)
            {
                amount = ReadDecimal(row, "returnAmount");
            }

            if (amount <= 0)
            {
                continue;
            }

            var returnNo = ReadText(row, "returnNo");
            var customer = ReadText(row, "customer");
            yield return new LedgerEntry(
                ResolveDateTime(row, "returnDate"),
                "REFUND",
                $"Cash refund for Sale Return: {returnNo} to {customer}",
                amount,
                0,
                true);
        }
    }

    private IEnumerable<LedgerEntry> BuildPurchaseReturnRefunds(string accountName)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        var table = _recordStore.Load(schema);

        foreach (DataRow row in table.Rows)
        {
            if (!AccountMatches(ReadText(row, "settlementAccount"), accountName))
            {
                continue;
            }

            var amount = ReadDecimal(row, "settledAmount");
            if (amount <= 0)
            {
                continue;
            }

            var returnNo = ReadText(row, "returnNo");
            var supplier = ReadText(row, "supplier");
            var purchaseNo = ReadText(row, "referenceBill");
            var purchaseSuffix = string.IsNullOrWhiteSpace(purchaseNo) ? string.Empty : $" against {purchaseNo}";
            yield return new LedgerEntry(
                ResolveDateTime(row, "lastSettlementDate", ResolveDateTime(row, "returnDate")),
                "RECEIPT",
                $"Supplier refund for Purchase Return: {returnNo} from {supplier}{purchaseSuffix}",
                0,
                amount,
                true);
        }
    }

    private static LedgerEntry MapDocumentPayment(DocumentPaymentRecord payment, DateTime? documentFallback = null)
    {
        var fallback = documentFallback ?? payment.PaymentDate;
        var occurredAt = TransactionDateTimeHelper.ResolveDocumentPaymentLedgerDate(payment, fallback);
        var approved = payment.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase);
        var affectsBalance = approved;
        var isSupplierOpening = payment.DocumentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase) &&
                                payment.IsSupplierContact;
        var isReceipt = !isSupplierOpening &&
                        (payment.DocumentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase) ||
                         payment.DocumentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase));
        var type = approved
            ? isReceipt
                ? "RECEIPT"
                : "PAYMENT"
            : "PENDING";

        var description = BuildPaymentDescription(payment);
        if (isReceipt)
        {
            return new LedgerEntry(
                occurredAt,
                type,
                description,
                0,
                approved ? payment.Amount : 0,
                affectsBalance);
        }

        return new LedgerEntry(
            occurredAt,
            type,
            description,
            approved ? payment.Amount : 0,
            0,
            affectsBalance);
    }

    private static string BuildPaymentDescription(DocumentPaymentRecord payment)
    {
        var statusSuffix = payment.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : $" [{payment.Status} · Rs. {payment.Amount:0.00}]";

        if (payment.DocumentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            var cheque = payment.IsCheque && !string.IsNullOrWhiteSpace(payment.ChequeNumber)
                ? $" via Cheque #{payment.ChequeNumber}"
                : $" via {payment.PaymentMethod}";
            return $"Payment received for Invoice: {payment.DocumentNo} from {payment.PartyName}{cheque}{statusSuffix}";
        }

        if (payment.DocumentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            var cheque = payment.IsCheque && !string.IsNullOrWhiteSpace(payment.ChequeNumber)
                ? $" via Cheque #{payment.ChequeNumber}"
                : $" via {payment.PaymentMethod}";
            return payment.IsSupplierContact
                ? $"Opening balance payment to {payment.PartyName}{cheque}{statusSuffix}"
                : $"Opening balance payment from {payment.PartyName}{cheque}{statusSuffix}";
        }

        var purchaseCheque = payment.IsCheque && !string.IsNullOrWhiteSpace(payment.ChequeNumber)
            ? $" via Cheque #{payment.ChequeNumber}"
            : $" via {payment.PaymentMethod}";
        return $"Payment made for Purchase: {payment.DocumentNo} to {payment.PartyName}{purchaseCheque}{statusSuffix}";
    }

    private static PaymentAccountLedgerResult BuildResult(
        string accountName,
        decimal opening,
        IReadOnlyList<LedgerEntry> entries)
    {
        var lines = new List<PaymentAccountLedgerLine>();
        var running = 0m;

        foreach (var entry in entries)
        {
            if (entry.AffectsBalance)
            {
                running += entry.Credit - entry.Debit;
            }

            lines.Add(new PaymentAccountLedgerLine
            {
                OccurredAt = entry.OccurredAt,
                DateDisplay = TransactionDateTimeHelper.FormatDisplay(entry.OccurredAt),
                Type = entry.Type,
                Description = entry.Description,
                Debit = entry.Debit,
                Credit = entry.Credit,
                Balance = running,
                AffectsBalance = entry.AffectsBalance
            });
        }

        return new PaymentAccountLedgerResult
        {
            AccountName = accountName,
            OpeningBalance = opening,
            CurrentBalance = running,
            Lines = lines
        };
    }

    private static bool AccountMatches(string? storedAccount, string accountName)
    {
        if (string.IsNullOrWhiteSpace(storedAccount) || string.IsNullOrWhiteSpace(accountName))
        {
            return false;
        }

        return PaymentAccountLookupService.ExtractAccountName(storedAccount)
            .Equals(accountName, StringComparison.OrdinalIgnoreCase);
    }

    private static string ReadValue(IDictionary<string, string> values, string key, string fallback = "") =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;

    private static string ReadText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }

    private static decimal ReadDecimal(DataRow row, string column) => ParseDecimal(ReadText(row, column));

    private static decimal ParseDecimal(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var normalized = text.Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;
    }

    private static bool AmountsEqual(string? storedAmount, decimal computedAmount) =>
        ParseDecimal(storedAmount) == computedAmount;

    private static DateTime ResolveDateTime(DataRow row, string primaryColumn, DateTime? fallback = null)
    {
        if (primaryColumn.Equals("paymentDate", StringComparison.OrdinalIgnoreCase))
        {
            var documentColumn = row.Table.Columns.Contains("invoiceDate") ? "invoiceDate" : "purchaseDate";
            var documentAt = TransactionDateTimeHelper.ResolveLedgerDateTime(row, documentColumn, fallback);
            return TransactionDateTimeHelper.ResolvePaymentDateTime(row, "paymentDate", documentAt);
        }

        return TransactionDateTimeHelper.ResolveLedgerDateTime(row, primaryColumn, fallback);
    }

    private sealed record LedgerEntry(
        DateTime OccurredAt,
        string Type,
        string Description,
        decimal Debit,
        decimal Credit,
        bool AffectsBalance);
}
