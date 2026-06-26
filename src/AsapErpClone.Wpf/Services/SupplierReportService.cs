using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class SupplierReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public SupplierReportService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public ReportTableResult Build(string viewMode, DateRangeFilter filter)
    {
        var purchases = LoadPurchases().Rows.Cast<DataRow>()
            .Select(MapPurchase)
            .Where(row => InDateRange(row.Date, filter))
            .ToList();

        var rows = viewMode switch
        {
            "Payables" => BuildSummary(purchases.Where(row => row.Balance > 0).ToList()),
            "Aging" => BuildAging(purchases.Where(row => row.Balance > 0).ToList()),
            _ => BuildSummary(purchases)
        };

        rows = ReportDataHelper.ApplySearch(rows, filter.GridSearch);

        return new ReportTableResult
        {
            ListTitle = "Supplier List",
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(filter, ("View", viewMode)),
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
                new() { Header = "Supplier Name", BindingPath = nameof(ReportTableRow.Col2), IsStarWidth = true },
                new() { Header = "Invoices", BindingPath = nameof(ReportTableRow.Col3), Width = 90 },
                new() { Header = "Total Purchases", BindingPath = nameof(ReportTableRow.Col4), Width = 130, StringFormat = "N2" },
                new() { Header = "Paid", BindingPath = nameof(ReportTableRow.Col5), Width = 110, StringFormat = "N2" },
                new() { Header = "Balance", BindingPath = nameof(ReportTableRow.Col6), Width = 110, StringFormat = "N2" },
                new() { Header = "Action", BindingPath = nameof(ReportTableRow.Col7), Width = 90 }
            ],
            Rows = rows,
            FooterSummary = $"{rows.Count} supplier(s) | Balance: {rows.Sum(row => ParseAmount(row.Col6)):N2}"
        };
    }

    public IReadOnlyList<ReportTableRow> BuildLedgerRows(string supplierName, DateRangeFilter filter)
    {
        var contacts = LoadContacts();
        var aliases = ContactPartyMatcher.ResolveMatchingAliases(contacts, supplierName);
        var rows = LoadPurchases().Rows.Cast<DataRow>()
            .Select(MapPurchase)
            .Where(row => aliases.Contains(row.Supplier))
            .Where(row => InDateRange(row.Date, filter))
            .OrderByDescending(row => row.Date)
            .Select(row => new ReportTableRow
            {
                Col2 = row.PurchaseNo,
                Col3 = row.DateDisplay,
                Col4 = ReportDataHelper.FormatAmount(row.Total),
                Col5 = ReportDataHelper.FormatAmount(row.Paid),
                Col6 = ReportDataHelper.FormatAmount(row.Balance),
                Col7 = row.Status
            })
            .ToList();

        return ReportDataHelper.Renumber(rows);
    }

    private static decimal ParseAmount(string text) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0m;

    private static bool InDateRange(DateTime date, DateRangeFilter filter)
    {
        if (filter.FromDate.HasValue && date.Date < filter.FromDate.Value.Date)
        {
            return false;
        }

        if (filter.ToDate.HasValue && date.Date > filter.ToDate.Value.Date)
        {
            return false;
        }

        return true;
    }

    private static List<ReportTableRow> BuildSummary(IReadOnlyList<PurchaseRow> purchases)
    {
        return ReportDataHelper.Renumber(purchases
            .GroupBy(row => row.Supplier, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var total = group.Sum(row => row.Total);
                var paid = group.Sum(row => row.Paid);
                var balance = group.Sum(row => row.Balance);
                return new ReportTableRow
                {
                    Col2 = group.Key,
                    Col3 = group.Count().ToString(CultureInfo.InvariantCulture),
                    Col4 = ReportDataHelper.FormatAmount(total),
                    Col5 = ReportDataHelper.FormatAmount(paid),
                    Col6 = ReportDataHelper.FormatAmount(balance),
                    Col7 = "Ledger",
                    Tag = group.Key
                };
            })
            .OrderByDescending(row => ParseAmount(row.Col4))
            .ThenBy(row => row.Col2, StringComparer.OrdinalIgnoreCase)
            .ToList());
    }

    private static List<ReportTableRow> BuildAging(IReadOnlyList<PurchaseRow> purchases)
    {
        var today = DateTime.Today;
        return ReportDataHelper.Renumber(purchases
            .GroupBy(row => row.Supplier, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                decimal current = 0, days31 = 0, days61 = 0, days91 = 0;
                foreach (var purchase in group)
                {
                    var age = (today - purchase.Date.Date).Days;
                    if (age <= 30)
                    {
                        current += purchase.Balance;
                    }
                    else if (age <= 60)
                    {
                        days31 += purchase.Balance;
                    }
                    else if (age <= 90)
                    {
                        days61 += purchase.Balance;
                    }
                    else
                    {
                        days91 += purchase.Balance;
                    }
                }

                var totalBalance = current + days31 + days61 + days91;
                return new ReportTableRow
                {
                    Col2 = group.Key,
                    Col3 = $"0-30: {ReportDataHelper.FormatAmount(current)}",
                    Col4 = $"31-60: {ReportDataHelper.FormatAmount(days31)}",
                    Col5 = $"61-90: {ReportDataHelper.FormatAmount(days61)}",
                    Col6 = ReportDataHelper.FormatAmount(totalBalance),
                    Col7 = $"90+: {ReportDataHelper.FormatAmount(days91)}"
                };
            })
            .OrderByDescending(row => ParseAmount(row.Col6))
            .ToList());
    }

    private DataTable LoadContacts()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
        return _recordStore.Load(schema);
    }

    private DataTable LoadPurchases()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        return _recordStore.Load(schema);
    }

    private static PurchaseRow MapPurchase(DataRow row)
    {
        var total = ReportDataHelper.ReadDecimal(row, "grandTotal");
        var paid = ReportDataHelper.ReadDecimal(row, "paymentAmount");
        var date = ReportDataHelper.ReadDate(row, "purchaseDate") ?? DateTime.Today;
        return new PurchaseRow
        {
            PurchaseNo = ReportDataHelper.ReadText(row, "purchaseNo"),
            Supplier = ReportDataHelper.ReadText(row, "supplier"),
            Date = date,
            DateDisplay = ReportDataHelper.FormatTransactionDateTime(date),
            Total = total,
            Paid = paid,
            Balance = Math.Max(total - paid, 0),
            Status = ReportDataHelper.ReadText(row, "paymentStatus", "Unpaid")
        };
    }

    private sealed class PurchaseRow
    {
        public string PurchaseNo { get; init; } = string.Empty;
        public string Supplier { get; init; } = string.Empty;
        public DateTime Date { get; init; }
        public string DateDisplay { get; init; } = string.Empty;
        public decimal Total { get; init; }
        public decimal Paid { get; init; }
        public decimal Balance { get; init; }
        public string Status { get; init; } = string.Empty;
    }
}
