using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services.Reports;

public sealed class PayableReceivableDetailReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ReportLookupService _lookup;

    public PayableReceivableDetailReportService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        ReportLookupService lookup)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _lookup = lookup;
    }

    public ReportTableResult Build(DateRangeFilter filter)
    {
        filter = ReportFilterHelper.WithResolvedDates(filter);
        var contacts = _lookup.LoadContactDirectory();
        var groups = new Dictionary<string, List<DetailLine>>(StringComparer.OrdinalIgnoreCase);

        AddSalesGroups(groups, contacts, filter);
        AddSalesReturnGroups(groups, contacts, filter);
        AddPurchaseGroups(groups, contacts, filter);
        AddPurchaseReturnGroups(groups, contacts, filter);
        AddOpeningGroups(groups, contacts, filter);

        var rows = new List<ReportTableRow>();
        foreach (var pair in groups.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
        {
            var balance = pair.Value.Sum(line => line.Amount);
            var first = pair.Value.First();
            rows.Add(new ReportTableRow
            {
                IsGroupHeader = true,
                Col2 = $"{first.Code} - {first.PartyName} - {ReportDataHelper.FormatAmount(balance)} - ({first.Manager})"
            });

            foreach (var line in pair.Value.OrderByDescending(line => line.Date))
            {
                rows.Add(new ReportTableRow
                {
                    Col2 = ReportDataHelper.FormatTransactionDateTime(line.Date),
                    Col3 = line.Reference,
                    Col4 = line.Type,
                    Col5 = line.Status,
                    Col6 = ReportDataHelper.FormatAmount(line.Amount)
                });
            }
        }

        rows = ReportDataHelper.ApplySearch(rows, filter.GridSearch);

        return new ReportTableResult
        {
            ListTitle = "Payable / Receivable Detail",
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(
                filter,
                ("Party", filter.OptionOne),
                ("Status", filter.OptionTwo)),
            Columns =
            [
                new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col2), Width = 110 },
                new() { Header = "Invoice / Ref No.", BindingPath = nameof(ReportTableRow.Col3), Width = 140 },
                new() { Header = "Type", BindingPath = nameof(ReportTableRow.Col4), Width = 100 },
                new() { Header = "Status", BindingPath = nameof(ReportTableRow.Col5), Width = 100 },
                new() { Header = "Amount", BindingPath = nameof(ReportTableRow.Col6), Width = 110 },
                new() { Header = "Summary", BindingPath = nameof(ReportTableRow.Col1), IsStarWidth = true }
            ],
            Rows = rows,
            FooterSummary = $"{groups.Count} account(s) | {rows.Count(r => !r.IsGroupHeader)} transaction(s)"
        };
    }

    private void AddSalesGroups(
        Dictionary<string, List<DetailLine>> groups,
        IReadOnlyDictionary<string, ReportLookupService.ContactInfo> contacts,
        DateRangeFilter filter)
    {
        if (!MatchesStatusFilter(filter.OptionTwo, "Sell"))
        {
            return;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            if (!ReportDataHelper.IsPosted(row))
            {
                continue;
            }

            var customer = ReportDataHelper.ReadText(row, "customer");
            if (!ReportFilterHelper.MatchesOption(filter.OptionOne, customer, "All"))
            {
                continue;
            }

            var date = ReportDataHelper.ReadDate(row, "invoiceDate") ?? DateTime.Today;
            if (!ReportFilterHelper.InDateRange(date, filter))
            {
                continue;
            }

            var total = ReportDataHelper.ReadDecimal(row, "invoiceTotal");
            var paid = ReportDataHelper.ReadDecimal(row, "paymentAmount");
            var balance = Math.Max(total - paid, 0);
            if (balance <= 0 && paid >= total)
            {
                continue;
            }

            contacts.TryGetValue(customer, out var contact);
            AddLine(groups, contact, customer, new DetailLine
            {
                Date = date,
                Reference = ReportDataHelper.ReadText(row, "invoiceNo"),
                Type = "sell",
                Status = NormalizeDueStatus(ReportDataHelper.ReadText(row, "paymentStatus")),
                Amount = balance > 0 ? balance : total
            });
        }
    }

    private void AddPurchaseGroups(
        Dictionary<string, List<DetailLine>> groups,
        IReadOnlyDictionary<string, ReportLookupService.ContactInfo> contacts,
        DateRangeFilter filter)
    {
        if (!MatchesStatusFilter(filter.OptionTwo, "Purchase"))
        {
            return;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            if (!ReportDataHelper.IsPosted(row))
            {
                continue;
            }

            var supplier = ReportDataHelper.ReadText(row, "supplier");
            if (!ReportFilterHelper.MatchesOption(filter.OptionOne, supplier, "All"))
            {
                continue;
            }

            var date = ReportDataHelper.ReadDate(row, "purchaseDate") ?? DateTime.Today;
            if (!ReportFilterHelper.InDateRange(date, filter))
            {
                continue;
            }

            var total = ReportDataHelper.ReadDecimal(row, "grandTotal");
            var paid = ReportDataHelper.ReadDecimal(row, "paymentAmount");
            var balance = Math.Max(total - paid, 0);
            if (balance <= 0 && paid >= total)
            {
                continue;
            }

            contacts.TryGetValue(supplier, out var contact);
            AddLine(groups, contact, supplier, new DetailLine
            {
                Date = date,
                Reference = ReportDataHelper.ReadText(row, "purchaseNo"),
                Type = "purchase",
                Status = NormalizeDueStatus(ReportDataHelper.ReadText(row, "paymentStatus")),
                Amount = balance > 0 ? balance : total
            });
        }
    }

    private void AddSalesReturnGroups(
        Dictionary<string, List<DetailLine>> groups,
        IReadOnlyDictionary<string, ReportLookupService.ContactInfo> contacts,
        DateRangeFilter filter)
    {
        if (!MatchesStatusFilter(filter.OptionTwo, "Sell"))
        {
            return;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            var amount = ReportDataHelper.ReadDecimal(row, "returnAmount");
            if (amount <= 0)
            {
                continue;
            }

            var customer = ReportDataHelper.ReadText(row, "customer");
            if (!ReportFilterHelper.MatchesOption(filter.OptionOne, customer, "All"))
            {
                continue;
            }

            var date = ReportDataHelper.ReadDate(row, "returnDate") ?? DateTime.Today;
            if (!ReportFilterHelper.InDateRange(date, filter))
            {
                continue;
            }

            contacts.TryGetValue(customer, out var contact);
            AddLine(groups, contact, customer, new DetailLine
            {
                Date = date,
                Reference = $"{ReportDataHelper.ReadText(row, "returnNo")} (Inv #{ReportDataHelper.ReadText(row, "invoiceNo")})",
                Type = "credit note",
                Status = "credit",
                Amount = -amount
            });
        }
    }

    private void AddPurchaseReturnGroups(
        Dictionary<string, List<DetailLine>> groups,
        IReadOnlyDictionary<string, ReportLookupService.ContactInfo> contacts,
        DateRangeFilter filter)
    {
        if (!MatchesStatusFilter(filter.OptionTwo, "Purchase"))
        {
            return;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            var amount = ReportDataHelper.ReadDecimal(row, "returnAmount");
            if (amount <= 0)
            {
                continue;
            }

            var supplier = ReportDataHelper.ReadText(row, "supplier");
            if (!ReportFilterHelper.MatchesOption(filter.OptionOne, supplier, "All"))
            {
                continue;
            }

            var date = ReportDataHelper.ReadDate(row, "returnDate") ?? DateTime.Today;
            if (!ReportFilterHelper.InDateRange(date, filter))
            {
                continue;
            }

            contacts.TryGetValue(supplier, out var contact);
            AddLine(groups, contact, supplier, new DetailLine
            {
                Date = date,
                Reference = ReportDataHelper.ReadText(row, "returnNo"),
                Type = "return",
                Status = "credit",
                Amount = -amount
            });
        }
    }

    private void AddOpeningGroups(
        Dictionary<string, List<DetailLine>> groups,
        IReadOnlyDictionary<string, ReportLookupService.ContactInfo> contacts,
        DateRangeFilter filter)
    {
        if (!MatchesStatusFilter(filter.OptionTwo, "Opening Balance") &&
            !MatchesStatusFilter(filter.OptionTwo, "Sell Opening Balance") &&
            !MatchesStatusFilter(filter.OptionTwo, "Purchase Opening Balance"))
        {
            return;
        }

        foreach (var contact in contacts.Values)
        {
            if (contact.Opening == 0)
            {
                continue;
            }

            if (!ReportFilterHelper.MatchesOption(filter.OptionOne, contact.Name, "All"))
            {
                continue;
            }

            var isCustomer = contact.Type.Contains("Customer", StringComparison.OrdinalIgnoreCase);
            var isSupplier = contact.Type.Contains("Supplier", StringComparison.OrdinalIgnoreCase);
            if (MatchesStatusFilter(filter.OptionTwo, "Sell Opening Balance") && !isCustomer)
            {
                continue;
            }

            if (MatchesStatusFilter(filter.OptionTwo, "Purchase Opening Balance") && !isSupplier)
            {
                continue;
            }

            AddLine(groups, contact, contact.Name, new DetailLine
            {
                Date = filter.FromDate ?? new DateTime(2020, 1, 1),
                Reference = "OPENING",
                Type = "opening balance",
                Status = "due",
                Amount = Math.Abs(contact.Opening)
            });
        }
    }

    private static void AddLine(
        Dictionary<string, List<DetailLine>> groups,
        ReportLookupService.ContactInfo? contact,
        string partyName,
        DetailLine line)
    {
        if (!groups.TryGetValue(partyName, out var list))
        {
            list = [];
            groups[partyName] = list;
        }

        line.Code = contact?.Code ?? string.Empty;
        line.PartyName = partyName;
        line.Manager = contact?.Manager ?? string.Empty;
        list.Add(line);
    }

    private static bool MatchesStatusFilter(string selected, string expected) =>
        string.IsNullOrWhiteSpace(selected) ||
        selected.Equals("All", StringComparison.OrdinalIgnoreCase) ||
        selected.Contains(expected, StringComparison.OrdinalIgnoreCase);

    private static string NormalizeDueStatus(string paymentStatus) =>
        paymentStatus.Equals("Paid", StringComparison.OrdinalIgnoreCase)
            ? "paid"
            : paymentStatus.Equals("Partial", StringComparison.OrdinalIgnoreCase)
                ? "partial"
                : "due";

    private sealed class DetailLine
    {
        public string Code { get; set; } = string.Empty;
        public string PartyName { get; set; } = string.Empty;
        public string Manager { get; set; } = string.Empty;
        public DateTime Date { get; init; }
        public string Reference { get; init; } = string.Empty;
        public string Type { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public decimal Amount { get; init; }
    }
}
