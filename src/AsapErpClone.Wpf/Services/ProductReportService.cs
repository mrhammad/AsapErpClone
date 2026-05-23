using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ProductReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _lineStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public ProductReportService(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<string> LoadCategoryOptions()
    {
        var table = LoadProductsTable();
        var categories = table.Rows.Cast<DataRow>()
            .Select(row => ReportDataHelper.ReadText(row, "category"))
            .Where(category => !string.IsNullOrWhiteSpace(category))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(category => category, StringComparer.OrdinalIgnoreCase)
            .ToList();
        categories.Insert(0, "All Categories");
        return categories;
    }

    public ReportTableResult Build(string viewMode, DateRangeFilter filter)
    {
        var salesBySku = BuildSalesTotals(filter);
        var products = LoadProductsTable().Rows.Cast<DataRow>()
            .Select(row => MapProduct(row, salesBySku))
            .Where(row => MatchesFilter(row, filter))
            .ToList();

        var rows = viewMode switch
        {
            "Performance" => BuildPerformance(products),
            _ => BuildSummary(products)
        };

        rows = ReportDataHelper.ApplySearch(rows, filter.GridSearch);

        return new ReportTableResult
        {
            ListTitle = "Product List",
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(
                filter,
                ("Category", filter.OptionOne),
                ("Status", filter.OptionTwo)),
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
                new() { Header = "SKU", BindingPath = nameof(ReportTableRow.Col2), Width = 140 },
                new() { Header = "Product Name", BindingPath = nameof(ReportTableRow.Col3), IsStarWidth = true },
                new() { Header = "Category", BindingPath = nameof(ReportTableRow.Col4), Width = 120 },
                new() { Header = "Brand", BindingPath = nameof(ReportTableRow.Col5), Width = 100 },
                new() { Header = "Cost", BindingPath = nameof(ReportTableRow.Col6), Width = 100, StringFormat = "N2" },
                new() { Header = "Sales", BindingPath = nameof(ReportTableRow.Col7), Width = 100, StringFormat = "N2" },
                new() { Header = "Margin", BindingPath = nameof(ReportTableRow.Col8), Width = 90 }
            ],
            Rows = rows,
            FooterSummary = $"{rows.Count} product(s) | Sales: {rows.Sum(row => ParseAmount(row.Col7)):N2}"
        };
    }

    private static decimal ParseAmount(string text) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0m;

    private Dictionary<string, decimal> BuildSalesTotals(DateRangeFilter filter)
    {
        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales");
        var allowedInvoices = _recordStore.Load(salesSchema).Rows.Cast<DataRow>()
            .Where(row =>
            {
                var date = ReportDataHelper.ReadDate(row, "invoiceDate") ?? DateTime.Today;
                if (filter.FromDate.HasValue && date.Date < filter.FromDate.Value.Date)
                {
                    return false;
                }

                if (filter.ToDate.HasValue && date.Date > filter.ToDate.Value.Date)
                {
                    return false;
                }

                return true;
            })
            .Select(row => ReportDataHelper.ReadText(row, "invoiceNo"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return _lineStore.LoadAll("sales-lines.json")
            .Where(line => allowedInvoices.Contains(line.DocumentNo))
            .GroupBy(line => line.Sku, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.Sum(line => line.Quantity * line.UnitPrice),
                StringComparer.OrdinalIgnoreCase);
    }

    private static bool MatchesFilter(ProductRow row, DateRangeFilter filter)
    {
        if (!filter.OptionOne.Equals("All Categories", StringComparison.OrdinalIgnoreCase) &&
            !row.Category.Equals(filter.OptionOne, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!filter.OptionTwo.Equals("All", StringComparison.OrdinalIgnoreCase) &&
            !row.Status.Equals(filter.OptionTwo, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private static List<ReportTableRow> BuildSummary(IReadOnlyList<ProductRow> products) =>
        ReportDataHelper.Renumber(products
            .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .Select(ToRow)
            .ToList());

    private static List<ReportTableRow> BuildPerformance(IReadOnlyList<ProductRow> products) =>
        ReportDataHelper.Renumber(products
            .OrderByDescending(row => row.SalesTotal)
            .Select(ToRow)
            .ToList());

    private static ReportTableRow ToRow(ProductRow row) => new()
    {
        Col2 = row.Sku,
        Col3 = row.Name,
        Col4 = string.IsNullOrWhiteSpace(row.Category) ? "N/A" : row.Category,
        Col5 = string.IsNullOrWhiteSpace(row.Brand) ? "N/A" : row.Brand,
        Col6 = ReportDataHelper.FormatAmount(row.Cost),
        Col7 = ReportDataHelper.FormatAmount(row.SalesTotal),
        Col8 = row.MarginDisplay
    };

    private static ProductRow MapProduct(DataRow row, IReadOnlyDictionary<string, decimal> salesBySku)
    {
        var sku = ReportDataHelper.ReadText(row, "sku");
        var cost = ReportDataHelper.ReadDecimal(row, "costPrice");
        var salePrice = ReportDataHelper.ReadDecimal(row, "salePrice");
        salesBySku.TryGetValue(sku, out var salesTotal);
        var margin = cost > 0 ? ((salePrice - cost) / cost) * 100m : (salePrice > 0 ? 100m : 0m);

        return new ProductRow
        {
            Sku = sku,
            Name = ReportDataHelper.ReadText(row, "name"),
            Category = ReportDataHelper.ReadText(row, "category"),
            Brand = ReportDataHelper.ReadText(row, "brand"),
            Status = ReportDataHelper.ReadText(row, "status", "Active"),
            Cost = cost,
            SalesTotal = salesTotal,
            MarginDisplay = $"{margin:0.#}%"
        };
    }

    private DataTable LoadProductsTable()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        return _recordStore.Load(schema);
    }

    private sealed class ProductRow
    {
        public string Sku { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string Brand { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public decimal Cost { get; init; }
        public decimal SalesTotal { get; init; }
        public string MarginDisplay { get; init; } = string.Empty;
    }
}
