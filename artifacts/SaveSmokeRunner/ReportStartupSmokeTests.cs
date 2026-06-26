using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;
using AsapErpClone.Wpf.Services.Reports;

namespace SaveSmokeRunner;

internal static class ReportStartupSmokeTests
{
    public static IReadOnlyList<string> RunAll(
        JsonRecordStore store,
        DocumentLineStore lineStore,
        StockMovementLineStore movementLineStore,
        ModuleSchemaCatalog catalog)
    {
        var failures = new List<string>();
        var lookup = new ReportLookupService(store, catalog);
        var filter = new DateRangeFilter
        {
            DatePreset = "This Month",
            OptionOne = "All",
            OptionTwo = "All",
            OptionThree = "All",
            OptionFour = "All",
            OptionFive = "All"
        };

        Run(failures, "ageing-balance", () => new AgeingBalanceReportService(store, catalog, lookup).Build(filter, "InvoiceDetail"));
        Run(failures, "stock-detail", () => new StockDetailReportService(store, lineStore, movementLineStore, catalog).Build(filter));
        Run(failures, "sales-representative", () => new SalesRepresentativeReportService(store, catalog, lookup).Build(filter));
        Run(failures, "sell-payment", () => new SellPaymentReportService(store, catalog, lookup).Build(filter));
        Run(failures, "payable-receivable", () => new PayableReceivableDetailReportService(store, catalog, lookup).Build(filter));
        Run(failures, "cash-flow", () => new CashFlowReportService(store, catalog).Build(filter));
        Run(failures, "product-sales", () => new ProductTransactionReportService(store, lineStore, catalog).BuildSales(filter));
        Run(failures, "product-purchase", () => new ProductTransactionReportService(store, lineStore, catalog).BuildPurchases(filter));
        Run(failures, "purchase-report", () => new PurchaseReportService(store, lineStore, catalog).Build("Summary", filter));
        Run(failures, "customer-report", () => new CustomerReportService(store, catalog).Build("Summary", filter));
        Run(failures, "supplier-report", () => new SupplierReportService(store, catalog).Build("Summary", filter));
        Run(failures, "stock-report", () => new StockReportService(store, catalog).Build("Summary", filter));
        Run(failures, "product-report", () => new ProductReportService(store, lineStore, catalog).Build("Summary", filter));
        Run(failures, "sales-report", () =>
        {
            var service = new SalesReportService(store, lineStore, catalog);
            _ = service.BuildReport(SalesReportViewMode.Summary, new SalesReportFilter());
        });

        foreach (var failure in failures)
        {
            Console.WriteLine($"[FAIL] report-startup/{failure}");
        }

        foreach (var name in EnumeratePassedReports(failures))
        {
            Console.WriteLine($"[OK] report-startup/{name}");
        }

        return failures;
    }

    private static IEnumerable<string> EnumeratePassedReports(IReadOnlyList<string> failures)
    {
        var failed = failures
            .Select(item => item.Split(':', 2)[0])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[]
                 {
                     "ageing-balance", "stock-detail", "sales-representative", "sell-payment",
                     "payable-receivable", "cash-flow", "product-sales", "product-purchase",
                     "purchase-report", "customer-report", "supplier-report", "stock-report",
                     "product-report", "sales-report"
                 })
        {
            if (!failed.Contains(name))
            {
                yield return name;
            }
        }
    }

    private static void Run(List<string> failures, string name, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            failures.Add($"{name}: {ex.Message}");
        }
    }
}
