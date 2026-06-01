using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services.Reports;

public sealed class StockDetailReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _lineStore;
    private readonly StockMovementLineStore _movementLineStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ProductStockMovementLedgerService _movementLedger;

    public StockDetailReportService(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        StockMovementLineStore movementLineStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _movementLineStore = movementLineStore;
        _schemaCatalog = schemaCatalog;
        _movementLedger = new ProductStockMovementLedgerService(recordStore, lineStore, movementLineStore, schemaCatalog);
    }

    public ReportTableResult Build(DateRangeFilter filter)
    {
        filter = ReportFilterHelper.WithResolvedDates(filter);
        var stockSchema = _schemaCatalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
        var stockTable = _recordStore.Load(stockSchema);
        var products = _recordStore.Load(_schemaCatalog.GetSchemaOrDefault("products-list", "Products"));

        var rows = new List<ReportTableRow>();
        decimal totalClosingValue = 0;
        decimal totalClosingCost = 0;

        foreach (DataRow stockRow in stockTable.Rows)
        {
            var sku = ReportDataHelper.ReadText(stockRow, "sku");
            var location = ReportDataHelper.ReadText(stockRow, "location");
            var productName = ReportDataHelper.ReadText(stockRow, "productName");
            var category = ReportDataHelper.ReadText(stockRow, "category");

            if (!MatchesProductFilters(sku, category, products, filter))
            {
                continue;
            }

            if (!ReportFilterHelper.MatchesOption(filter.OptionOne, location, "All Locations"))
            {
                continue;
            }

            var ledger = _movementLedger.Build(new StockMovementLedgerRequest
            {
                Sku = sku,
                ProductName = productName,
                Location = location,
                FromDate = filter.FromDate ?? new DateTime(2020, 1, 1),
                ToDate = filter.ToDate ?? DateTime.Today
            });

            var sold = ledger.Lines.Where(line => line.Type == "SALE OUT").Sum(line => line.QtyOut);
            var purchased = ledger.Lines.Where(line => line.Type == "PURCHASE IN").Sum(line => line.QtyIn);
            var adjusted = ledger.Lines
                .Where(line => line.Type.StartsWith("ADJUSTMENT", StringComparison.OrdinalIgnoreCase))
                .Sum(line => line.QtyIn - line.QtyOut);
            var received = ledger.Lines.Where(line => line.Type == "SALE RETURN IN").Sum(line => line.QtyIn);
            var transferred = ledger.Lines
                .Where(line => line.Type.StartsWith("TRANSFER", StringComparison.OrdinalIgnoreCase))
                .Sum(line => line.QtyIn - line.QtyOut);
            var opening = ledger.Lines.FirstOrDefault(line => line.IsOpeningRow)?.Balance ?? 0;
            var closing = ledger.CurrentStock;

            var costPrice = ReportDataHelper.ReadDecimal(stockRow, "costPrice");
            totalClosingCost += closing * costPrice;
            totalClosingValue += ReportDataHelper.ReadDecimal(stockRow, "value");

            rows.Add(new ReportTableRow
            {
                Col2 = sku,
                Col3 = productName,
                Col4 = category,
                Col5 = location,
                Col6 = opening.ToString("0.###", CultureInfo.InvariantCulture),
                Col7 = sold.ToString("0.###", CultureInfo.InvariantCulture),
                Col8 = purchased.ToString("0.###", CultureInfo.InvariantCulture),
                Col9 = adjusted.ToString("0.###", CultureInfo.InvariantCulture),
                Col10 = received.ToString("0.###", CultureInfo.InvariantCulture),
                Col11 = transferred.ToString("0.###", CultureInfo.InvariantCulture),
                Col12 = "0",
                Col13 = closing.ToString("0.###", CultureInfo.InvariantCulture),
                Col14 = ReportDataHelper.FormatAmount(costPrice),
                Col15 = ReportDataHelper.FormatAmount(closing * costPrice)
            });
        }

        rows = ReportDataHelper.ApplySearch(rows, filter.GridSearch);

        return new ReportTableResult
        {
            ListTitle = "Stock Report",
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(
                filter,
                ("Location", filter.OptionOne),
                ("Category", filter.OptionTwo),
                ("Brand", filter.OptionThree),
                ("Unit", filter.OptionFour)),
            SummaryCards =
            [
                new() { Label = "Closing stock (By purchase price)", Value = $"Rs {totalClosingCost:N2}" },
                new() { Label = "Closing stock (By sale price)", Value = $"Rs {totalClosingValue:N2}" },
                new() { Label = "Potential profit", Value = $"Rs {(totalClosingValue - totalClosingCost):N2}" },
                new() { Label = "Profit Margin %", Value = totalClosingCost == 0 ? "0.00" : $"{((totalClosingValue - totalClosingCost) / totalClosingCost * 100):N2}" }
            ],
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 45 },
                new() { Header = "SKU", BindingPath = nameof(ReportTableRow.Col2), Width = 80 },
                new() { Header = "Product", BindingPath = nameof(ReportTableRow.Col3), IsStarWidth = true },
                new() { Header = "Category", BindingPath = nameof(ReportTableRow.Col4), Width = 120 },
                new() { Header = "Location", BindingPath = nameof(ReportTableRow.Col5), Width = 110 },
                new() { Header = "Unit Opening", BindingPath = nameof(ReportTableRow.Col6), Width = 95 },
                new() { Header = "Unit Sold", BindingPath = nameof(ReportTableRow.Col7), Width = 85 },
                new() { Header = "Unit Purchased", BindingPath = nameof(ReportTableRow.Col8), Width = 100 },
                new() { Header = "Unit Adjusted", BindingPath = nameof(ReportTableRow.Col9), Width = 100 },
                new() { Header = "Unit Received", BindingPath = nameof(ReportTableRow.Col10), Width = 100 },
                new() { Header = "Unit Transferred", BindingPath = nameof(ReportTableRow.Col11), Width = 110 },
                new() { Header = "Unit Manufactured", BindingPath = nameof(ReportTableRow.Col12), Width = 120 },
                new() { Header = "Closing Units", BindingPath = nameof(ReportTableRow.Col13), Width = 100 }
            ],
            Rows = rows,
            FooterSummary = $"{rows.Count} product location(s)"
        };
    }

    private static bool MatchesProductFilters(
        string sku,
        string category,
        DataTable products,
        DateRangeFilter filter)
    {
        if (!ReportFilterHelper.MatchesOption(filter.OptionTwo, category, "All Categories"))
        {
            return false;
        }

        var productRow = products.Rows.Cast<DataRow>()
            .FirstOrDefault(row => ReportDataHelper.ReadText(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase));
        if (productRow is null)
        {
            return string.IsNullOrWhiteSpace(filter.OptionThree) ||
                   filter.OptionThree.StartsWith("All", StringComparison.OrdinalIgnoreCase);
        }

        var brand = ReportDataHelper.ReadText(productRow, "brand");
        var unit = ReportDataHelper.ReadText(productRow, "unit");
        if (!ReportFilterHelper.MatchesOption(filter.OptionThree, brand, "All Brands"))
        {
            return false;
        }

        return ReportFilterHelper.MatchesOption(filter.OptionFour, unit, "All Units");
    }
}
