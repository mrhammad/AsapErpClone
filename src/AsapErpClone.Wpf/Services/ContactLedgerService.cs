using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ContactLedgerService
{
    private static readonly Regex PaymentNoteRegex = new(
        @"Payment\s+(?<amount>[\d,]+\.?\d*)\s+recorded\s+on\s+(?<date>\d{4}-\d{2}-\d{2}(?:\s+\d{2}:\d{2}:\d{2})?)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public ContactLedgerService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public ContactLedgerResult Build(IDictionary<string, string> contactValues)
    {
        var contactName = ReadValue(contactValues, "contactName");
        if (string.IsNullOrWhiteSpace(contactName))
        {
            contactName = ReadValue(contactValues, "businessName");
        }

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

        if (isCustomer)
        {
            rawEntries.AddRange(BuildCustomerSalesEntries(contactName));
            rawEntries.AddRange(BuildCustomerReturnEntries(contactName));
        }

        if (isSupplier)
        {
            rawEntries.AddRange(BuildSupplierPurchaseEntries(contactName));
            rawEntries.AddRange(BuildSupplierReturnEntries(contactName));
        }

        var sorted = rawEntries
            .OrderBy(entry => entry.OccurredAt)
            .ThenBy(entry => entry.Sequence)
            .ToList();

        return BuildResult(contactName, contactType, isSupplierPerspective, sorted);
    }

    private IEnumerable<LedgerEntry> BuildCustomerSalesEntries(string contactName)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var table = _recordStore.Load(schema);
        var paymentIndex = 0;

        foreach (DataRow row in table.Rows)
        {
            if (!ReadText(row, "customer").Equals(contactName, StringComparison.OrdinalIgnoreCase))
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

            var parsedPayments = ParsePaymentNotes(ReadText(row, "notes"), invoiceNo, ref paymentIndex);
            if (parsedPayments.Count > 0)
            {
                foreach (var payment in parsedPayments)
                {
                    yield return new LedgerEntry(
                        payment.Date,
                        1,
                        "PAYMENT",
                        payment.Reference,
                        Debit: 0,
                        Credit: payment.Amount);
                }

                continue;
            }

            var paid = ReadDecimal(row, "paymentAmount");
            if (paid > 0)
            {
                paymentIndex++;
                var paymentAt = ResolveDateTime(row, "paymentDate", fallback: invoiceAt);
                var account = ReadText(row, "paymentAccount");
                var method = ReadText(row, "paymentMethod");
                var via = string.IsNullOrWhiteSpace(account) ? method : account;
                yield return new LedgerEntry(
                    paymentAt,
                    1,
                    "PAYMENT",
                    $"Payment #{paymentIndex} (Inv #{invoiceNo}){(string.IsNullOrWhiteSpace(via) ? "" : $" via {via}")}",
                    Debit: 0,
                    Credit: paid);
            }
        }
    }

    private IEnumerable<LedgerEntry> BuildCustomerReturnEntries(string contactName)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        var table = _recordStore.Load(schema);

        foreach (DataRow row in table.Rows)
        {
            if (!ReadText(row, "customer").Equals(contactName, StringComparison.OrdinalIgnoreCase))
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

            yield return new LedgerEntry(
                ResolveDateTime(row, "returnDate"),
                0,
                "CREDIT NOTE",
                reference,
                Debit: 0,
                Credit: amount);
        }
    }

    private IEnumerable<LedgerEntry> BuildSupplierPurchaseEntries(string contactName)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var table = _recordStore.Load(schema);
        var paymentIndex = 0;

        foreach (DataRow row in table.Rows)
        {
            if (!ReadText(row, "supplier").Equals(contactName, StringComparison.OrdinalIgnoreCase))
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

            var parsedPayments = ParsePaymentNotes(ReadText(row, "notes"), purchaseNo, ref paymentIndex, "Purchase");
            if (parsedPayments.Count > 0)
            {
                foreach (var payment in parsedPayments)
                {
                    yield return new LedgerEntry(
                        payment.Date,
                        1,
                        "PAYMENT",
                        payment.Reference,
                        Debit: payment.Amount,
                        Credit: 0);
                }

                continue;
            }

            var paid = ReadDecimal(row, "paymentAmount");
            if (paid > 0)
            {
                paymentIndex++;
                var paymentAt = ResolveDateTime(row, "paymentDate", fallback: purchaseAt);
                var account = ReadText(row, "paymentAccount");
                yield return new LedgerEntry(
                    paymentAt,
                    1,
                    "PAYMENT",
                    $"Payment #{paymentIndex} ({purchaseNo}){(string.IsNullOrWhiteSpace(account) ? "" : $" via {account}")}",
                    Debit: paid,
                    Credit: 0);
            }
        }
    }

    private IEnumerable<LedgerEntry> BuildSupplierReturnEntries(string contactName)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        var table = _recordStore.Load(schema);

        foreach (DataRow row in table.Rows)
        {
            if (!ReadText(row, "supplier").Equals(contactName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var amount = ReadDecimal(row, "returnAmount");
            if (amount <= 0)
            {
                continue;
            }

            yield return new LedgerEntry(
                ResolveDateTime(row, "returnDate"),
                0,
                "RETURN",
                ReadText(row, "returnNo"),
                Debit: amount,
                Credit: 0);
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

            results.Add(new ParsedPayment(
                date,
                amount,
                $"Payment #{paymentIndex} ({documentLabel} #{documentNo})"));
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
