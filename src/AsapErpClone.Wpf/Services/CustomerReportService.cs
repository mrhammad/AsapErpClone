using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class CustomerReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public CustomerReportService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public ReportTableResult Build(string viewMode, DateRangeFilter filter)
    {
        var sales = LoadSales().Rows.Cast<DataRow>()
            .Select(MapSale)
            .Where(row => InDateRange(row.Date, filter))
            .ToList();

        var rows = viewMode switch
        {
            "Receivables" => BuildSummary(sales.Where(row => row.Balance > 0).ToList()),
            "Aging" => BuildAging(sales.Where(row => row.Balance > 0).ToList()),
            _ => BuildSummary(sales)
        };

        rows = ReportDataHelper.ApplySearch(rows, filter.GridSearch);

        return new ReportTableResult
        {
            ListTitle = "Customer List",
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(filter, ("View", viewMode)),
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
                new() { Header = "Customer Name", BindingPath = nameof(ReportTableRow.Col2), IsStarWidth = true },
                new() { Header = "Invoices", BindingPath = nameof(ReportTableRow.Col3), Width = 90 },
                new() { Header = "Total Sales", BindingPath = nameof(ReportTableRow.Col4), Width = 120, StringFormat = "N2" },
                new() { Header = "Paid", BindingPath = nameof(ReportTableRow.Col5), Width = 110, StringFormat = "N2" },
                new() { Header = "Balance", BindingPath = nameof(ReportTableRow.Col6), Width = 110, StringFormat = "N2" },
                new() { Header = "Action", BindingPath = nameof(ReportTableRow.Col7), Width = 90 }
            ],
            Rows = rows,
            FooterSummary = $"{rows.Count} customer(s) | Balance: {rows.Sum(row => ParseAmount(row.Col6)):N2}"
        };
    }

    public IReadOnlyList<ReportTableRow> BuildLedgerRows(string customerName, DateRangeFilter filter)
    {
        var rows = LoadSales().Rows.Cast<DataRow>()
            .Select(MapSale)
            .Where(row => row.Customer.Equals(customerName, StringComparison.OrdinalIgnoreCase))
            .Where(row => InDateRange(row.Date, filter))
            .OrderByDescending(row => row.Date)
            .Select(row => new ReportTableRow
            {
                Col2 = row.InvoiceNo,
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

    private List<ReportTableRow> BuildSummary(IReadOnlyList<SaleRow> sales)
    {
        var grouped = sales
            .GroupBy(row => row.Customer, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

        foreach (var customer in LoadCustomerNames())
        {
            grouped.TryAdd(customer, []);
        }

        return ReportDataHelper.Renumber(grouped
            .Select(pair =>
            {
                var total = pair.Value.Sum(row => row.Total);
                var paid = pair.Value.Sum(row => row.Paid);
                var balance = pair.Value.Sum(row => row.Balance);
                return new ReportTableRow
                {
                    Col2 = pair.Key,
                    Col3 = pair.Value.Count.ToString(CultureInfo.InvariantCulture),
                    Col4 = ReportDataHelper.FormatAmount(total),
                    Col5 = ReportDataHelper.FormatAmount(paid),
                    Col6 = ReportDataHelper.FormatAmount(balance),
                    Col7 = "Ledger",
                    Tag = pair.Key
                };
            })
            .OrderByDescending(row => ParseAmount(row.Col4))
            .ThenBy(row => row.Col2, StringComparer.OrdinalIgnoreCase)
            .ToList());
    }

    private static List<ReportTableRow> BuildAging(IReadOnlyList<SaleRow> sales)
    {
        var today = DateTime.Today;
        return ReportDataHelper.Renumber(sales
            .GroupBy(row => row.Customer, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                decimal current = 0, days31 = 0, days61 = 0, days91 = 0;
                foreach (var sale in group)
                {
                    var age = (today - sale.Date.Date).Days;
                    if (age <= 30)
                    {
                        current += sale.Balance;
                    }
                    else if (age <= 60)
                    {
                        days31 += sale.Balance;
                    }
                    else if (age <= 90)
                    {
                        days61 += sale.Balance;
                    }
                    else
                    {
                        days91 += sale.Balance;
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

    private HashSet<string> LoadCustomerNames()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
        var table = _recordStore.Load(schema);
        return table.Rows.Cast<DataRow>()
            .Where(row =>
            {
                var type = ReportDataHelper.ReadText(row, "contactType");
                return type.Contains("Customer", StringComparison.OrdinalIgnoreCase);
            })
            .Select(row =>
            {
                var business = ReportDataHelper.ReadText(row, "businessName");
                var contact = ReportDataHelper.ReadText(row, "contactName");
                return !string.IsNullOrWhiteSpace(business) ? business : contact;
            })
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private DataTable LoadSales()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales");
        return _recordStore.Load(schema);
    }

    private static SaleRow MapSale(DataRow row)
    {
        var total = ReportDataHelper.ReadDecimal(row, "invoiceTotal");
        var paid = ReportDataHelper.ReadDecimal(row, "paymentAmount");
        var date = ReportDataHelper.ReadDate(row, "invoiceDate") ?? DateTime.Today;
        return new SaleRow
        {
            InvoiceNo = ReportDataHelper.ReadText(row, "invoiceNo"),
            Customer = ReportDataHelper.ReadText(row, "customer"),
            Date = date,
            DateDisplay = ReportDataHelper.FormatTransactionDateTime(date),
            Total = total,
            Paid = paid,
            Balance = Math.Max(total - paid, 0),
            Status = ReportDataHelper.ReadText(row, "paymentStatus", "Unpaid")
        };
    }

    private sealed class SaleRow
    {
        public string InvoiceNo { get; init; } = string.Empty;
        public string Customer { get; init; } = string.Empty;
        public DateTime Date { get; init; }
        public string DateDisplay { get; init; } = string.Empty;
        public decimal Total { get; init; }
        public decimal Paid { get; init; }
        public decimal Balance { get; init; }
        public string Status { get; init; } = string.Empty;
    }
}
