using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class ReportsHostView : UserControl
{
    private PurchaseReportService? _purchaseService;
    private CustomerReportService? _customerService;
    private SupplierReportService? _supplierService;
    private StockReportService? _stockService;
    private ProductReportService? _productService;
    private FinancialReportService? _financialService;

    public ReportsHostView()
    {
        InitializeComponent();
    }

    public void Initialize(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        SalesReportView.Initialize(recordStore, lineStore, schemaCatalog);

        _purchaseService = new PurchaseReportService(recordStore, lineStore, schemaCatalog);
        _customerService = new CustomerReportService(recordStore, schemaCatalog);
        _supplierService = new SupplierReportService(recordStore, schemaCatalog);
        _stockService = new StockReportService(recordStore, schemaCatalog);
        _productService = new ProductReportService(recordStore, lineStore, schemaCatalog);
        _financialService = new FinancialReportService(recordStore, schemaCatalog);

        PurchaseReportView.Configure(CreatePurchaseConfiguration());
        CustomerReportView.Configure(CreateCustomerConfiguration());
        SupplierReportView.Configure(CreateSupplierConfiguration());
        StockReportView.Configure(CreateStockConfiguration());
        ProductReportView.Configure(CreateProductConfiguration());
        FinancialReportView.Initialize(_financialService);
    }

    public void ShowReport(string moduleId)
    {
        HideAll();
        switch (moduleId.ToLowerInvariant())
        {
            case "reports-sales":
                SalesReportView.Visibility = Visibility.Visible;
                SalesReportView.RefreshReport();
                break;
            case "reports-purchases":
                PurchaseReportView.Visibility = Visibility.Visible;
                PurchaseReportView.RefreshReport();
                break;
            case "reports-customers":
                CustomerReportView.Visibility = Visibility.Visible;
                CustomerReportView.RefreshReport();
                break;
            case "reports-suppliers":
                SupplierReportView.Visibility = Visibility.Visible;
                SupplierReportView.RefreshReport();
                break;
            case "reports-stock":
                StockReportView.Visibility = Visibility.Visible;
                StockReportView.RefreshReport();
                break;
            case "reports-products":
                ProductReportView.Visibility = Visibility.Visible;
                ProductReportView.RefreshReport();
                break;
            case "reports-financial":
                FinancialReportView.Visibility = Visibility.Visible;
                FinancialReportView.ShowHub();
                break;
            default:
                break;
        }
    }

    public void HideAll()
    {
        SalesReportView.Visibility = Visibility.Collapsed;
        PurchaseReportView.Visibility = Visibility.Collapsed;
        CustomerReportView.Visibility = Visibility.Collapsed;
        SupplierReportView.Visibility = Visibility.Collapsed;
        StockReportView.Visibility = Visibility.Collapsed;
        ProductReportView.Visibility = Visibility.Collapsed;
        FinancialReportView.Visibility = Visibility.Collapsed;
    }

    private TabularReportConfiguration CreatePurchaseConfiguration() => new()
    {
        ReportTitle = "Purchase Reports",
        DefaultViewMode = "Summary",
        ViewModes =
        [
            ("Summary", "Summary"),
            ("BySupplier", "By Supplier"),
            ("ByProduct", "By Product")
        ],
        ShowOptionOne = true,
        OptionOneLabel = "Supplier",
        OptionOneItems = _purchaseService!.LoadSupplierOptions(),
        ShowOptionTwo = true,
        OptionTwoLabel = "Payment Status",
        OptionTwoItems = ["All Status", "Unpaid", "Partial", "Paid", "Refunded"],
        ShowDateRange = true,
        BuildReport = (filter, mode) => _purchaseService!.Build(mode, filter)
    };

    private TabularReportConfiguration CreateCustomerConfiguration() => new()
    {
        ReportTitle = "Customer Reports",
        DefaultViewMode = "Summary",
        QuickActions =
        [
            ("Receivables", "Receivables"),
            ("Aging", "Aging")
        ],
        ShowDateRange = true,
        BuildReport = (filter, mode) => _customerService!.Build(mode, filter),
        OnRowActivate = (row, filter) =>
        {
            if (row.Tag is not string customerName)
            {
                return;
            }

            var ledgerRows = _customerService!.BuildLedgerRows(customerName, filter);
            var ledgerColumns = new[]
            {
                new ReportColumnDefinition { Header = "Invoice No", BindingPath = nameof(ReportTableRow.Col2), Width = 140 },
                new ReportColumnDefinition { Header = "Date", BindingPath = nameof(ReportTableRow.Col3), Width = 120 },
                new ReportColumnDefinition { Header = "Total", BindingPath = nameof(ReportTableRow.Col4), Width = 110, StringFormat = "N2" },
                new ReportColumnDefinition { Header = "Paid", BindingPath = nameof(ReportTableRow.Col5), Width = 110, StringFormat = "N2" },
                new ReportColumnDefinition { Header = "Balance", BindingPath = nameof(ReportTableRow.Col6), Width = 110, StringFormat = "N2" },
                new ReportColumnDefinition { Header = "Status", BindingPath = nameof(ReportTableRow.Col7), Width = 100 }
            };
            var window = new LedgerWindow("Customer", customerName, ledgerRows, ledgerColumns)
            {
                Owner = Window.GetWindow(this)
            };
            window.ShowDialog();
        }
    };

    private TabularReportConfiguration CreateSupplierConfiguration() => new()
    {
        ReportTitle = "Supplier Reports",
        DefaultViewMode = "Summary",
        QuickActions =
        [
            ("Payables", "Payables"),
            ("Aging", "Aging")
        ],
        ShowDateRange = true,
        BuildReport = (filter, mode) => _supplierService!.Build(mode, filter),
        OnRowActivate = (row, filter) =>
        {
            if (row.Tag is not string supplierName)
            {
                return;
            }

            var ledgerRows = _supplierService!.BuildLedgerRows(supplierName, filter);
            var ledgerColumns = new[]
            {
                new ReportColumnDefinition { Header = "Purchase No", BindingPath = nameof(ReportTableRow.Col2), Width = 140 },
                new ReportColumnDefinition { Header = "Date", BindingPath = nameof(ReportTableRow.Col3), Width = 120 },
                new ReportColumnDefinition { Header = "Total", BindingPath = nameof(ReportTableRow.Col4), Width = 110, StringFormat = "N2" },
                new ReportColumnDefinition { Header = "Paid", BindingPath = nameof(ReportTableRow.Col5), Width = 110, StringFormat = "N2" },
                new ReportColumnDefinition { Header = "Balance", BindingPath = nameof(ReportTableRow.Col6), Width = 110, StringFormat = "N2" },
                new ReportColumnDefinition { Header = "Status", BindingPath = nameof(ReportTableRow.Col7), Width = 100 }
            };
            var window = new LedgerWindow("Supplier", supplierName, ledgerRows, ledgerColumns)
            {
                Owner = Window.GetWindow(this)
            };
            window.ShowDialog();
        }
    };

    private TabularReportConfiguration CreateStockConfiguration() => new()
    {
        ReportTitle = "Stock Reports",
        DefaultViewMode = "Current",
        QuickActions =
        [
            ("Movement", "Movement"),
            ("Valuation", "Valuation"),
            ("LowStock", "Low Stock")
        ],
        ShowOptionOne = true,
        OptionOneLabel = "Location",
        OptionOneItems = _stockService!.LoadLocationOptions(),
        ShowOptionTwo = true,
        OptionTwoLabel = "Category",
        OptionTwoItems = _stockService.LoadCategoryOptions(),
        ShowDateRange = true,
        BuildReport = (filter, mode) => _stockService.Build(mode, filter)
    };

    private TabularReportConfiguration CreateProductConfiguration() => new()
    {
        ReportTitle = "Product Reports",
        DefaultViewMode = "Summary",
        QuickActions = [("Performance", "Performance")],
        ShowOptionOne = true,
        OptionOneLabel = "Category",
        OptionOneItems = _productService!.LoadCategoryOptions(),
        ShowOptionTwo = true,
        OptionTwoLabel = "Status",
        OptionTwoItems = ["All", "Active", "Inactive"],
        ShowDateRange = true,
        BuildReport = (filter, mode) => _productService.Build(mode, filter)
    };
}
