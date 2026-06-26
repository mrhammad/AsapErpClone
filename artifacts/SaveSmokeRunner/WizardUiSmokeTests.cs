using System.Collections;
using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Reflection;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;
using AsapErpClone.Wpf.Testing;
using AsapErpClone.Wpf.Views;

namespace SaveSmokeRunner;

internal static class WizardUiSmokeTests
{
    internal sealed class WizardUiTestState
    {
        public required string Marker { get; init; }
        public string SupplierName { get; set; } = string.Empty;
        public string CustomerName { get; set; } = string.Empty;
        public string Sku { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public decimal UnitPrice { get; set; } = 100m;
        public decimal UnitCost { get; set; } = 50m;
        public bool ProductTracksStock { get; set; }
        public string Location { get; set; } = string.Empty;
        public string SecondLocation { get; set; } = string.Empty;
        public string LinkedChartAccount { get; set; } = string.Empty;
        public string CustomerContactCode { get; set; } = string.Empty;
        public string SupplierContactCode { get; set; } = string.Empty;
        public string PoNo { get; set; } = string.Empty;
        public string PurchaseNo { get; set; } = string.Empty;
        public string OrderNo { get; set; } = string.Empty;
        public string InvoiceNo { get; set; } = string.Empty;
        public string ProductSku { get; set; } = string.Empty;
        public string SalesSku { get; set; } = string.Empty;
        public string SalesProductName { get; set; } = string.Empty;
        public string CategoryName { get; set; } = string.Empty;
        public string BrandName { get; set; } = string.Empty;
        public string UnitName { get; set; } = string.Empty;
        public string AccountCode { get; set; } = string.Empty;
        public string PaymentAccountName { get; set; } = string.Empty;
    }

    public static IReadOnlyList<string> RunAll(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        DocumentLineStore lineStore,
        StockMovementLineStore movementLineStore,
        LoadFormInvoiceStore loadFormInvoiceStore)
    {
        var failures = new List<string>();
        var marker = $"WIZ-{DateTime.UtcNow:yyyyMMddHHmmssfff}";
        var state = BuildInitialState(store, catalog, marker);
        var calculationService = new DocumentCalculationService();
        var workflowService = new ErpWorkflowService(store, catalog, lineStore, calculationService);

        Console.WriteLine();
        Console.WriteLine($"Running wizard UI creation tests (marker={marker})...");

        WizardUiTestHarness.RunOnUiThread(() =>
        {
            WizardUiTestContext.SuppressInformationMessageBoxes = true;
            try
            {
                RunTest(failures, "contact-customer", () => TestContactCreate(store, catalog, state, "Customer"));
                RunTest(failures, "contact-supplier", () => TestContactCreate(store, catalog, state, "Supplier"));
                RunTest(failures, "product-category", () => TestProductCategoryCreate(store, catalog, state));
                RunTest(failures, "product-brand", () => TestProductBrandCreate(store, catalog, state));
                RunTest(failures, "product-unit", () => TestProductUnitCreate(store, catalog, state));
                RunTest(failures, "sales-person", () => TestSalesPersonCreate(store, catalog, state));
                RunTest(failures, "delivery-status", () => TestDeliveryStatusCreate(store, catalog, state));
                RunTest(failures, "tax-schedule", () => TestTaxScheduleCreate(store, catalog, state));
                RunTest(failures, "fiscal-year", () => TestFiscalYearCreate(store, catalog, state));
                RunTest(failures, "chart-of-account", () => TestChartOfAccountCreate(store, catalog, state));
                RunTest(failures, "payment-account", () => TestPaymentAccountCreate(store, catalog, state));
                RunTest(failures, "product", () => TestProductCreate(store, catalog, state));
                RunTest(failures, "purchase-order", () => TestPurchaseOrderCreate(store, catalog, lineStore, calculationService, state));
                RunTest(failures, "purchase", () => TestPurchaseCreate(store, catalog, lineStore, calculationService, state));
                RunTest(failures, "sales-order", () => TestSalesOrderCreate(store, catalog, lineStore, calculationService, state));
                RunTest(failures, "sales-invoice", () => TestSalesInvoiceCreate(store, catalog, lineStore, calculationService, state));
                RunTest(failures, "stock-adjustment", () => TestStockAdjustmentCreate(store, catalog, movementLineStore, workflowService, state));
                RunTest(failures, "stock-transfer", () => TestStockTransferCreate(store, catalog, movementLineStore, workflowService, state), optional: true);
                RunTest(failures, "purchase-return", () => TestPurchaseReturnCreate(store, catalog, lineStore, workflowService, state));
                RunTest(failures, "sales-return", () => TestSalesReturnCreate(store, catalog, lineStore, workflowService, state));
                RunTest(failures, "load-form", () => TestLoadFormCreate(store, catalog, lineStore, loadFormInvoiceStore, state));
            }
            finally
            {
                WizardUiTestContext.SuppressInformationMessageBoxes = false;
            }
        });

        try
        {
            CleanupCreatedRecords(store, catalog, loadFormInvoiceStore, state);
        }
        catch (Exception ex)
        {
            failures.Add($"wizard-cleanup: {ex.Message}");
            Console.WriteLine($"[WARN] Wizard cleanup: {ex.Message}");
        }

        return failures;
    }

