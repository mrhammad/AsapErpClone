using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;
using AsapErpClone.Wpf.Services.Reports;

namespace AsapErpClone.Wpf.Views;

public partial class ReportsHostView : UserControl
{
    private PurchaseReportService? _purchaseService;
    private CustomerReportService? _customerService;
    private SupplierReportService? _supplierService;
    private StockReportService? _stockService;
    private ProductReportService? _productService;
    private FinancialReportService? _financialService;
    private ReportLookupService? _lookup;
    private AgeingBalanceReportService? _ageingService;
    private StockDetailReportService? _stockDetailService;
    private SalesRepresentativeReportService? _salesRepService;
    private SellPaymentReportService? _sellPaymentService;
    private PayableReceivableDetailReportService? _payableReceivableService;
    private CashFlowReportService? _cashFlowService;
    private ProductTransactionReportService? _productTransactionService;

    public ReportsHostView()
    {
        InitializeComponent();
    }

    public void Initialize(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        StockMovementLineStore movementLineStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        SalesReportView.Initialize(recordStore, lineStore, schemaCatalog);

        _lookup = new ReportLookupService(recordStore, schemaCatalog);
        _purchaseService = new PurchaseReportService(recordStore, lineStore, schemaCatalog);
        _customerService = new CustomerReportService(recordStore, schemaCatalog);
        _supplierService = new SupplierReportService(recordStore, schemaCatalog);
        _stockService = new StockReportService(recordStore, schemaCatalog);
        _productService = new ProductReportService(recordStore, lineStore, schemaCatalog);
        _financialService = new FinancialReportService(recordStore, schemaCatalog);
        _ageingService = new AgeingBalanceReportService(recordStore, schemaCatalog, _lookup);
        _stockDetailService = new StockDetailReportService(recordStore, lineStore, movementLineStore, schemaCatalog);
        _salesRepService = new SalesRepresentativeReportService(recordStore, schemaCatalog, _lookup);
        _sellPaymentService = new SellPaymentReportService(recordStore, schemaCatalog, _lookup);
        _payableReceivableService = new PayableReceivableDetailReportService(recordStore, schemaCatalog, _lookup);
        _cashFlowService = new CashFlowReportService(recordStore, schemaCatalog);
        _productTransactionService = new ProductTransactionReportService(recordStore, lineStore, schemaCatalog);

        AgeingBalanceReportView.Configure(CreateAgeingConfiguration());
        StockDetailReportView.Configure(CreateStockDetailConfiguration());
        SalesRepresentativeReportView.Configure(CreateSalesRepresentativeConfiguration());
        SellPaymentReportView.Configure(CreateSellPaymentConfiguration());
        PayableReceivableReportView.Configure(CreatePayableReceivableConfiguration());
        CashFlowReportView.Configure(CreateCashFlowConfiguration());
        ProductSalesReportView.Configure(CreateProductSalesConfiguration());
        ProductPurchaseReportView.Configure(CreateProductPurchaseConfiguration());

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
            case "reports-ageing-balances":
                AgeingBalanceReportView.Visibility = Visibility.Visible;
                AgeingBalanceReportView.RefreshReport();
                break;
            case "reports-stock-detail":
                StockDetailReportView.Visibility = Visibility.Visible;
                StockDetailReportView.RefreshReport();
                break;
            case "reports-sales-representative":
                SalesRepresentativeReportView.Visibility = Visibility.Visible;
                SalesRepresentativeReportView.RefreshReport();
                break;
            case "reports-sell-payment":
                SellPaymentReportView.Visibility = Visibility.Visible;
                SellPaymentReportView.RefreshReport();
                break;
            case "reports-payable-receivable":
                PayableReceivableReportView.Visibility = Visibility.Visible;
                PayableReceivableReportView.RefreshReport();
                break;
            case "reports-cash-flow":
                CashFlowReportView.Configure(CreateCashFlowConfiguration());
                CashFlowReportView.Visibility = Visibility.Visible;
                CashFlowReportView.RefreshReport();
                break;
            case "reports-product-sales":
                ProductSalesReportView.Visibility = Visibility.Visible;
                ProductSalesReportView.RefreshReport();
                break;
            case "reports-product-purchase":
                ProductPurchaseReportView.Visibility = Visibility.Visible;
                ProductPurchaseReportView.RefreshReport();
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
        AgeingBalanceReportView.Visibility = Visibility.Collapsed;
        StockDetailReportView.Visibility = Visibility.Collapsed;
        SalesRepresentativeReportView.Visibility = Visibility.Collapsed;
        SellPaymentReportView.Visibility = Visibility.Collapsed;
        PayableReceivableReportView.Visibility = Visibility.Collapsed;
        CashFlowReportView.Visibility = Visibility.Collapsed;
        ProductSalesReportView.Visibility = Visibility.Collapsed;
        ProductPurchaseReportView.Visibility = Visibility.Collapsed;
        PurchaseReportView.Visibility = Visibility.Collapsed;
        CustomerReportView.Visibility = Visibility.Collapsed;
        SupplierReportView.Visibility = Visibility.Collapsed;
        StockReportView.Visibility = Visibility.Collapsed;
        ProductReportView.Visibility = Visibility.Collapsed;
        FinancialReportView.Visibility = Visibility.Collapsed;
    }

