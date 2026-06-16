using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class PurchaseReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _lineStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public PurchaseReportService(JsonRecordStore recordStore, DocumentLineStore lineStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<string> LoadSupplierOptions()
    {
        var table = LoadPurchasesTable();
        var suppliers = table.Rows.Cast<DataRow>()
            .Select(row => ReportDataHelper.ReadText(row, "supplier"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        suppliers.Insert(0, "All Suppliers");
        return suppliers;
    }

    public ReportTableResult Build(string viewMode, DateRangeFilter filter)
    {
        var purchases = LoadPurchasesTable().Rows.Cast<DataRow>()
            .Select(MapPurchaseRow)
            .Where(row => MatchesFilter(row, filter))
            .ToList();

        var rows = viewMode switch
        {
            "BySupplier" => BuildBySupplier(purchases),
            "ByProduct" => BuildByProduct(purchases),
            _ => BuildSummary(purchases)
        };

        rows = ReportDataHelper.ApplySearch(rows, filter.GridSearch);

        return new ReportTableResult
        {
            ListTitle = viewMode switch
            {
                "BySupplier" => "Purchases by Supplier",
                "ByProduct" => "Purchases by Product",
                _ => "Purchase List"
            },
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(
                filter,
                ("Supplier", filter.OptionOne),
                ("Status", filter.OptionTwo)),
            Columns = GetColumns(viewMode),
            Rows = rows,
            FooterSummary = $"{rows.Count} record(s) | Total: {rows.Sum(row => ParseAmount(row.Col5)):N2}"
        };
    }

    private static decimal ParseAmount(string text) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0m;

    private static IReadOnlyList<ReportColumnDefinition> GetColumns(string viewMode) => viewMode switch
    {
        "BySupplier" =>
        [
            new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
            new() { Header = "Supplier", BindingPath = nameof(ReportTableRow.Col2), IsStarWidth = true },
            new() { Header = "Invoices", BindingPath = nameof(ReportTableRow.Col3), Width = 90 },
            new() { Header = "Total", BindingPath = nameof(ReportTableRow.Col4), Width = 110, StringFormat = "N2" },
            new() { Header = "Paid", BindingPath = nameof(ReportTableRow.Col5), Width = 110, StringFormat = "N2" },
            new() { Header = "Balance", BindingPath = nameof(ReportTableRow.Col6), Width = 110, StringFormat = "N2" }
        ],
        "ByProduct" =>
        [
            new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
            new() { Header = "Product", BindingPath = nameof(ReportTableRow.Col2), IsStarWidth = true },
            new() { Header = "Quantity", BindingPath = nameof(ReportTableRow.Col3), Width = 100 },
            new() { Header = "Total", BindingPath = nameof(ReportTableRow.Col4), Width = 110, StringFormat = "N2" },
            new() { Header = "Purchases", BindingPath = nameof(ReportTableRow.Col5), Width = 120 }
        ],
        _ =>
        [
            new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 50 },
            new() { Header = "Invoice No", BindingPath = nameof(ReportTableRow.Col2), Width = 140 },
            new() { Header = "Supplier", BindingPath = nameof(ReportTableRow.Col3), IsStarWidth = true },
            new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col4), Width = 120 },
            new() { Header = "Total", BindingPath = nameof(ReportTableRow.Col5), Width = 110, StringFormat = "N2" },
            new() { Header = "Paid", BindingPath = nameof(ReportTableRow.Col6), Width = 110, StringFormat = "N2" },
            new() { Header = "Balance", BindingPath = nameof(ReportTableRow.Col7), Width = 110, StringFormat = "N2" },
            new() { Header = "Status", BindingPath = nameof(ReportTableRow.Col8), Width = 100 }
        ]
    };

    private static List<ReportTableRow> BuildSummary(IReadOnlyList<PurchaseRow> purchases) =>
        ReportDataHelper.Renumber(purchases
            .OrderByDescending(row => row.Date)
            .ThenBy(row => row.DocumentNo, StringComparer.OrdinalIgnoreCase)
            .Select(row => new ReportTableRow
            {
                Col2 = string.IsNullOrWhiteSpace(row.InvoiceNo) ? row.DocumentNo : row.InvoiceNo,
                Col3 = row.Party,
                Col4 = row.DateDisplay,
                Col5 = ReportDataHelper.FormatAmount(row.Total),
                Col6 = ReportDataHelper.FormatAmount(row.Paid),
                Col7 = ReportDataHelper.FormatAmount(row.Balance),
                Col8 = row.Status
            })
            .ToList());

    private static List<ReportTableRow> BuildBySupplier(IReadOnlyList<PurchaseRow> purchases) =>
        ReportDataHelper.Renumber(purchases
            .GroupBy(row => row.Party, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Sum(row => row.Total))
            .Select(group =>
            {
                var total = group.Sum(row => row.Total);
                var paid = group.Sum(row => row.Paid);
                return new ReportTableRow
                {
                    Col2 = group.Key,
                    Col3 = group.Count().ToString(CultureInfo.InvariantCulture),
                    Col4 = ReportDataHelper.FormatAmount(total),
                    Col5 = ReportDataHelper.FormatAmount(paid),
                    Col6 = ReportDataHelper.FormatAmount(total - paid)
                };
            })
            .ToList());

    private List<ReportTableRow> BuildByProduct(IReadOnlyList<PurchaseRow> purchases)
    {
        var allowed = purchases.Select(row => row.DocumentNo).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var lines = _lineStore.LoadAll("purchase-lines.json")
            .Where(line => allowed.Contains(line.DocumentNo))
            .ToList();

        return ReportDataHelper.Renumber(lines
            .GroupBy(line => line.ProductName, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Sum(line => line.Quantity * line.UnitCost))
            .Select(group =>
            {
                var qty = group.Sum(line => line.Quantity);
                var total = group.Sum(line => line.Quantity * line.UnitCost);
                return new ReportTableRow
                {
                    Col2 = group.Key,
                    Col3 = qty.ToString("N2", CultureInfo.InvariantCulture),
                    Col4 = ReportDataHelper.FormatAmount(total),
                    Col5 = $"{group.Select(line => line.DocumentNo).Distinct(StringComparer.OrdinalIgnoreCase).Count()} purchase(s)"
                };
            })
            .ToList());
    }

    private static bool MatchesFilter(PurchaseRow row, DateRangeFilter filter)
    {
        if (!filter.OptionOne.Equals("All Suppliers", StringComparison.OrdinalIgnoreCase) &&
            !row.Party.Equals(filter.OptionOne, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!filter.OptionTwo.Equals("All Status", StringComparison.OrdinalIgnoreCase) &&
            !row.Status.Equals(filter.OptionTwo, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (filter.FromDate.HasValue && row.Date.Date < filter.FromDate.Value.Date)
        {
            return false;
        }

        if (filter.ToDate.HasValue && row.Date.Date > filter.ToDate.Value.Date)
        {
            return false;
        }

        return true;
    }

    private PurchaseRow MapPurchaseRow(DataRow row)
    {
        var documentNo = ReportDataHelper.ReadText(row, "purchaseNo");
        var invoiceNo = ReportDataHelper.ReadText(row, "referenceInvoiceNo");
        var total = ReportDataHelper.ReadDecimal(row, "grandTotal");
        var paid = ReportDataHelper.ReadDecimal(row, "paymentAmount");
        var status = LoadRefundedBills().Contains(documentNo)
            ? "Refunded"
            : ReportDataHelper.ReadText(row, "paymentStatus", "Unpaid");
        var date = ReportDataHelper.ReadDate(row, "purchaseDate") ?? DateTime.Today;

        return new PurchaseRow
        {
            DocumentNo = documentNo,
            InvoiceNo = invoiceNo,
            Party = ReportDataHelper.ReadText(row, "supplier"),
            Date = date,
            DateDisplay = ReportDataHelper.FormatTransactionDateTime(date),
            Total = total,
            Paid = paid,
            Balance = Math.Max(total - paid, 0),
            Status = status
        };
    }

    private HashSet<string> LoadRefundedBills()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        var table = _recordStore.Load(schema);
        return table.Rows.Cast<DataRow>()
            .Select(row => ReportDataHelper.ReadText(row, "referenceBill"))
            .Where(bill => !string.IsNullOrWhiteSpace(bill))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private DataTable LoadPurchasesTable()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        return _recordStore.Load(schema);
    }

    private sealed class PurchaseRow
    {
        public string DocumentNo { get; init; } = string.Empty;
        public string InvoiceNo { get; init; } = string.Empty;
        public string Party { get; init; } = string.Empty;
        public DateTime Date { get; init; }
        public string DateDisplay { get; init; } = string.Empty;
        public decimal Total { get; init; }
        public decimal Paid { get; init; }
        public decimal Balance { get; init; }
        public string Status { get; init; } = string.Empty;
    }
}