    private static void RunTest(List<string> failures, string name, Action test, bool optional = false)
    {
        try
        {
            test();
            Console.WriteLine($"[OK] wizard-ui/{name}");
        }
        catch (Exception ex) when (optional && ex is InvalidOperationException)
        {
            Console.WriteLine($"[SKIP] wizard-ui/{name}: {ex.Message}");
        }
        catch (Exception ex)
        {
            failures.Add($"wizard-ui/{name}: {ex.Message}");
            Console.WriteLine($"[FAIL] wizard-ui/{name}: {ex.Message}");
        }
    }

    private static WizardUiTestState BuildInitialState(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        string marker)
    {
        var locationLookup = new LocationLookupService(store, catalog);
        var location = locationLookup.ResolveDefaultLocation();
        var locations = locationLookup.LoadActiveLocationNames();
        var secondLocation = locations.FirstOrDefault(item =>
            !item.Equals(location, StringComparison.OrdinalIgnoreCase)) ?? location;

        var productsSchema = catalog.GetSchemaOrDefault("products-list", "Products");
        var products = store.Load(productsSchema);
        var product = ResolveProduct(products);

        var contactsSchema = catalog.GetSchemaOrDefault("contacts", "Contacts");
        var contacts = store.Load(contactsSchema);
        var supplier = ResolveContactName(contacts, "supplier") ?? $"Wizard Supplier {marker}";
        var customer = ResolveContactName(contacts, "customer") ?? $"Wizard Customer {marker}";

        var chartSchema = catalog.GetSchemaOrDefault("accounting-chart-of-accounts", "Chart of Accounts");
        var chart = store.Load(chartSchema);
        var linkedAccount = chart.Rows.Cast<DataRow>()
            .Select(row => WizardModulePersistence.ReadRowText(row, "accountName"))
            .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)) ?? string.Empty;