    private TabularReportConfiguration CreateAgeingConfiguration() => new()
    {
        ReportTitle = "Ageing Balances Report",
        DefaultViewMode = "InvoiceDetail",
        ViewModes =
        [
            ("InvoiceDetail", "Invoice Detail"),
            ("ByLocation", "By Location")
        ],
        ShowOptionOne = true,
        OptionOneLabel = "Location",
        OptionOneItems = _lookup!.LoadLocations(),
        ShowOptionTwo = true,
        OptionTwoLabel = "Party Type",
        OptionTwoItems = _lookup.LoadContactTypeOptions(),
        ShowOptionThree = true,
        OptionThreeLabel = "Party",
        OptionThreeItems = _lookup.LoadContactsAll(),
        ShowDateRange = true,
        BuildReport = (filter, mode) => _ageingService!.Build(filter, mode)
    };

    private TabularReportConfiguration CreateStockDetailConfiguration() => new()
    {
        ReportTitle = "Stock Report",
        ShowOptionOne = true,
        OptionOneLabel = "Location",
        OptionOneItems = _lookup!.LoadLocations(),
        ShowOptionTwo = true,
        OptionTwoLabel = "Category",
        OptionTwoItems = _lookup.LoadCategories(),
        ShowOptionThree = true,
        OptionThreeLabel = "Brand",
        OptionThreeItems = _lookup.LoadBrands(),
        ShowOptionFour = true,
        OptionFourLabel = "Unit",
        OptionFourItems = _lookup.LoadUnits(),
        ShowDateRange = true,
        BuildReport = (filter, _) => _stockDetailService!.Build(filter)
    };

    private TabularReportConfiguration CreateSalesRepresentativeConfiguration() => new()
    {
        ReportTitle = "Sales Representative Report",
        ShowOptionOne = true,
        OptionOneLabel = "Sales Rep",
        OptionOneItems = _lookup!.LoadSalesRepresentatives(),
        OptionOneItemsProvider = () => _lookup.LoadSalesRepresentatives(),
        ShowOptionTwo = true,
        OptionTwoLabel = "Location",
        OptionTwoItems = _lookup.LoadLocations(),
        ShowOptionThree = true,
        OptionThreeLabel = "Client Manager",
        OptionThreeItems = _lookup.LoadClientManagers(),
        OptionThreeItemsProvider = () => _lookup.LoadClientManagers(),
        ShowDateRange = true,
        BuildReport = (filter, _) => _salesRepService!.Build(filter)
    };

    private TabularReportConfiguration CreateSellPaymentConfiguration() => new()
    {
        ReportTitle = "Sell Payment Report",
        ShowOptionOne = true,
        OptionOneLabel = "Customer",
        OptionOneItems = _lookup!.LoadCustomers(),
        ShowOptionTwo = true,
        OptionTwoLabel = "Location",
        OptionTwoItems = _lookup.LoadLocations(),
        ShowOptionThree = true,
        OptionThreeLabel = "Payment Method",
        OptionThreeItems = _lookup.LoadPaymentMethods(),
        ShowOptionFour = true,
        OptionFourLabel = "Client Manager",
        OptionFourItems = _lookup.LoadClientManagers(),
        OptionFourItemsProvider = () => _lookup.LoadClientManagers(),
        ShowDateRange = true,
        BuildReport = (filter, _) => _sellPaymentService!.Build(filter)
    };

    private TabularReportConfiguration CreatePayableReceivableConfiguration() => new()
    {
        ReportTitle = "Daily Payable / Receivable",
        ShowOptionOne = true,
        OptionOneLabel = "Customer / Supplier",
        OptionOneItems = _lookup!.LoadContactsAll(),
        ShowOptionTwo = true,
        OptionTwoLabel = "Status",
        OptionTwoItems = _lookup.LoadPayableReceivableStatuses(),
        ShowDateRange = true,
        BuildReport = (filter, _) => _payableReceivableService!.Build(filter)
    };

    private TabularReportConfiguration CreateCashFlowConfiguration() => new()
    {
        ReportTitle = "Cash Flow Report",
        ShowOptionOne = true,
        OptionOneLabel = "Account",
        OptionOneItemsProvider = () => _lookup!.LoadPaymentAccounts(),
        OptionOneItems = _lookup!.LoadPaymentAccounts(),
        ShowOptionTwo = true,
        OptionTwoLabel = "Location",
        OptionTwoItems = _lookup.LoadLocations(),
        ShowOptionFour = true,
        OptionFourLabel = "Transaction Type",
        OptionFourItems = _lookup.LoadTransactionTypes(),
        ShowDateRange = true,
        BuildReport = (filter, _) => _cashFlowService!.Build(filter)
    };

