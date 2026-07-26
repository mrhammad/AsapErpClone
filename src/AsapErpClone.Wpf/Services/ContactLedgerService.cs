using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ContactLedgerService
{
    private static readonly Regex PaymentNoteRegex = new(
        @"Payment\s+(?<amount>[\d,]+\.?\d*)\s+(?:recorded|approved)\s+on\s+(?<date>\d{4}-\d{2}-\d{2}(?:\s+\d{2}:\d{2}:\d{2})?)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ChequeNoteRegex = new(
        @"\|\s*Cheque\s+(?<chequeNo>[^/|]+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly DocumentPaymentStore _paymentStore;

    public ContactLedgerService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _paymentStore = new DocumentPaymentStore();
    }

    public ContactLedgerResult Build(IDictionary<string, string> contactValues)
    {
        var contactName = ContactPartyMatcher.ResolveLedgerName(contactValues);
        var contactType = ReadValue(contactValues, "contactType", "Customer");
        var isCustomer = IsCustomerRole(contactType);
        var isSupplier = IsSupplierRole(contactType);
        var isSupplierPerspective = isSupplier && !isCustomer;

        var rawEntries = new List<LedgerEntry>();
        var opening = ReadDecimal(contactValues, "opening");
        var advance = ReadDecimal(contactValues, "advance");

        if (opening != 0)
        {
            rawEntries.Add(CreateOpeningEntry(opening, isSupplierPerspective));
        }

        if (advance != 0)
        {
            rawEntries.Add(CreateAdvanceEntry(advance, isSupplierPerspective));
        }

        if (isCustomer || isSupplier)
        {
            var documentKey = ContactOpeningBalanceService.ResolveDocumentKey(contactValues);
            rawEntries.AddRange(BuildContactOpeningPaymentEntries(documentKey, !isSupplierPerspective));
        }

        if (isCustomer)
        {
            rawEntries.AddRange(BuildCustomerSalesEntries(contactValues));
            rawEntries.AddRange(BuildCustomerReturnEntries(contactValues));
        }

        if (isSupplier)
        {
            rawEntries.AddRange(BuildSupplierPurchaseEntries(contactValues));
            rawEntries.AddRange(BuildSupplierReturnEntries(contactValues));
        }

        var sorted = rawEntries
            .OrderBy(entry => entry.OccurredAt)
            .ThenBy(entry => entry.Sequence)
            .ToList();

        return BuildResult(contactName, contactType, isSupplierPerspective, sorted);
    }

    public bool SyncStoredBalances(ModuleSchema schema, DataTable table)
    {
        if (!table.Columns.Contains("closing"))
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
            var ledger = Build(values);
            var closingDisplay = FormatClosingDisplay(ledger.ClosingBalance, ledger.ClosingSide);
            var signedBalance = ledger.SignedClosingBalance.ToString("0.00", CultureInfo.InvariantCulture);

            if (!string.Equals(ReadText(row, "closing"), closingDisplay, StringComparison.Ordinal))
            {
                row["closing"] = closingDisplay;
                changed = true;
            }

            if (table.Columns.Contains("balance") &&
                !AmountsEqual(ReadText(row, "balance"), ledger.SignedClosingBalance))
            {
                row["balance"] = signedBalance;
                changed = true;
            }
        }

        return changed;
    }

    private static string FormatClosingDisplay(decimal amount, string side) =>
        $"{amount.ToString("0.00", CultureInfo.InvariantCulture)} {side}";

    private static bool AmountsEqual(string? storedAmount, decimal computedAmount) =>
        ParseDecimal(storedAmount) == computedAmount;

    private IEnumerable<LedgerEntry> BuildContactOpeningPaymentEntries(string documentKey, bool isCustomerLedger)
    {
        if (string.IsNullOrWhiteSpace(documentKey))
        {
            yield break;
        }

        var paymentIndex = 0;
        foreach (var payment in _paymentStore
                     .GetForDocument(DocumentPaymentStore.ContactOpeningDocumentType, documentKey)
                     .Where(item => item.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(item => item.ApprovedAt ?? item.PaymentDate))
        {
            paymentIndex++;
            var paymentAt = TransactionDateTimeHelper.ResolveDocumentPaymentLedgerDate(
                payment,
                DateTime.Today.AddYears(-10).AddMinutes(2));
            var reference = FormatLedgerPaymentReference(
                paymentIndex,
                "Opening Bal",
                documentKey,
                payment);
            yield return CreatePaymentLedgerEntry(paymentAt, reference, payment.Amount, isCustomerLedger);
        }
    }

    private IEnumerable<LedgerEntry> BuildCustomerSalesEntries(IDictionary<string, string> contactValues)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var table = _recordStore.Load(schema);
        var paymentIndex = 0;

        foreach (DataRow row in table.Rows)
        {
            if (!ContactPartyMatcher.MatchesContact(contactValues, ReadText(row, "customer")))
            {
                continue;
            }

            if (!ReportDataHelper.IsPartyLedgerDocument(row))
            {
                continue;
            }

            if (!ReportDataHelper.IsPosted(row))
            {
                continue;
            }

            var invoiceNo = ReadText(row, "invoiceNo");
            var total = ReadDecimal(row, "invoiceTotal");
            if (total <= 0)
            {
                continue;
            }

            var invoiceAt = ResolveDateTime(row, "invoiceDate");
            yield return new LedgerEntry(
                invoiceAt,
                0,
                "INVOICE",
                invoiceNo,
                Debit: total,
                Credit: 0);

            var (salesPayments, nextSalesPaymentIndex) = BuildDocumentPaymentEntries(
                row,
                DocumentPaymentStore.SaleDocumentType,
                invoiceNo,
                "Inv",
                invoiceAt,
                isCustomerLedger: true,
                paymentIndex);
            paymentIndex = nextSalesPaymentIndex;
            foreach (var paymentEntry in salesPayments)
            {
                yield return paymentEntry;
            }
        }
    }

    private IEnumerable<LedgerEntry> BuildCustomerReturnEntries(IDictionary<string, string> contactValues)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        var table = _recordStore.Load(schema);

        foreach (DataRow row in table.Rows)
        {
            if (!ContactPartyMatcher.MatchesContact(contactValues, ReadText(row, "customer")))
            {
                continue;
            }

            var amount = ReadDecimal(row, "returnAmount");
            if (amount <= 0)
            {
                continue;
            }

            var returnNo = ReadText(row, "returnNo");
            var invoiceNo = ReadText(row, "invoiceNo");
            var reference = string.IsNullOrWhiteSpace(invoiceNo)
                ? returnNo
                : $"{returnNo} (Inv #{invoiceNo})";
            var returnAt = ResolveDateTime(row, "returnDate");

            yield return new LedgerEntry(
                returnAt,
                0,
                "CREDIT NOTE",
                reference,
                Debit: 0,
                Credit: amount);

            // Cash refunded to the customer settles the credit note: debit entry so
            // the audit trail shows both the return and the refund (net effect zero).
            var refundAmount = ReadDecimal(row, "refundAmount");
            if (refundAmount > 0.01m)
            {
                var refundMethod = ReadText(row, "refundMethod");
                if (string.IsNullOrWhiteSpace(refundMethod))
                {
                    refundMethod = "Cash Refund";
                }

                var refundAccount = ReadText(row, "paymentAccount");
                var refundReference = string.IsNullOrWhiteSpace(refundAccount)
                    ? $"Refund paid for {returnNo} via {refundMethod}"
                    : $"Refund paid for {returnNo} via {refundMethod} ({refundAccount})";
                yield return new LedgerEntry(
                    returnAt,
                    1,
                    "REFUND",
                    refundReference,
                    Debit: Math.Min(refundAmount, amount),
                    Credit: 0);
            }
        }
    }

    private IEnumerable<LedgerEntry> BuildSupplierPurchaseEntries(IDictionary<string, string> contactValues)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var table = _recordStore.Load(schema);
        var paymentIndex = 0;

        foreach (DataRow row in table.Rows)
        {
            if (!ContactPartyMatcher.MatchesContact(contactValues, ReadText(row, "supplier")))
            {
                continue;
            }

            if (!ReportDataHelper.IsPartyLedgerDocument(row))
            {
                continue;
            }

            if (!ReportDataHelper.IsPosted(row))
            {
                continue;
            }

            var purchaseNo = ReadText(row, "purchaseNo");
            var total = ReadDecimal(row, "grandTotal");
            if (total <= 0)
            {
                continue;
            }

            var purchaseAt = ResolveDateTime(row, "purchaseDate");
            yield return new LedgerEntry(
                purchaseAt,
                0,
                "PURCHASE",
                purchaseNo,
                Debit: 0,
                Credit: total);

            var (purchasePayments, nextPurchasePaymentIndex) = BuildDocumentPaymentEntries(
                row,
                DocumentPaymentStore.PurchaseDocumentType,
                purchaseNo,
                "Purchase",
                purchaseAt,
                isCustomerLedger: false,
                paymentIndex);
            paymentIndex = nextPurchasePaymentIndex;
            foreach (var paymentEntry in purchasePayments)
            {
                yield return paymentEntry;
            }
        }
    }

    private (List<LedgerEntry> Entries, int NextPaymentIndex) BuildDocumentPaymentEntries(
        DataRow row,
        string documentType,
        string documentNo,
        string documentLabel,
        DateTime documentAt,
        bool isCustomerLedger,
        int paymentIndex)
    {
        var entries = new List<LedgerEntry>();
        var storePayments = _paymentStore
            .GetForDocument(documentType, documentNo)
            .Where(payment => payment.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase))
            .OrderBy(payment => payment.ApprovedAt ?? payment.PaymentDate)
            .ToList();

        if (storePayments.Count > 0)
        {
            foreach (var payment in storePayments)
            {
                paymentIndex++;
                var paymentAt = TransactionDateTimeHelper.ResolveDocumentPaymentLedgerDate(payment, documentAt);
                var reference = FormatLedgerPaymentReference(paymentIndex, documentLabel, documentNo, payment);
                entries.Add(CreatePaymentLedgerEntry(paymentAt, reference, payment.Amount, isCustomerLedger));
            }

            return (entries, paymentIndex);
        }

        var parsedPayments = ParsePaymentNotes(ReadText(row, "notes"), documentNo, ref paymentIndex, documentLabel);
        if (parsedPayments.Count > 0)
        {
            foreach (var payment in parsedPayments)
            {
                entries.Add(CreatePaymentLedgerEntry(payment.Date, payment.Reference, payment.Amount, isCustomerLedger));
            }

            return (entries, paymentIndex);
        }

        var hasPendingPayment = _paymentStore
            .GetForDocument(documentType, documentNo)
            .Any(payment => payment.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase));
        if (hasPendingPayment)
        {
            return (entries, paymentIndex);
        }

        var paid = ReadDecimal(row, "paymentAmount");
        // Purchase return settlements may reduce paymentAmount on the purchase row for UI status.
        // Restore the original paid amount here so payment entries stay correct when falling back
        // to paymentAmount (DocumentPaymentStore path is unaffected).
        if (!isCustomerLedger &&
            documentType.Equals(DocumentPaymentStore.PurchaseDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            paid += SumPurchaseReturnSettlementsForPurchase(documentNo);
        }

        if (paid <= 0)
        {
            return (entries, paymentIndex);
        }

        paymentIndex++;
        var paymentAtFallback = ResolveDateTime(row, "paymentDate", fallback: documentAt);
        var referenceFallback = FormatLedgerPaymentReferenceFromRow(paymentIndex, documentLabel, documentNo, row);
        entries.Add(CreatePaymentLedgerEntry(paymentAtFallback, referenceFallback, paid, isCustomerLedger));
        return (entries, paymentIndex);
    }

    private decimal SumPurchaseReturnSettlementsForPurchase(string purchaseNo)
    {
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            return 0m;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        var total = 0m;
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            if (!ReadText(row, "referenceBill").Equals(purchaseNo, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (ReadText(row, "status").Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            total += ReadDecimal(row, "settledAmount");
        }

        return total;
    }

    private static LedgerEntry CreatePaymentLedgerEntry(
        DateTime paymentAt,
        string reference,
        decimal amount,
        bool isCustomerLedger) =>
        isCustomerLedger
            ? new LedgerEntry(paymentAt, 1, "PAYMENT", reference, Debit: 0, Credit: amount)
            : new LedgerEntry(paymentAt, 1, "PAYMENT", reference, Debit: amount, Credit: 0);

    private static string FormatLedgerPaymentReference(
        int paymentIndex,
        string documentLabel,
        string documentNo,
        DocumentPaymentRecord payment)
    {
        var reference = FormatDocumentPaymentLabel(paymentIndex, documentLabel, documentNo);
        if (payment.IsCheque && !string.IsNullOrWhiteSpace(payment.ChequeNumber))
        {
            return $"{reference} · Chq #{payment.ChequeNumber.Trim()}";
        }

        var via = BuildViaSuffix(payment.PaymentMethod, payment.PaymentAccount);
        return reference + via;
    }

    private static string FormatLedgerPaymentReferenceFromRow(
        int paymentIndex,
        string documentLabel,
        string documentNo,
        DataRow row)
    {
        var reference = FormatDocumentPaymentLabel(paymentIndex, documentLabel, documentNo);
        var method = ReadText(row, "paymentMethod");
        var paymentReference = ReadText(row, "paymentReferenceNo");
        if (IsChequeMethod(method) && !string.IsNullOrWhiteSpace(paymentReference))
        {
            return $"{reference} · Chq #{paymentReference.Trim()}";
        }

        var account = ReadText(row, "paymentAccount");
        var via = BuildViaSuffix(method, account);
        return reference + via;
    }

    private static string FormatDocumentPaymentLabel(int paymentIndex, string documentLabel, string documentNo)
    {
        if (documentLabel.Equals("Inv", StringComparison.OrdinalIgnoreCase))
        {
            return $"Payment #{paymentIndex} (Inv #{documentNo})";
        }

        if (documentLabel.Equals("Purchase", StringComparison.OrdinalIgnoreCase))
        {
            return $"Payment #{paymentIndex} ({documentNo})";
        }

        if (documentLabel.Equals("Opening Bal", StringComparison.OrdinalIgnoreCase))
        {
            return $"Payment #{paymentIndex} (Opening Bal · {documentNo})";
        }

        return $"Payment #{paymentIndex} ({documentLabel} #{documentNo})";
    }

    private static string BuildViaSuffix(string method, string account)
    {
        if (IsChequeMethod(method))
        {
            return " · Cheque";
        }

        var via = string.IsNullOrWhiteSpace(account) ? method : account;
        return string.IsNullOrWhiteSpace(via) ? string.Empty : $" via {via}";
    }

    private static bool IsChequeMethod(string method) =>
        !string.IsNullOrWhiteSpace(method) &&
        method.Contains("cheque", StringComparison.OrdinalIgnoreCase);

    private IEnumerable<LedgerEntry> BuildSupplierReturnEntries(IDictionary<string, string> contactValues)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        var table = _recordStore.Load(schema);

        foreach (DataRow row in table.Rows)
        {
            if (!ContactPartyMatcher.MatchesContact(contactValues, ReadText(row, "supplier")))
            {
                continue;
            }

            if (ReadText(row, "status").Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var returnAmount = ReadDecimal(row, "returnAmount");
            var settledAmount = ReadDecimal(row, "settledAmount");
            if (returnAmount <= 0.01m)
            {
                continue;
            }

            var returnNo = ReadText(row, "returnNo");
            var billNo = ReadText(row, "referenceBill");
            var reference = string.IsNullOrWhiteSpace(billNo)
                ? returnNo
                : $"{returnNo} (Purchase #{billNo})";
            var returnAt = ResolveDateTime(row, "returnDate");

            // Full return debits the supplier (credit note / claim against supplier).
            yield return new LedgerEntry(
                returnAt,
                0,
                "RETURN",
                reference,
                Debit: returnAmount,
                Credit: 0);

            // Cash refunded by the supplier settles that claim: credit entry so the
            // audit trail shows both the return and the refund (net effect zero).
            if (settledAmount > 0.01m)
            {
                var refundAt = ResolveDateTime(row, "lastSettlementDate", returnAt);
                var settlementMethod = ReadText(row, "settlementMethod");
                if (string.IsNullOrWhiteSpace(settlementMethod))
                {
                    settlementMethod = "Cash Received";
                }
                var settlementAccount = ReadText(row, "settlementAccount");
                var refundReference = string.IsNullOrWhiteSpace(settlementAccount)
                    ? $"Refund received for {returnNo} via {settlementMethod}"
                    : $"Refund received for {returnNo} via {settlementMethod} ({settlementAccount})";
                yield return new LedgerEntry(
                    refundAt < returnAt ? returnAt : refundAt,
                    1,
                    "REFUND",
                    refundReference,
                    Debit: 0,
                    Credit: Math.Min(settledAmount, returnAmount));
            }
        }
    }

    private static List<ParsedPayment> ParsePaymentNotes(
        string notes,
        string documentNo,
        ref int paymentIndex,
        string documentLabel = "Inv")
    {
        var results = new List<ParsedPayment>();
        if (string.IsNullOrWhiteSpace(notes))
        {
            return results;
        }

        foreach (var line in notes.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Contains("submitted for approval", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var match = PaymentNoteRegex.Match(line);
            if (!match.Success)
            {
                continue;
            }

            var amount = ParseDecimal(match.Groups["amount"].Value);
            if (amount <= 0)
            {
                continue;
            }

            paymentIndex++;
            var date = TransactionDateTimeHelper.TryParse(match.Groups["date"].Value, out var parsedDate)
                ? parsedDate
                : DateTime.Today;

            var reference = FormatDocumentPaymentLabel(paymentIndex, documentLabel, documentNo);
            var chequeMatch = ChequeNoteRegex.Match(line);
            if (chequeMatch.Success)
            {
                reference += $" · Chq #{chequeMatch.Groups["chequeNo"].Value.Trim()}";
            }

            results.Add(new ParsedPayment(date, amount, reference));
        }

        return results;
    }

    private static LedgerEntry CreateOpeningEntry(decimal opening, bool isSupplierPerspective) =>
        new(
            DateTime.Today.AddYears(-10),
            -2,
            "OPENING",
            "Opening balance",
            Debit: isSupplierPerspective ? (opening < 0 ? Math.Abs(opening) : 0) : (opening > 0 ? opening : 0),
            Credit: isSupplierPerspective ? (opening > 0 ? opening : 0) : (opening < 0 ? Math.Abs(opening) : 0));

    private static LedgerEntry CreateAdvanceEntry(decimal advance, bool isSupplierPerspective) =>
        new(
            DateTime.Today.AddYears(-10).AddMinutes(1),
            -1,
            "ADVANCE",
            "Opening advance / credit",
            Debit: isSupplierPerspective ? advance : 0,
            Credit: isSupplierPerspective ? 0 : advance);

    private static ContactLedgerResult BuildResult(
        string contactName,
        string contactType,
        bool isSupplierPerspective,
        IReadOnlyList<LedgerEntry> entries)
    {
        var lines = new List<ContactLedgerLine>();
        decimal running = 0;
        decimal totalDebit = 0;
        decimal totalCredit = 0;

        foreach (var entry in entries)
        {
            if (isSupplierPerspective)
            {
                running += entry.Credit - entry.Debit;
            }
            else
            {
                running += entry.Debit - entry.Credit;
            }

            totalDebit += entry.Debit;
            totalCredit += entry.Credit;

            var side = running >= 0 ? "Dr" : "Cr";
            var amount = Math.Abs(running);
            lines.Add(new ContactLedgerLine
            {
                OccurredAt = entry.OccurredAt,
                DateTimeDisplay = TransactionDateTimeHelper.FormatDisplay(entry.OccurredAt),
                Type = entry.Type,
                Reference = entry.Reference,
                Debit = entry.Debit,
                Credit = entry.Credit,
                BalanceAmount = amount,
                BalanceSide = side
            });
        }

        var closingSide = running >= 0 ? "Dr" : "Cr";
        var closingAmount = Math.Abs(running);
        lines.Add(new ContactLedgerLine
        {
            Type = "CLOSING",
            Reference = "Closing Balance",
            Debit = totalDebit,
            Credit = totalCredit,
            BalanceAmount = closingAmount,
            BalanceSide = closingSide,
            IsClosingRow = true
        });

        return new ContactLedgerResult
        {
            ContactName = contactName,
            ContactType = contactType,
            IsSupplierPerspective = isSupplierPerspective,
            Lines = lines,
            TotalDebit = totalDebit,
            TotalCredit = totalCredit,
            ClosingBalance = closingAmount,
            ClosingSide = closingSide
        };
    }

    private static bool IsCustomerRole(string contactType) =>
        contactType.Contains("Customer", StringComparison.OrdinalIgnoreCase);

    private static bool IsSupplierRole(string contactType) =>
        contactType.Contains("Supplier", StringComparison.OrdinalIgnoreCase);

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

    private static decimal ReadDecimal(IDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var text) ? ParseDecimal(text) : 0;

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

    private sealed record LedgerEntry(
        DateTime OccurredAt,
        int Sequence,
        string Type,
        string Reference,
        decimal Debit,
        decimal Credit);

    private sealed record ParsedPayment(DateTime Date, decimal Amount, string Reference);
}
