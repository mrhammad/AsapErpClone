using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class StockReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public StockReportService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<string> LoadLocationOptions()
    {
        var table = LoadStockTable();
        var locations = table.Rows.Cast<DataRow>()
            .Select(row => ReportDataHelper.ReadText(row, "location"))
            .Where(location => !string.IsNullOrWhiteSpace(location))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(location => location, StringComparer.OrdinalIgnoreCase)
            .ToList();
        locations.Insert(0, "All Locations");
        return locations;
    }

    public IReadOnlyList<string> LoadCategoryOptions()
    {
        var table = LoadStockTable();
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
        var stockRows = LoadStockTable().Rows.Cast<DataRow>()
            .Select(MapStock)
            .Where(row => MatchesStockFilter(row, filter))
            .ToList();

        var rows = viewMode switch
        {
            "Movement" => BuildMovement(filter),
            "Valuation" => BuildValuation(stockRows),
            "LowStock" => BuildLowStock(stockRows),
            _ => BuildCurrent(stockRows)
        };

        rows = ReportDataHelper.ApplySearch(rows, filter.GridSearch);

        return new ReportTableResult
        {
            ListTitle = viewMode switch
            {
                "Movement" => "Stock Movement",
                "Valuation" => "Stock Valuation",
                "LowStock" => "Low Stock Items",
                _ => "Current Stock"
            },
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(
                filter,
                ("Location", filter.OptionOne),
                ("Category", filter.OptionTwo)),
            Columns = GetColumns(viewMode),
            Rows = rows,
            FooterSummary = $"{rows.Count} record(s)"
        };
    }

    private static IReadOnlyList<ReportColumnDefinition> GetColumns(string viewMode) => viewMode switch
    {
        "Movement" =>
        [
            new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
            new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col2), Width = 120 },
            new() { Header = "Type", BindingPath = nameof(ReportTableRow.Col3), Width = 120 },
            new() { Header = "Reference", BindingPath = nameof(ReportTableRow.Col4), Width = 140 },
            new() { Header = "Product", BindingPath = nameof(ReportTableRow.Col5), IsStarWidth = true },
            new() { Header = "Location", BindingPath = nameof(ReportTableRow.Col6), Width = 140 },
            new() { Header = "Qty", BindingPath = nameof(ReportTableRow.Col7), Width = 90 }
        ],
        "Valuation" =>
        [
            new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
            new() { Header = "SKU", BindingPath = nameof(ReportTableRow.Col2), Width = 140 },
            new() { Header = "Product", BindingPath = nameof(ReportTableRow.Col3), IsStarWidth = true },
            new() { Header = "Location", BindingPath = nameof(ReportTableRow.Col4), Width = 140 },
            new() { Header = "Qty", BindingPath = nameof(ReportTableRow.Col5), Width = 90 },
            new() { Header = "Value", BindingPath = nameof(ReportTableRow.Col6), Width = 110, StringFormat = "N2" }
        ],
        _ =>
        [
            new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
            new() { Header = "SKU", BindingPath = nameof(ReportTableRow.Col2), Width = 140 },
            new() { Header = "Product", BindingPath = nameof(ReportTableRow.Col3), IsStarWidth = true },
            new() { Header = "Location", BindingPath = nameof(ReportTableRow.Col4), Width = 140 },
            new() { Header = "Current Stock", BindingPath = nameof(ReportTableRow.Col5), Width = 110 },
            new() { Header = "Value", BindingPath = nameof(ReportTableRow.Col6), Width = 110, StringFormat = "N2" },
            new() { Header = "Status", BindingPath = nameof(ReportTableRow.Col7), Width = 110 }
        ]
    };

    private static List<ReportTableRow> BuildCurrent(IReadOnlyList<StockRow> stockRows) =>
        ReportDataHelper.Renumber(stockRows
            .OrderBy(row => row.ProductName, StringComparer.OrdinalIgnoreCase)
            .Select(row => new ReportTableRow
            {
                Col2 = row.Sku,
                Col3 = row.ProductName,
                Col4 = row.Location,
                Col5 = row.Quantity.ToString("N2", CultureInfo.InvariantCulture),
                Col6 = ReportDataHelper.FormatAmount(row.Value),
                Col7 = FormatStatus(row.Status, row.Quantity, row.MinimumLevel)
            })
            .ToList());

    private static List<ReportTableRow> BuildValuation(IReadOnlyList<StockRow> stockRows) =>
        ReportDataHelper.Renumber(stockRows
            .OrderByDescending(row => row.Value)
            .Select(row => new ReportTableRow
            {
                Col2 = row.Sku,
                Col3 = row.ProductName,
                Col4 = row.Location,
                Col5 = row.Quantity.ToString("N2", CultureInfo.InvariantCulture),
                Col6 = ReportDataHelper.FormatAmount(row.Value)
            })
            .ToList());

    private static List<ReportTableRow> BuildLowStock(IReadOnlyList<StockRow> stockRows) =>
        ReportDataHelper.Renumber(stockRows
            .Where(row =>
                row.Status.Equals("Low", StringComparison.OrdinalIgnoreCase) ||
                row.Status.Equals("Out of Stock", StringComparison.OrdinalIgnoreCase) ||
                (row.MinimumLevel > 0 && row.Quantity <= row.MinimumLevel))
            .OrderBy(row => row.Quantity)
            .Select(row => new ReportTableRow
            {
                Col2 = row.Sku,
                Col3 = row.ProductName,
                Col4 = row.Location,
                Col5 = row.Quantity.ToString("N2", CultureInfo.InvariantCulture),
                Col6 = ReportDataHelper.FormatAmount(row.Value),
                Col7 = "LOW STOCK"
            })
            .ToList());

    private List<ReportTableRow> BuildMovement(DateRangeFilter filter)
    {
        var rows = new List<ReportTableRow>();

        var adjustmentSchema = _schemaCatalog.GetSchemaOrDefault("stock-adjustments", "Stock Adjustments");
        foreach (DataRow row in _recordStore.Load(adjustmentSchema).Rows)
        {
            var date = ReportDataHelper.ReadDate(row, "adjustmentDate") ?? DateTime.Today;
            if (!InDateRange(date, filter))
            {
                continue;
            }

            rows.Add(new ReportTableRow
            {
                Col2 = ReportDataHelper.FormatDate(date),
                Col3 = "Adjustment",
                Col4 = ReportDataHelper.ReadText(row, "adjustmentNo"),
                Col5 = ReportDataHelper.ReadText(row, "productName"),
                Col6 = ReportDataHelper.ReadText(row, "location"),
                Col7 = ReportDataHelper.ReadText(row, "quantity", "0")
            });
        }

        var transferSchema = _schemaCatalog.GetSchemaOrDefault("stock-transfers", "Stock Transfers");
        foreach (DataRow row in _recordStore.Load(transferSchema).Rows)
        {
            var date = ReportDataHelper.ReadDate(row, "transferDate") ?? DateTime.Today;
            if (!InDateRange(date, filter))
            {
                continue;
            }

            rows.Add(new ReportTableRow
            {
                Col2 = ReportDataHelper.FormatDate(date),
                Col3 = "Transfer",
                Col4 = ReportDataHelper.ReadText(row, "transferNo"),
                Col5 = ReportDataHelper.ReadText(row, "productName"),
                Col6 = $"{ReportDataHelper.ReadText(row, "fromLocation")} → {ReportDataHelper.ReadText(row, "toLocation")}",
                Col7 = ReportDataHelper.ReadText(row, "quantity", "0")
            });
        }

        return ReportDataHelper.Renumber(rows.OrderByDescending(row => row.Col2, StringComparer.OrdinalIgnoreCase).ToList());
    }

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

    private static bool MatchesStockFilter(StockRow row, DateRangeFilter filter)
    {
        if (!filter.OptionOne.Equals("All Locations", StringComparison.OrdinalIgnoreCase) &&
            !row.Location.Equals(filter.OptionOne, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!filter.OptionTwo.Equals("All Categories", StringComparison.OrdinalIgnoreCase) &&
            !row.Category.Equals(filter.OptionTwo, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    private static string FormatStatus(string status, decimal quantity, decimal minimum)
    {
        if (quantity <= 0)
        {
            return "OUT OF STOCK";
        }

        if (status.Equals("Low", StringComparison.OrdinalIgnoreCase) ||
            (minimum > 0 && quantity <= minimum))
        {
            return "LOW STOCK";
        }

        return "IN STOCK";
    }

    private static StockRow MapStock(DataRow row)
    {
        var quantity = ReportDataHelper.ReadDecimal(row, "quantity");
        var value = ReportDataHelper.ReadDecimal(row, "value");
        if (value <= 0)
        {
            value = quantity * ReportDataHelper.ReadDecimal(row, "costPrice");
        }

        return new StockRow
        {
            Sku = ReportDataHelper.ReadText(row, "sku"),
            ProductName = ReportDataHelper.ReadText(row, "productName"),
            Category = ReportDataHelper.ReadText(row, "category"),
            Location = ReportDataHelper.ReadText(row, "location"),
            Quantity = quantity,
            Value = value,
            MinimumLevel = ReportDataHelper.ReadDecimal(row, "minimumLevel"),
            Status = ReportDataHelper.ReadText(row, "status", "Normal")
        };
    }

    private DataTable LoadStockTable()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
        return _recordStore.Load(schema);
    }

    private sealed class StockRow
    {
        public string Sku { get; init; } = string.Empty;
        public string ProductName { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string Location { get; init; } = string.Empty;
        public decimal Quantity { get; init; }
        public decimal Value { get; init; }
        public decimal MinimumLevel { get; init; }
        public string Status { get; init; } = string.Empty;
    }
}
