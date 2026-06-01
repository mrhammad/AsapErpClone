using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services.Reports;

public sealed class SalesRepresentativeReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ReportLookupService _lookup;

    public SalesRepresentativeReportService(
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
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales");
        var table = _recordStore.Load(schema);

        var rows = table.Rows.Cast<DataRow>()
            .Where(ReportDataHelper.IsPosted)
            .Select(row =>
            {
                var date = ReportDataHelper.ReadDate(row, "invoiceDate") ?? DateTime.Today;
                if (!ReportFilterHelper.InDateRange(date, filter))
                {
                    return null;
                }

                var customer = ReportDataHelper.ReadText(row, "customer");
                var location = ReportDataHelper.ReadText(row, "warehouse");
                var salesRep = ReportDataHelper.ReadText(row, "salesRep");
                if (string.IsNullOrWhiteSpace(salesRep))
                {
                    salesRep = contacts.TryGetValue(customer, out var contact) ? contact.Manager : string.Empty;
                }

                if (!ReportFilterHelper.MatchesOption(filter.OptionOne, salesRep, "All Users"))
                {
                    return null;
                }

                if (!ReportFilterHelper.MatchesOption(filter.OptionTwo, location, "All Locations"))
                {
                    return null;
                }

                if (!ReportFilterHelper.MatchesOption(filter.OptionThree, contacts.TryGetValue(customer, out var info) ? info.Manager : string.Empty, "All"))
                {
                    return null;
                }

                var total = ReportDataHelper.ReadDecimal(row, "invoiceTotal");
                var paid = ReportDataHelper.ReadDecimal(row, "paymentAmount");
                return new ReportTableRow
                {
                    Col2 = ReportDataHelper.FormatDate(date) + " " + date.ToString("hh:mm tt", CultureInfo.InvariantCulture),
                    Col3 = ReportDataHelper.ReadText(row, "invoiceNo"),
                    Col4 = customer,
                    Col5 = salesRep,
                    Col6 = location,
                    Col7 = ReportDataHelper.ReadText(row, "paymentStatus", "Unpaid"),
                    Col8 = ReportDataHelper.FormatAmount(total),
                    Col9 = ReportDataHelper.FormatAmount(paid),
                    Col10 = ReportDataHelper.FormatAmount(Math.Max(total - paid, 0)),
                    Col11 = string.Empty,
                    Col12 = ReportDataHelper.ReadText(row, "paymentReferenceNo")
                };
            })
            .Where(row => row is not null)
            .Cast<ReportTableRow>()
            .OrderByDescending(row => row.Col2, StringComparer.OrdinalIgnoreCase)
            .ToList();

        rows = ReportDataHelper.ApplySearch(rows, filter.GridSearch);
        var totalAmount = rows.Sum(row => Parse(row.Col8));
        var totalPaid = rows.Sum(row => Parse(row.Col9));
        var totalRemaining = rows.Sum(row => Parse(row.Col10));

        return new ReportTableResult
        {
            ListTitle = "Sales Representative Report",
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(
                filter,
                ("User", filter.OptionOne),
                ("Location", filter.OptionTwo),
                ("Client Manager", filter.OptionThree)),
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 45 },
                new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col2), Width = 150 },
                new() { Header = "Invoice No.", BindingPath = nameof(ReportTableRow.Col3), Width = 110 },
                new() { Header = "Customer Name", BindingPath = nameof(ReportTableRow.Col4), IsStarWidth = true },
                new() { Header = "Client Manager", BindingPath = nameof(ReportTableRow.Col5), Width = 120 },
                new() { Header = "Location", BindingPath = nameof(ReportTableRow.Col6), Width = 110 },
                new() { Header = "Payment Status", BindingPath = nameof(ReportTableRow.Col7), Width = 110 },
                new() { Header = "Total Amount", BindingPath = nameof(ReportTableRow.Col8), Width = 110 },
                new() { Header = "Total Paid", BindingPath = nameof(ReportTableRow.Col9), Width = 100 },
                new() { Header = "Total Remaining", BindingPath = nameof(ReportTableRow.Col10), Width = 120 },
                new() { Header = "Sales Note", BindingPath = nameof(ReportTableRow.Col11), Width = 160 },
                new() { Header = "Payment Note", BindingPath = nameof(ReportTableRow.Col12), Width = 160 }
            ],
            Rows = rows,
            FooterTotalsRow = new ReportTableRow
            {
                IsFooterTotalRow = true,
                Col4 = "Totals",
                Col8 = ReportDataHelper.FormatAmount(totalAmount),
                Col9 = ReportDataHelper.FormatAmount(totalPaid),
                Col10 = ReportDataHelper.FormatAmount(totalRemaining)
            },
            FooterSummary = $"{rows.Count} invoice(s)"
        };
    }

    private static decimal Parse(string text) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0;
}
