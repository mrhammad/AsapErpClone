using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services.Reports;

public sealed class ProductTransactionReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _lineStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public ProductTransactionReportService(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _schemaCatalog = schemaCatalog;
    }

    public ReportTableResult BuildSales(DateRangeFilter filter) => Build(filter, isSales: true);

    public ReportTableResult BuildPurchases(DateRangeFilter filter) => Build(filter, isSales: false);

    private ReportTableResult Build(DateRangeFilter filter, bool isSales)
    {
        filter = ReportFilterHelper.WithResolvedDates(filter);
        var rows = new List<ReportTableRow>();
        var search = filter.GridSearch?.Trim() ?? string.Empty;

        if (isSales)
        {
            var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales");
            var allowed = _recordStore.Load(schema).Rows.Cast<DataRow>()
                .Where(row =>
                {
                    var date = ReportDataHelper.ReadDate(row, "invoiceDate") ?? DateTime.Today;
                    return ReportFilterHelper.InDateRange(date, filter) &&
                           ReportFilterHelper.MatchesOption(filter.OptionTwo, ReportDataHelper.ReadText(row, "customer"), "All") &&
                           ReportFilterHelper.MatchesOption(filter.OptionThree, ReportDataHelper.ReadText(row, "warehouse"), "All Locations");
                })
                .ToDictionary(
                    row => ReportDataHelper.ReadText(row, "invoiceNo"),
                    row => row,
                    StringComparer.OrdinalIgnoreCase);

            foreach (var line in _lineStore.LoadAll("sales-lines.json"))
            {
                if (!allowed.TryGetValue(line.DocumentNo, out var header))
                {
                    continue;
                }

                if (!MatchesProductLine(line, filter, search, isSales: true))
                {
                    continue;
                }

                var date = ReportDataHelper.ReadDate(header, "invoiceDate") ?? DateTime.Today;
                var total = line.Quantity * line.UnitPrice;
                rows.Add(new ReportTableRow
                {
                    Col2 = line.ProductName,
                    Col3 = line.Sku,
                    Col4 = ReportDataHelper.ReadText(header, "customer"),
                    Col5 = line.DocumentNo,
                    Col6 = ReportDataHelper.FormatTransactionDateTime(date),
                    Col7 = line.Quantity.ToString("0.###", CultureInfo.InvariantCulture),
                    Col8 = ReportDataHelper.FormatAmount(line.UnitPrice),
                    Col9 = ReportDataHelper.FormatAmount(total),
                    Col10 = ReportDataHelper.ReadText(header, "paymentMethod")
                });
            }
        }
        else
        {
            var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
            var allowed = _recordStore.Load(schema).Rows.Cast<DataRow>()
                .Where(row =>
                {
                    var date = ReportDataHelper.ReadDate(row, "purchaseDate") ?? DateTime.Today;
                    return ReportFilterHelper.InDateRange(date, filter) &&
                           ReportFilterHelper.MatchesOption(filter.OptionTwo, ReportDataHelper.ReadText(row, "supplier"), "All") &&
                           ReportFilterHelper.MatchesOption(filter.OptionThree, ReportDataHelper.ReadText(row, "warehouse"), "All Locations") &&
                           ReportFilterHelper.MatchesOption(filter.OptionFive, ReportDataHelper.ReadText(row, "purchaseOrderNo"), "All");
                })
                .ToDictionary(
                    row => ReportDataHelper.ReadText(row, "purchaseNo"),
                    row => row,
                    StringComparer.OrdinalIgnoreCase);

            foreach (var line in _lineStore.LoadAll("purchase-lines.json"))
            {
                if (!allowed.TryGetValue(line.DocumentNo, out var header))
                {
                    continue;
                }

                if (!MatchesProductLine(line, filter, search, isSales: false))
                {
                    continue;
                }

                var date = ReportDataHelper.ReadDate(header, "purchaseDate") ?? DateTime.Today;
                var total = line.Quantity * line.UnitCost;
                rows.Add(new ReportTableRow
                {
                    Col2 = line.ProductName,
                    Col3 = line.Sku,
                    Col4 = ReportDataHelper.ReadText(header, "supplier"),
                    Col5 = ReportDataHelper.ReadText(header, "purchaseOrderNo"),
                    Col6 = line.DocumentNo,
                    Col7 = ReportDataHelper.FormatTransactionDateTime(date),
                    Col8 = line.Quantity.ToString("0.###", CultureInfo.InvariantCulture),
                    Col9 = ReportDataHelper.FormatAmount(line.UnitCost),
                    Col10 = ReportDataHelper.FormatAmount(total)
                });
            }
        }

        rows = ReportDataHelper.Renumber(rows.OrderByDescending(row => row.Col6, StringComparer.OrdinalIgnoreCase).ToList());

        return isSales
            ? new ReportTableResult
            {
                ListTitle = "Product Sales Report",
                FilterSummary = ReportDataHelper.BuildDateFilterSummary(
                    filter,
                    ("Customer", filter.OptionTwo),
                    ("Location", filter.OptionThree),
                    ("Category", filter.OptionFour)),
                Columns =
                [
                    new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 45 },
                    new() { Header = "Product", BindingPath = nameof(ReportTableRow.Col2), IsStarWidth = true },
                    new() { Header = "SKU", BindingPath = nameof(ReportTableRow.Col3), Width = 90 },
                    new() { Header = "Customer", BindingPath = nameof(ReportTableRow.Col4), Width = 140 },
                    new() { Header = "Invoice No.", BindingPath = nameof(ReportTableRow.Col5), Width = 110 },
                    new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col6), Width = 110 },
                    new() { Header = "Quantity", BindingPath = nameof(ReportTableRow.Col7), Width = 90 },
                    new() { Header = "Unit Price", BindingPath = nameof(ReportTableRow.Col8), Width = 100 },
                    new() { Header = "Total", BindingPath = nameof(ReportTableRow.Col9), Width = 100 },
                    new() { Header = "Payment Method", BindingPath = nameof(ReportTableRow.Col10), Width = 110 }
                ],
                Rows = rows,
                FooterSummary = $"{rows.Count} line(s) | Total: {rows.Sum(r => Parse(r.Col9)):N2}"
            }
            : new ReportTableResult
            {
                ListTitle = "Product Purchase Report",
                FilterSummary = ReportDataHelper.BuildDateFilterSummary(
                    filter,
                    ("Supplier", filter.OptionTwo),
                    ("Location", filter.OptionThree),
                    ("Brand", filter.OptionFour),
                    ("PO", filter.OptionFive)),
                Columns =
                [
                    new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 45 },
                    new() { Header = "Product", BindingPath = nameof(ReportTableRow.Col2), IsStarWidth = true },
                    new() { Header = "SKU", BindingPath = nameof(ReportTableRow.Col3), Width = 90 },
                    new() { Header = "Supplier", BindingPath = nameof(ReportTableRow.Col4), Width = 140 },
                    new() { Header = "P.O No", BindingPath = nameof(ReportTableRow.Col5), Width = 100 },
                    new() { Header = "Reference No", BindingPath = nameof(ReportTableRow.Col6), Width = 110 },
                    new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col7), Width = 110 },
                    new() { Header = "Quantity", BindingPath = nameof(ReportTableRow.Col8), Width = 90 },
                    new() { Header = "Unit Cost", BindingPath = nameof(ReportTableRow.Col9), Width = 100 },
                    new() { Header = "Subtotal", BindingPath = nameof(ReportTableRow.Col10), Width = 100 }
                ],
                Rows = rows,
                FooterSummary = $"{rows.Count} line(s) | Total: {rows.Sum(r => Parse(r.Col10)):N2}"
            };
    }

    private bool MatchesProductLine(DocumentLine line, DateRangeFilter filter, string search, bool isSales)
    {
        if (!string.IsNullOrWhiteSpace(search) &&
            !line.Sku.Contains(search, StringComparison.OrdinalIgnoreCase) &&
            !line.ProductName.Contains(search, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var products = _recordStore.Load(_schemaCatalog.GetSchemaOrDefault("products-list", "Products"));
        var product = products.Rows.Cast<DataRow>()
            .FirstOrDefault(row => ReportDataHelper.ReadText(row, "sku").Equals(line.Sku, StringComparison.OrdinalIgnoreCase));
        if (product is null)
        {
            return true;
        }

        var category = ReportDataHelper.ReadText(product, "category");
        var brand = ReportDataHelper.ReadText(product, "brand");
        return isSales
            ? ReportFilterHelper.MatchesOption(filter.OptionFour, category, "All Categories")
            : ReportFilterHelper.MatchesOption(filter.OptionFour, brand, "All Brands");
    }

    private static decimal Parse(string text) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0;
}