    private TabularReportConfiguration CreateProductSalesConfiguration() => new()
    {
        ReportTitle = "Product Sales Report",
        ShowOptionTwo = true,
        OptionTwoLabel = "Customer",
        OptionTwoItems = _lookup!.LoadCustomers(),
        ShowOptionThree = true,
        OptionThreeLabel = "Location",
        OptionThreeItems = _lookup.LoadLocations(),
        ShowOptionFour = true,
        OptionFourLabel = "Category",
        OptionFourItems = _lookup.LoadCategories(),
        ShowDateRange = true,
        BuildReport = (filter, _) => _productTransactionService!.BuildSales(filter)
    };

    private TabularReportConfiguration CreateProductPurchaseConfiguration() => new()
    {
        ReportTitle = "Product Purchase Report",
        ShowOptionTwo = true,
        OptionTwoLabel = "Supplier",
        OptionTwoItems = _lookup!.LoadSuppliers(),
        ShowOptionThree = true,
        OptionThreeLabel = "Location",
        OptionThreeItems = _lookup.LoadLocations(),
        ShowOptionFour = true,
        OptionFourLabel = "Brand",
        OptionFourItems = _lookup.LoadBrands(),
        ShowOptionFive = true,
        OptionFiveLabel = "Purchase Order",
        OptionFiveItems = ["All"],
        ShowDateRange = true,
        BuildReport = (filter, _) => _productTransactionService!.BuildPurchases(filter)
    };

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
        ShowDatePreset = false,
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
        ShowDatePreset = false,
        ShowDateRange = true,
        BuildReport = (filter, mode) => _customerService!.Build(mode, filter),
        OnRowActivate = (row, filter) =>
        {
            if (row.Tag is not string customerName)
            {
                return;
            }

            var ledger = _customerService!.BuildLedgerRows(customerName, filter);
            OpenLedger("Customer", customerName, ledger,
            [
                new() { Header = "Invoice No", BindingPath = nameof(ReportTableRow.Col2), Width = 140 },
                new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col3), Width = 120 },
                new() { Header = "Total", BindingPath = nameof(ReportTableRow.Col4), Width = 110, StringFormat = "N2" },
                new() { Header = "Paid", BindingPath = nameof(ReportTableRow.Col5), Width = 110, StringFormat = "N2" },
                new() { Header = "Balance", BindingPath = nameof(ReportTableRow.Col6), Width = 110, StringFormat = "N2" },
                new() { Header = "Status", BindingPath = nameof(ReportTableRow.Col7), Width = 100 }
            ]);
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
        ShowDatePreset = false,
        ShowDateRange = true,
        BuildReport = (filter, mode) => _supplierService!.Build(mode, filter),
        OnRowActivate = (row, filter) =>
        {
            if (row.Tag is not string supplierName)
            {
                return;
            }

            var ledger = _supplierService!.BuildLedgerRows(supplierName, filter);
            OpenLedger("Supplier", supplierName, ledger,
            [
                new() { Header = "Purchase No", BindingPath = nameof(ReportTableRow.Col2), Width = 140 },
                new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col3), Width = 120 },
                new() { Header = "Total", BindingPath = nameof(ReportTableRow.Col4), Width = 110, StringFormat = "N2" },
                new() { Header = "Paid", BindingPath = nameof(ReportTableRow.Col5), Width = 110, StringFormat = "N2" },
                new() { Header = "Balance", BindingPath = nameof(ReportTableRow.Col6), Width = 110, StringFormat = "N2" },
                new() { Header = "Status", BindingPath = nameof(ReportTableRow.Col7), Width = 100 }
            ]);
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
        ShowDatePreset = false,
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
        ShowDatePreset = false,
        ShowOptionOne = true,
        OptionOneLabel = "Category",
        OptionOneItems = _productService!.LoadCategoryOptions(),
        ShowOptionTwo = true,
        OptionTwoLabel = "Status",
        OptionTwoItems = ["All", "Active", "Inactive"],
        ShowDateRange = true,
        BuildReport = (filter, mode) => _productService.Build(mode, filter)
    };

    private void OpenLedger(string partyLabel, string partyName, IReadOnlyList<ReportTableRow> rows, IReadOnlyList<ReportColumnDefinition> columns)
    {
        var window = new LedgerWindow(partyLabel, partyName, rows, columns)
        {
            Owner = Window.GetWindow(this)
        };
        ModelessDialogRunner.Show(window);
    }
}
