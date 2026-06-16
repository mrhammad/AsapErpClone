using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class PaymentSupervisionService
{
    private readonly DocumentPaymentStore _paymentStore;
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ContactOpeningBalanceService _contactOpeningBalance;

    public PaymentSupervisionService(
        DocumentPaymentStore paymentStore,
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        _paymentStore = paymentStore;
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _contactOpeningBalance = new ContactOpeningBalanceService(paymentStore);
    }

    public IReadOnlyList<PaymentQueueRow> LoadQueueRows(PaymentSupervisionFilter filter)
    {
        var rows = _paymentStore.LoadAll()
            .OrderByDescending(payment => payment.RecordedAt)
            .Select(payment => new PaymentQueueRow { Payment = payment })
            .Where(row => MatchesFilter(row, filter))
            .ToList();

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var search = filter.SearchText.Trim();
            rows = rows.Where(row =>
                    row.PaymentId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    row.DocumentNo.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    row.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                    row.ChequeRefDisplay.Contains(search, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return rows;
    }

    public IReadOnlyList<string> LoadContactOptions() =>
        _paymentStore.LoadAll()
            .Select(payment => payment.PartyName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public PaymentSupervisionDetailContext? BuildDetailContext(DocumentPaymentRecord payment)
    {
        if (payment.DocumentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            var document = ResolveDocument(payment);
            var contactValues = document?.Row is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : document.Schema.Fields.ToDictionary(
                    field => field.Key,
                    field => ReadText(document.Row, field.Key),
                    StringComparer.OrdinalIgnoreCase);

            var opening = ContactOpeningBalanceService.GetReceivableOpening(contactValues);
            var approvedPaid = _contactOpeningBalance.SumApprovedOpeningPayments(payment.DocumentNo);
            var pendingAmount = payment.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase)
                ? payment.Amount
                : 0m;

            return new PaymentSupervisionDetailContext
            {
                Payment = payment,
                DocumentTypeLabel = "Opening Balance Payment",
                DocumentTypeBadge = "OPENING BAL PAYMENT",
                DocumentTotal = opening,
                PaidAmount = approvedPaid,
                BalanceDue = Math.Max(opening - approvedPaid - pendingAmount, 0)
            };
        }

        var documentRow = ResolveDocument(payment);
        if (documentRow?.Row is null)
        {
            return new PaymentSupervisionDetailContext
            {
                Payment = payment,
                DocumentTypeLabel = ResolveDocumentTypeLabel(payment.DocumentType),
                DocumentTypeBadge = ResolveDocumentTypeBadge(payment.DocumentType)
            };
        }

        var isSale = payment.DocumentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase);
        var totalColumn = isSale ? "invoiceTotal" : "grandTotal";
        var documentTotal = ReadDecimal(documentRow.Row, totalColumn, 0);
        var approvedPaidAmount = _paymentStore.SumApprovedAmount(payment.DocumentType, payment.DocumentNo);
        var dateColumn = isSale ? "invoiceDate" : "purchaseDate";
        var documentDate = ParseDate(ReadText(documentRow.Row, dateColumn));

        return new PaymentSupervisionDetailContext
        {
            Payment = payment,
            DocumentTypeLabel = isSale ? "Sale Payment" : "Purchase Payment",
            DocumentTypeBadge = isSale ? "SALE PAYMENT" : "PURCHASE PAYMENT",
            DocumentTotal = documentTotal,
            PaidAmount = approvedPaidAmount,
            BalanceDue = Math.Max(documentTotal - approvedPaidAmount, 0),
            DocumentDate = documentDate,
            DocumentDateDisplay = documentDate?.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture) ?? "—"
        };
    }

    public ResolvedPaymentDocument? ResolveDocument(DocumentPaymentRecord payment)
    {
        if (payment.DocumentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            return ResolveContactDocument(payment.DocumentNo);
        }

        var isSale = payment.DocumentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase);
        var schema = _schemaCatalog.GetSchemaOrDefault(
            isSale ? "sales-list" : "purchases-list",
            isSale ? "Sales Invoices" : "Purchases");
        var table = _recordStore.Load(schema);
        var documentKey = isSale ? "invoiceNo" : "purchaseNo";
        var row = table.Rows
            .Cast<DataRow>()
            .FirstOrDefault(item =>
                ReadText(item, documentKey).Equals(payment.DocumentNo, StringComparison.OrdinalIgnoreCase));

        if (row is null)
        {
            return null;
        }

        return new ResolvedPaymentDocument(
            schema,
            table,
            row,
            isSale ? "invoiceTotal" : "grandTotal");
    }

    private ResolvedPaymentDocument? ResolveContactDocument(string documentKey)
    {
        if (string.IsNullOrWhiteSpace(documentKey))
        {
            return null;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
        var table = _recordStore.Load(schema);
        var row = table.Rows
            .Cast<DataRow>()
            .FirstOrDefault(item =>
                ContactOpeningBalanceService.ResolveDocumentKey(item)
                    .Equals(documentKey, StringComparison.OrdinalIgnoreCase));

        if (row is null)
        {
            return null;
        }

        return new ResolvedPaymentDocument(schema, table, row, "opening");
    }

    private static bool MatchesFilter(PaymentQueueRow row, PaymentSupervisionFilter filter)
    {
        var payment = row.Payment;

        if (!filter.IncludeAllStatuses &&
            !payment.Status.Equals(filter.Status, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!filter.IncludeAllTypes)
        {
            var type = ResolveFilterType(payment.DocumentType);
            if (!type.Equals(filter.Type, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (!filter.IncludeAllMethods &&
            !payment.PaymentMethod.Contains(filter.Method, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!filter.IncludeAllContacts &&
            !payment.PartyName.Equals(filter.Contact, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (filter.DateFrom.HasValue && payment.PaymentDate.Date < filter.DateFrom.Value.Date)
        {
            return false;
        }

        if (filter.DateTo.HasValue && payment.PaymentDate.Date > filter.DateTo.Value.Date)
        {
            return false;
        }

        var creditDate = payment.CreditDate ?? payment.ChequeExpectedCreditDate;
        if (filter.CreditFrom.HasValue)
        {
            if (!creditDate.HasValue || creditDate.Value.Date < filter.CreditFrom.Value.Date)
            {
                return false;
            }
        }

        if (filter.CreditTo.HasValue)
        {
            if (!creditDate.HasValue || creditDate.Value.Date > filter.CreditTo.Value.Date)
            {
                return false;
            }
        }

        return true;
    }

    private static string ResolveFilterType(string documentType)
    {
        if (documentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            return "Sale";
        }

        if (documentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            return "Opening Balance";
        }

        return "Purchase";
    }

    private static string ResolveDocumentTypeLabel(string documentType)
    {
        if (documentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            return "Sale Payment";
        }

        if (documentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            return "Opening Balance Payment";
        }

        return "Purchase Payment";
    }

    private static string ResolveDocumentTypeBadge(string documentType)
    {
        if (documentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            return "SALE PAYMENT";
        }

        if (documentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            return "OPENING BAL PAYMENT";
        }

        return "PURCHASE PAYMENT";
    }

    private static string ReadText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static decimal ReadDecimal(DataRow row, string column, decimal fallback)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        return decimal.TryParse(row[column]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }

    private static DateTime? ParseDate(string text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
            ? date
            : null;
}

public sealed class PaymentSupervisionFilter
{
    public bool IncludeAllStatuses { get; set; } = true;

    public string Status { get; set; } = "Pending";

    public bool IncludeAllTypes { get; set; } = true;

    public string Type { get; set; } = "Sale";

    public bool IncludeAllMethods { get; set; } = true;

    public string Method { get; set; } = "Cheque";

    public bool IncludeAllContacts { get; set; } = true;

    public string Contact { get; set; } = string.Empty;

    public DateTime? DateFrom { get; set; }

    public DateTime? DateTo { get; set; }

    public DateTime? CreditFrom { get; set; }

    public DateTime? CreditTo { get; set; }

    public string SearchText { get; set; } = string.Empty;
}

public sealed record ResolvedPaymentDocument(
    ModuleSchema Schema,
    DataTable Table,
    DataRow Row,
    string TotalColumn);