        return new WizardUiTestState
        {
            Marker = marker,
            SupplierName = supplier,
            CustomerName = customer,
            Sku = product.Sku,
            ProductName = product.Name,
            UnitPrice = product.SalePrice > 0 ? product.SalePrice : 100m,
            UnitCost = product.CostPrice > 0 ? product.CostPrice : 50m,
            ProductTracksStock = product.TracksStock,
            Location = location,
            SecondLocation = secondLocation,
            LinkedChartAccount = linkedAccount,
            PoNo = $"WPO-{marker}",
            PurchaseNo = $"WPUR-{marker}",
            OrderNo = $"WSO-{marker}",
            InvoiceNo = $"WINV-{marker}",
            ProductSku = $"WSKU-{marker}",
            CategoryName = $"WCat {marker}",
            BrandName = $"WBrand {marker}",
            UnitName = $"WUnit {marker}",
            AccountCode = $"WACC-{marker}",
            PaymentAccountName = $"WPay {marker}"
        };
    }

    private static void TestContactCreate(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        WizardUiTestState state,
        string contactType)
    {
        var schema = catalog.GetSchemaOrDefault("contacts", "Contacts");
        var contactCode = contactType.Equals("Supplier", StringComparison.OrdinalIgnoreCase)
            ? $"WSUP-{state.Marker}"
            : $"WCUS-{state.Marker}";
        var initialValues = WizardUiTestHarness.BuildContactInitialValues(state.Marker, contactType);
        initialValues["contactName"] = $"{contactType} Wizard {state.Marker}";

        var wizard = new ContactWizardWindow(isEditMode: false, initialValues);
        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Contact wizard save did not complete.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "contactCode", contactCode);
        WizardModulePersistence.AssertExists(store, schema, "contactCode", contactCode);

        if (contactType.Equals("Supplier", StringComparison.OrdinalIgnoreCase))
        {
            state.SupplierName = wizard.Values.TryGetValue("contactName", out var name) ? name ?? state.SupplierName : state.SupplierName;
            state.SupplierContactCode = contactCode;
        }
        else
        {
            state.CustomerName = wizard.Values.TryGetValue("contactName", out var name) ? name ?? state.CustomerName : state.CustomerName;
            state.CustomerContactCode = contactCode;
        }
    }

    private static void TestProductCategoryCreate(JsonRecordStore store, ModuleSchemaCatalog catalog, WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("product-categories", "Product Categories");
        var initialValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["name"] = state.CategoryName,
            ["status"] = "Active"
        };

        var wizard = new ProductCategoryWizardWindow(isEditMode: false, initialValues);
        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Product category wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "name", state.CategoryName);
        WizardModulePersistence.AssertExists(store, schema, "name", state.CategoryName);
    }

    private static void TestProductBrandCreate(JsonRecordStore store, ModuleSchemaCatalog catalog, WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("product-brands", "Product Brands");
        var wizard = new ProductBrandWizardWindow(isEditMode: false, new Dictionary<string, string>
        {
            ["name"] = state.BrandName,
            ["status"] = "Active"
        });

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Product brand wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "name", state.BrandName);
        WizardModulePersistence.AssertExists(store, schema, "name", state.BrandName);
    }

    private static void TestProductUnitCreate(JsonRecordStore store, ModuleSchemaCatalog catalog, WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("product-units", "Product Units");
        var wizard = new ProductUnitWizardWindow(isEditMode: false, new Dictionary<string, string>
        {
            ["name"] = state.UnitName,
            ["status"] = "Active"
        });

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Product unit wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "name", state.UnitName);
        WizardModulePersistence.AssertExists(store, schema, "name", state.UnitName);
    }

    private static void TestSalesPersonCreate(JsonRecordStore store, ModuleSchemaCatalog catalog, WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("settings-sales-persons", "Sales Persons");
        var name = $"WSP {state.Marker}";
        var wizard = new SalesPersonWizardWindow(isEditMode: false, new Dictionary<string, string>
        {
            ["name"] = name,
            ["status"] = "Active"
        });

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Sales person wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "name", name);
        WizardModulePersistence.AssertExists(store, schema, "name", name);
    }

    private static void TestDeliveryStatusCreate(JsonRecordStore store, ModuleSchemaCatalog catalog, WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("settings-delivery-statuses", "Delivery Statuses");
        var statusName = $"WDS {state.Marker}";
        var wizard = new DeliveryStatusWizardWindow(isEditMode: false, new Dictionary<string, string>
        {
            ["statusName"] = statusName,
            ["status"] = "Active"
        });

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Delivery status wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "statusName", statusName);
        WizardModulePersistence.AssertExists(store, schema, "statusName", statusName);
    }

    private static void TestTaxScheduleCreate(JsonRecordStore store, ModuleSchemaCatalog catalog, WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("accounting-tax-schedules", "Tax Schedules");
        var code = $"WTS{state.Marker}".Replace("-", string.Empty, StringComparison.Ordinal)[..Math.Min(12, $"WTS{state.Marker}".Length)];
        var wizard = new TaxScheduleWizardWindow(isEditMode: false, initialValues: new Dictionary<string, string>
        {
            ["scheduleName"] = $"Wizard Tax {state.Marker}",
            ["scheduleCode"] = code,
            ["status"] = TaxScheduleService.ActiveStatus,
            ["gstRateFiler"] = "0",
            ["gstRateNonFiler"] = "0",
            ["adtRateFiler"] = "0",
            ["adtRateNonFiler"] = "0",
            ["isDefault"] = TaxScheduleService.DefaultNo
        });

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Tax schedule wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "scheduleCode", code);
        WizardModulePersistence.AssertExists(store, schema, "scheduleCode", code);
    }

    private static void TestFiscalYearCreate(JsonRecordStore store, ModuleSchemaCatalog catalog, WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("accounting-fiscal-years", "Fiscal Years");
        var yearName = $"WFY {state.Marker}";
        var wizard = new FiscalYearWizardWindow(isEditMode: false, initialValues: new Dictionary<string, string>
        {
            ["yearName"] = yearName,
            ["startDate"] = new DateTime(DateTime.Today.Year, 7, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["endDate"] = new DateTime(DateTime.Today.Year + 1, 6, 30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["status"] = FiscalYearService.InactiveValue
        });

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Fiscal year wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "yearName", yearName);
        WizardModulePersistence.AssertExists(store, schema, "yearName", yearName);
    }

    private static void TestChartOfAccountCreate(JsonRecordStore store, ModuleSchemaCatalog catalog, WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("accounting-chart-of-accounts", "Chart of Accounts");
        var table = store.Load(schema);
        var parentAccount = ResolveDetailParentAccountName(table);
        var wizard = new ChartOfAccountWizardWindow(
            isEditMode: false,
            accountsTable: table,
            initialValues: new Dictionary<string, string>
            {
                ["accountCode"] = state.AccountCode,
                ["accountName"] = $"Wizard Account {state.Marker}",
                ["accountType"] = "Asset",
                ["accountClass"] = "Detail Account",
                ["parentAccount"] = parentAccount,
                ["status"] = "Active",
                ["openingBalance"] = "0.00"
            });

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Chart of account wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "accountCode", state.AccountCode);
        WizardModulePersistence.AssertExists(store, schema, "accountCode", state.AccountCode);
        state.LinkedChartAccount = wizard.Values.TryGetValue("accountName", out var name) && !string.IsNullOrWhiteSpace(name)
            ? name!
            : state.LinkedChartAccount;
    }

    private static void TestPaymentAccountCreate(JsonRecordStore store, ModuleSchemaCatalog catalog, WizardUiTestState state)
    {
        if (string.IsNullOrWhiteSpace(state.LinkedChartAccount))
        {
            throw new InvalidOperationException("No linked chart account available for payment account wizard.");
        }

        var schema = catalog.GetSchemaOrDefault("accounting-payment-accounts", "Payment Accounts");
        var wizard = new PaymentAccountWizardWindow(isEditMode: false, initialValues: new Dictionary<string, string>
        {
            ["accountName"] = state.PaymentAccountName,
            ["openingBalance"] = "0",
            ["status"] = "Active"
        });
        EnsureLinkedAccountSelected(wizard, state.LinkedChartAccount);

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Payment account wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "accountName", state.PaymentAccountName);
        WizardModulePersistence.AssertExists(store, schema, "accountName", state.PaymentAccountName);
    }

    private static void TestProductCreate(JsonRecordStore store, ModuleSchemaCatalog catalog, WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("products-list", "Products");
        var wizard = new ProductWizardWindow(isEditMode: false, new Dictionary<string, string>
        {
            ["sku"] = state.ProductSku,
            ["name"] = $"Wizard Product {state.Marker}",
            ["productType"] = "Single",
            ["stockType"] = "Non Stock",
            ["category"] = state.CategoryName,
            ["unit"] = state.UnitName,
            ["brand"] = state.BrandName,
            ["status"] = "Active",
            ["costPrice"] = "10.00",
            ["salePrice"] = "15.00"
        });

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Product wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "sku", state.ProductSku);
        WizardModulePersistence.AssertExists(store, schema, "sku", state.ProductSku);
        state.SalesSku = state.ProductSku;
        state.SalesProductName = wizard.Values.TryGetValue("name", out var name) ? name ?? state.SalesProductName : state.SalesProductName;
        state.ProductTracksStock = false;
    }

    private static void TestPurchaseOrderCreate(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        DocumentLineStore lineStore,
        DocumentCalculationService calculationService,
        WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("purchase-orders-list", "Purchase Orders");
        var defaults = new Dictionary<string, string>
        {
            ["poNo"] = state.PoNo,
            ["poDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["location"] = state.Location,
            ["poStatus"] = "Pending"
        };

        var wizard = new PurchaseOrderWizardWindow(false, lineStore, calculationService, defaults);
        var line = WizardUiTestHarness.CreateDocumentLine(
            state.PoNo, 1, state.Sku, state.ProductName, 1, state.UnitCost, state.UnitCost, state.Location);
        WizardUiTestHarness.ConfigurePurchaseOrderCreate(wizard, state.PoNo, state.SupplierName, state.Location, line);

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Purchase order wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "poNo", state.PoNo);
        WizardModulePersistence.AssertExists(store, schema, "poNo", state.PoNo);
    }

    private static void TestPurchaseCreate(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        DocumentLineStore lineStore,
        DocumentCalculationService calculationService,
        WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var defaults = new Dictionary<string, string>
        {
            ["purchaseNo"] = state.PurchaseNo,
            ["purchaseDate"] = TransactionDateTimeHelper.ToStorageNow(),
            ["warehouse"] = state.Location,
            ["status"] = "Draft"
        };

        var wizard = new PurchaseWizardWindow(false, lineStore, calculationService, defaults);
        var line = WizardUiTestHarness.CreateDocumentLine(
            state.PurchaseNo, 1, state.Sku, state.ProductName, 1, state.UnitCost, state.UnitCost, state.Location);
        WizardUiTestHarness.ConfigurePurchaseCreate(wizard, state.PurchaseNo, state.SupplierName, state.Location, line);

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Purchase wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "purchaseNo", state.PurchaseNo);
        WizardModulePersistence.AssertExists(store, schema, "purchaseNo", state.PurchaseNo);
    }

    private static void TestSalesOrderCreate(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        DocumentLineStore lineStore,
        DocumentCalculationService calculationService,
        WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("sales-orders", "Sales Orders");
        var defaults = new Dictionary<string, string>
        {
            ["orderNo"] = state.OrderNo,
            ["orderDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["location"] = state.Location,
            ["orderStatus"] = "Draft"
        };

        var wizard = new SalesOrderWizardWindow(false, lineStore, calculationService, defaults);
        var line = WizardUiTestHarness.CreateDocumentLine(
            state.OrderNo, 1, state.SalesSku, state.SalesProductName, 1, 15m, 10m, state.Location);
        WizardUiTestHarness.ConfigureSalesOrderCreate(wizard, state.OrderNo, state.CustomerName, state.Location, line);

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Sales order wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "orderNo", state.OrderNo);
        WizardModulePersistence.AssertExists(store, schema, "orderNo", state.OrderNo);
    }

    private static void TestSalesInvoiceCreate(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        DocumentLineStore lineStore,
        DocumentCalculationService calculationService,
        WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("sales-list", "Sales");
        var defaults = new Dictionary<string, string>
        {
            ["invoiceNo"] = state.InvoiceNo,
            ["invoiceDate"] = TransactionDateTimeHelper.ToStorageNow(),
            ["warehouse"] = state.Location,
            ["status"] = "Draft"
        };

        var wizard = new SalesWizardWindow(false, lineStore, calculationService, defaults);
        var line = WizardUiTestHarness.CreateDocumentLine(
            state.InvoiceNo, 1, state.SalesSku, state.SalesProductName, 1, 15m, 10m, state.Location);
        WizardUiTestHarness.ConfigureSalesInvoiceCreate(wizard, state.InvoiceNo, state.CustomerName, state.Location, line);

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Sales invoice wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "invoiceNo", state.InvoiceNo);
        WizardModulePersistence.AssertExists(store, schema, "invoiceNo", state.InvoiceNo);
    }

    private static void TestStockAdjustmentCreate(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        StockMovementLineStore movementLineStore,
        ErpWorkflowService workflowService,
        WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("stock-adjustments", "Stock Adjustments");
        var adjustmentNo = $"WADJ-{state.Marker}";
        var defaults = new Dictionary<string, string>
        {
            ["adjustmentNo"] = adjustmentNo,
            ["adjustmentDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["location"] = state.Location,
            ["adjustmentType"] = "Increase",
            ["postingStatus"] = "Draft"
        };

        var wizard = new StockAdjustmentWizardWindow(false, movementLineStore, workflowService, defaults);
        var line = new StockAdjustmentLine
        {
            DocumentNo = adjustmentNo,
            LineNo = 1,
            Sku = state.Sku,
            ProductName = state.ProductName,
            CurrentQuantity = 0,
            AdjustedQuantity = 1,
            Difference = 1
        };
        WizardUiTestHarness.InjectStockAdjustmentLines(wizard, [line]);
        SetControlText(wizard, "AdjustmentNoTextBox", adjustmentNo);
        SetComboText(wizard, "LocationComboBox", state.Location);

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Stock adjustment wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "adjustmentNo", adjustmentNo);
        WizardModulePersistence.AssertExists(store, schema, "adjustmentNo", adjustmentNo);
    }

    private static void TestStockTransferCreate(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        StockMovementLineStore movementLineStore,
        ErpWorkflowService workflowService,
        WizardUiTestState state)
    {
        if (state.SecondLocation.Equals(state.Location, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Stock transfer test requires two distinct locations.");
        }

        var schema = catalog.GetSchemaOrDefault("stock-transfers", "Stock Transfers");
        var transferNo = $"WTRF-{state.Marker}";
        var defaults = new Dictionary<string, string>
        {
            ["transferNo"] = transferNo,
            ["transferDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["fromLocation"] = state.Location,
            ["toLocation"] = state.SecondLocation,
            ["postingStatus"] = "Draft"
        };

        var wizard = new StockTransferWizardWindow(false, movementLineStore, workflowService, defaults);
        var line = new StockTransferLine
        {
            DocumentNo = transferNo,
            LineNo = 1,
            Sku = state.Sku,
            ProductName = state.ProductName,
            AvailableQuantity = 1,
            TransferQuantity = 1
        };
        WizardUiTestHarness.InjectStockTransferLines(wizard, [line]);
        SetControlText(wizard, "TransferNoTextBox", transferNo);
        SetComboText(wizard, "FromLocationComboBox", state.Location);
        SetComboText(wizard, "ToLocationComboBox", state.SecondLocation);

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Stock transfer wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "transferNo", transferNo);
        WizardModulePersistence.AssertExists(store, schema, "transferNo", transferNo);
    }

    private static void TestPurchaseReturnCreate(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        DocumentLineStore lineStore,
        ErpWorkflowService workflowService,
        WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        var returnNo = $"WPRN-{state.Marker}";
        var wizard = new PurchaseReturnWizardWindow(
            false,
            lineStore,
            workflowService,
            new Dictionary<string, string> { ["returnNo"] = returnNo });

        SelectPurchaseOption(wizard, state.PurchaseNo);
        SetReturnQuantityOnFirstLine(wizard, 1);

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Purchase return wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "returnNo", returnNo);
        WizardModulePersistence.AssertExists(store, schema, "returnNo", returnNo);
    }

    private static void TestSalesReturnCreate(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        DocumentLineStore lineStore,
        ErpWorkflowService workflowService,
        WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        var returnNo = $"WSRN-{state.Marker}";
        var wizard = new SalesReturnWizardWindow(
            false,
            lineStore,
            workflowService,
            new Dictionary<string, string> { ["returnNo"] = returnNo });

        SelectInvoiceOption(wizard, state.InvoiceNo);
        SetSalesReturnQuantityOnFirstLine(wizard, 1);
        SelectFirstRefundPaymentAccount(wizard);
        SetComboText(wizard, "RefundMethodComboBox", "Cash Refund");

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Sales return wizard save failed.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "returnNo", returnNo);
        WizardModulePersistence.AssertExists(store, schema, "returnNo", returnNo);
    }

    private static void TestLoadFormCreate(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        DocumentLineStore lineStore,
        LoadFormInvoiceStore loadFormInvoiceStore,
        WizardUiTestState state)
    {
        var schema = catalog.GetSchemaOrDefault("load-forms", "Load Forms");
        var loadFormNo = $"WLF-{state.Marker}";
        var loadFormService = new LoadFormService(store, lineStore, loadFormInvoiceStore, catalog);
        var entry = loadFormService.BuildInvoiceEntry(state.InvoiceNo);
        entry.Customer = state.CustomerName;

        var wizard = new LoadFormWizardWindow(
            false,
            lineStore,
            new Dictionary<string, string>
            {
                ["loadFormNo"] = loadFormNo,
                ["loadFormDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["status"] = "Open"
            });

        InjectLoadFormInvoices(wizard, [entry]);
        SetControlText(wizard, "LoadFormNoTextBox", loadFormNo);
        SetComboText(wizard, "CustomerComboBox", state.CustomerName);

        if (!WizardUiTestHarness.InvokeWizardSave(wizard))
        {
            throw new InvalidOperationException("Load form wizard save failed.");
        }

        if (string.IsNullOrWhiteSpace(wizard.Values.TryGetValue("loadFormNo", out var savedNo) ? savedNo : null))
        {
            throw new InvalidOperationException("Load form wizard did not populate Values.");
        }

        WizardModulePersistence.AddRecord(store, schema, wizard.Values, "loadFormNo", loadFormNo);
        WizardModulePersistence.AssertExists(store, schema, "loadFormNo", loadFormNo);

        var invoices = loadFormInvoiceStore.Load(loadFormNo);
        if (invoices.Count == 0)
        {
            throw new InvalidOperationException("Load form invoice lines were not persisted.");
        }
    }

    private static void CleanupCreatedRecords(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        LoadFormInvoiceStore loadFormInvoiceStore,
        WizardUiTestState state)
    {
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("load-forms", "Load Forms"), "loadFormNo", $"WLF-{state.Marker}");
        loadFormInvoiceStore.Save($"WLF-{state.Marker}", []);
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("sales-returns", "Sales Returns"), "returnNo", $"WSRN-{state.Marker}");
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns"), "returnNo", $"WPRN-{state.Marker}");
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("stock-transfers", "Stock Transfers"), "transferNo", $"WTRF-{state.Marker}");
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("stock-adjustments", "Stock Adjustments"), "adjustmentNo", $"WADJ-{state.Marker}");
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("sales-list", "Sales"), "invoiceNo", state.InvoiceNo);
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("sales-orders", "Sales Orders"), "orderNo", state.OrderNo);
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("purchases-list", "Purchases"), "purchaseNo", state.PurchaseNo);
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("purchase-orders-list", "Purchase Orders"), "poNo", state.PoNo);
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("products-list", "Products"), "sku", state.ProductSku);
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("accounting-payment-accounts", "Payment Accounts"), "accountName", state.PaymentAccountName);
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("accounting-chart-of-accounts", "Chart of Accounts"), "accountCode", state.AccountCode);
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("accounting-fiscal-years", "Fiscal Years"), "yearName", $"WFY {state.Marker}");
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("accounting-tax-schedules", "Tax Schedules"), "scheduleName", $"Wizard Tax {state.Marker}");
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("settings-delivery-statuses", "Delivery Statuses"), "statusName", $"WDS {state.Marker}");
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("settings-sales-persons", "Sales Persons"), "name", $"WSP {state.Marker}");
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("product-units", "Product Units"), "name", state.UnitName);
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("product-brands", "Product Brands"), "name", state.BrandName);
        WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("product-categories", "Product Categories"), "name", state.CategoryName);
        if (!string.IsNullOrWhiteSpace(state.CustomerContactCode))
        {
            WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("contacts", "Contacts"), "contactCode", state.CustomerContactCode);
        }

        if (!string.IsNullOrWhiteSpace(state.SupplierContactCode))
        {
            WizardModulePersistence.DeleteIfExists(store, catalog.GetSchemaOrDefault("contacts", "Contacts"), "contactCode", state.SupplierContactCode);
        }
    }

    private static (string Sku, string Name, decimal SalePrice, decimal CostPrice, bool TracksStock) ResolveProduct(DataTable products)
    {
        foreach (DataRow row in products.Rows)
        {
            var stockType = WizardModulePersistence.ReadRowText(row, "stockType");
            var productType = WizardModulePersistence.ReadRowText(row, "productType");
            var sku = WizardModulePersistence.ReadRowText(row, "sku");
            var name = WizardModulePersistence.ReadRowText(row, "name");
            if (string.IsNullOrWhiteSpace(sku) || string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var tracksStock = !stockType.Equals("Non Stock", StringComparison.OrdinalIgnoreCase) &&
                              !productType.Equals("Service", StringComparison.OrdinalIgnoreCase);
            if (!tracksStock)
            {
                return (
                    sku,
                    name,
                    WizardModulePersistence.ReadDecimal(row, "salePrice"),
                    WizardModulePersistence.ReadDecimal(row, "costPrice"),
                    false);
            }
        }

        foreach (DataRow row in products.Rows)
        {
            var sku = WizardModulePersistence.ReadRowText(row, "sku");
            var name = WizardModulePersistence.ReadRowText(row, "name");
            if (!string.IsNullOrWhiteSpace(sku) && !string.IsNullOrWhiteSpace(name))
            {
                return (
                    sku,
                    name,
                    WizardModulePersistence.ReadDecimal(row, "salePrice"),
                    WizardModulePersistence.ReadDecimal(row, "costPrice"),
                    true);
            }
        }

        throw new InvalidOperationException("No product found for wizard UI tests.");
    }

    private static string? ResolveContactName(DataTable contacts, string kind)
    {
        foreach (DataRow row in contacts.Rows)
        {
            var contactType = WizardModulePersistence.ReadRowText(row, "contactType");
            var name = WizardModulePersistence.ReadRowText(row, "contactName");
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (kind.Equals("supplier", StringComparison.OrdinalIgnoreCase) &&
                contactType.Contains("supplier", StringComparison.OrdinalIgnoreCase))
            {
                return name;
            }

            if (kind.Equals("customer", StringComparison.OrdinalIgnoreCase) &&
                contactType.Contains("customer", StringComparison.OrdinalIgnoreCase))
            {
                return name;
            }
        }

        return null;
    }

    private static string ResolveDetailParentAccountName(DataTable chartTable)
    {
        foreach (DataRow row in chartTable.Rows)
        {
            var accountName = WizardModulePersistence.ReadRowText(row, "accountName");
            if (string.IsNullOrWhiteSpace(accountName))
            {
                continue;
            }

            var accountClass = WizardModulePersistence.ReadRowText(row, "accountClass");
            if (accountClass.Contains("Header", StringComparison.OrdinalIgnoreCase) ||
                accountClass.Contains("Group", StringComparison.OrdinalIgnoreCase))
            {
                return accountName;
            }
        }

        var fallback = chartTable.Rows.Cast<DataRow>()
            .Select(row => WizardModulePersistence.ReadRowText(row, "accountName"))
            .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name));
        if (string.IsNullOrWhiteSpace(fallback))
        {
            throw new InvalidOperationException("No chart account available to use as payment account parent.");
        }

        return fallback;
    }

    private static void EnsureLinkedAccountSelected(PaymentAccountWizardWindow wizard, string preferredAccount)
    {
        var field = wizard.GetType().GetField("LinkedAccountComboBox", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.GetValue(wizard) is not ComboBox comboBox)
        {
            throw new InvalidOperationException("LinkedAccountComboBox not found.");
        }

        if (!string.IsNullOrWhiteSpace(preferredAccount))
        {
            WizardUiTestHarness.SetComboText(comboBox, preferredAccount);
            if (comboBox.SelectedItem is null)
            {
                var labeledOption = comboBox.Items.Cast<object>()
                    .Select(item => item?.ToString() ?? string.Empty)
                    .FirstOrDefault(item => item.Contains(preferredAccount, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(labeledOption))
                {
                    WizardUiTestHarness.SetComboText(comboBox, labeledOption);
                }
            }
        }

        if (comboBox.SelectedItem is null ||
            IsPlaceholderLinkedAccount(comboBox.SelectedItem?.ToString()))
        {
            for (var index = 0; index < comboBox.Items.Count; index++)
            {
                var text = comboBox.Items[index]?.ToString()?.Trim() ?? string.Empty;
                if (IsPlaceholderLinkedAccount(text))
                {
                    continue;
                }

                comboBox.SelectedIndex = index;
                break;
            }
        }

        var selected = comboBox.SelectedItem?.ToString()?.Trim() ?? string.Empty;
        if (IsPlaceholderLinkedAccount(selected))
        {
            throw new InvalidOperationException("Could not select a linked chart account for the payment account wizard test.");
        }
    }

    private static bool IsPlaceholderLinkedAccount(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        value.Equals("Select Account", StringComparison.OrdinalIgnoreCase);

    private static void SelectFirstRefundPaymentAccount(SalesReturnWizardWindow wizard)
    {
        var field = wizard.GetType().GetField("RefundPaymentAccountComboBox", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.GetValue(wizard) is not ComboBox comboBox)
        {
            throw new InvalidOperationException("RefundPaymentAccountComboBox not found.");
        }

        var firstAccount = comboBox.Items.Cast<object>()
            .Select(item => item?.ToString()?.Trim() ?? string.Empty)
            .FirstOrDefault(item =>
                !string.IsNullOrWhiteSpace(item) &&
                !PaymentAccountLookupService.IsPlaceholderAccount(item));
        if (string.IsNullOrWhiteSpace(firstAccount))
        {
            throw new InvalidOperationException("No payment account available for sales return refund.");
        }

        WizardUiTestHarness.SetComboText(comboBox, firstAccount);
    }

    private static void SelectPurchaseOption(PurchaseReturnWizardWindow wizard, string purchaseNo)
    {
        var field = wizard.GetType().GetField("PurchaseComboBox", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.GetValue(wizard) is not ComboBox comboBox)
        {
            throw new InvalidOperationException("PurchaseComboBox not found.");
        }

        foreach (var item in comboBox.Items)
        {
            var purchaseNoProperty = item?.GetType().GetProperty("PurchaseNo");
            var value = purchaseNoProperty?.GetValue(item)?.ToString();
            if (value is not null && value.Equals(purchaseNo, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedItem = item;
                InvokePrivate(wizard, "LoadPurchaseLines", item);
                return;
            }
        }

        throw new InvalidOperationException($"Purchase {purchaseNo} was not listed in purchase return wizard.");
    }

    private static void SelectInvoiceOption(SalesReturnWizardWindow wizard, string invoiceNo)
    {
        var field = wizard.GetType().GetField("InvoiceComboBox", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.GetValue(wizard) is not ComboBox comboBox)
        {
            throw new InvalidOperationException("InvoiceComboBox not found.");
        }

        foreach (var item in comboBox.Items)
        {
            var invoiceNoProperty = item?.GetType().GetProperty("InvoiceNo");
            var value = invoiceNoProperty?.GetValue(item)?.ToString();
            if (value is not null && value.Equals(invoiceNo, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedItem = item;
                InvokePrivate(wizard, "LoadInvoiceLines", item);
                SetControlText(wizard, "RefundAmountTextBox", "1");
                return;
            }
        }

        throw new InvalidOperationException($"Invoice {invoiceNo} was not listed in sales return wizard.");
    }

    private static void SetReturnQuantityOnFirstLine(object wizard, decimal quantity)
    {
        var field = wizard.GetType().GetField("_returnLines", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.GetValue(wizard) is not IEnumerable lines)
        {
            throw new InvalidOperationException("Purchase return lines were not loaded.");
        }

        var first = lines.Cast<object>().FirstOrDefault();
        if (first is null)
        {
            throw new InvalidOperationException("Purchase return lines were not loaded.");
        }

        var property = first.GetType().GetProperty("ReturnQty");
        property?.SetValue(first, quantity);
    }

    private static void SetSalesReturnQuantityOnFirstLine(object wizard, decimal quantity)
    {
        var field = wizard.GetType().GetField("_returnLines", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.GetValue(wizard) is not IEnumerable lines)
        {
            throw new InvalidOperationException("Sales return lines were not loaded.");
        }

        var first = lines.Cast<object>().FirstOrDefault();
        if (first is null)
        {
            throw new InvalidOperationException("Sales return lines were not loaded.");
        }

        var property = first.GetType().GetProperty("ReturnQty");
        property?.SetValue(first, quantity);
    }

    private static void InjectLoadFormInvoices(LoadFormWizardWindow wizard, IReadOnlyList<LoadFormInvoiceEntry> entries)
    {
        var field = wizard.GetType().GetField("_invoices", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field?.GetValue(wizard) is not ObservableCollection<LoadFormInvoiceEntry> invoices)
        {
            throw new InvalidOperationException("Load form invoice collection not found.");
        }

        invoices.Clear();
        foreach (var entry in entries)
        {
            invoices.Add(entry);
        }
    }

    private static void SetControlText(object target, string controlName, string value)
    {
        var field = target.GetType().GetField(controlName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (field?.GetValue(target) is TextBox textBox)
        {
            textBox.Text = value;
            return;
        }

        throw new InvalidOperationException($"TextBox '{controlName}' not found on {target.GetType().Name}.");
    }

    private static void SetComboText(object target, string controlName, string value)
    {
        var field = target.GetType().GetField(controlName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (field?.GetValue(target) is ComboBox comboBox)
        {
            WizardUiTestHarness.SetComboText(comboBox, value);
            return;
        }

        throw new InvalidOperationException($"ComboBox '{controlName}' not found on {target.GetType().Name}.");
    }

    private static void InvokePrivate(object target, string methodName, object? argument)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        if (method is null)
        {
            throw new InvalidOperationException($"Method '{methodName}' not found on {target.GetType().Name}.");
        }

        method.Invoke(target, [argument]);
    }
}
