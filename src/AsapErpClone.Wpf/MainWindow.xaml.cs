using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using AsapErpClone.Wpf.Converters;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;
using AsapErpClone.Wpf.ViewModels;
using AsapErpClone.Wpf.Views;

namespace AsapErpClone.Wpf;

public partial class MainWindow : Window
{
    private static readonly BalanceBrushConverter ClosingBalanceBrushConverter = new();
    private static readonly OutstandingAmountConverter OutstandingAmountValueConverter = new();
    private static readonly ContactPrefixSettings DefaultContactPrefixes = new("Cust", "Sup");

    private readonly ConfigurationService _configurationService;
    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _documentLineStore;
    private readonly StockMovementLineStore _stockMovementLineStore;
    private readonly SqlMigrationScriptBuilder _sqlBuilder;
    private readonly DocumentCalculationService _documentCalculationService;
    private readonly ErpWorkflowService _workflowService;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ChartOfAccountValidationService _chartAccountValidation;
    private readonly JournalVoucherSyncService _journalVoucherSyncService;
    private readonly LocationLookupService _locationLookup;
    private readonly ProductMasterLookupService _productMasterLookup;
    private readonly ProductLocationInventoryService _productLocationInventory;
    private readonly PurchaseOrderFulfillmentService _purchaseOrderFulfillment;
    private readonly GeneralLedgerLinkService _generalLedgerLink;
    private readonly ContactLedgerService _contactLedgerService;
    private readonly PaymentAccountLedgerService _paymentAccountLedgerService;
    private readonly SalesStockAvailabilityService _salesStockAvailability;
    private readonly ProductStockMovementLedgerService _productStockMovementLedgerService;
    private readonly DocumentPaymentStore _documentPaymentStore;
    private readonly PaymentRecordingService _paymentRecordingService;

    private ModuleSchema? _selectedSchema;
    private DataTable? _selectedTable;
    private NavigationNodeViewModel? _selectedNode;
    private DataView? _activeView;
    private List<string> _activeFilterFields = [];

    private sealed record ContactPrefixSettings(string CustomerPrefix, string SupplierPrefix);
    private sealed record AutoPostResult(bool Posted, string Summary, string? ErrorMessage)
    {
        public static AutoPostResult NotApplicable { get; } = new(false, string.Empty, null);
    }

    public MainWindow()
    {
        InitializeComponent();

        _configurationService = new ConfigurationService(AppContext.BaseDirectory);
        _recordStore = new JsonRecordStore("AsapErpClone");
        _documentLineStore = new DocumentLineStore("AsapErpClone");
        _stockMovementLineStore = new StockMovementLineStore("AsapErpClone");
        _sqlBuilder = new SqlMigrationScriptBuilder();
        _documentCalculationService = new DocumentCalculationService();
        _schemaCatalog = _configurationService.LoadSchemaCatalog();
        _locationLookup = new LocationLookupService(_recordStore, _schemaCatalog);
        _productMasterLookup = new ProductMasterLookupService(_recordStore, _schemaCatalog);
        _productLocationInventory = new ProductLocationInventoryService(_recordStore, _schemaCatalog);
        _purchaseOrderFulfillment = new PurchaseOrderFulfillmentService(_recordStore, _documentLineStore, _schemaCatalog);
        _chartAccountValidation = new ChartOfAccountValidationService(_recordStore, _schemaCatalog);
        _journalVoucherSyncService = new JournalVoucherSyncService(_recordStore, _schemaCatalog);
        _workflowService = new ErpWorkflowService(
            _recordStore,
            _schemaCatalog,
            _documentLineStore,
            _documentCalculationService);
        _generalLedgerLink = new GeneralLedgerLinkService(_recordStore, _schemaCatalog);
        _contactLedgerService = new ContactLedgerService(_recordStore, _schemaCatalog);
        _paymentAccountLedgerService = new PaymentAccountLedgerService(_recordStore, _schemaCatalog);
        _productStockMovementLedgerService = new ProductStockMovementLedgerService(
            _recordStore,
            _documentLineStore,
            _stockMovementLineStore,
            _schemaCatalog);
        _documentPaymentStore = new DocumentPaymentStore();
        _paymentRecordingService = new PaymentRecordingService(_documentPaymentStore);
        _salesStockAvailability = new SalesStockAvailabilityService(_recordStore, _schemaCatalog);

        SearchTextBox.TextChanged += SearchTextBox_OnTextChanged;
        ReportsHostPanel.Initialize(_recordStore, _documentLineStore, _stockMovementLineStore, _schemaCatalog);

        ApplySignedInUserDisplay();
        LoadNavigationTree();
    }

    private void ApplySignedInUserDisplay()
    {
        var user = AppSession.CurrentUser;
        if (user is null)
        {
            return;
        }

        var roleLabel = AppSession.IsSuperUser ? "Super Admin" : user.Role;
        var fullName = string.IsNullOrWhiteSpace(user.FullName) ? user.DisplayName : user.FullName;

        WelcomeTitleText.Text = $"Welcome back, {user.DisplayName}!";
        Title = $"ASAP ERP - {user.DisplayName} ({roleLabel})";
        SignedInUserFullNameText.Text = fullName;
        SignedInUserRoleText.Text = roleLabel;
    }

    private void LogoutButton_OnClick(object sender, RoutedEventArgs e)
    {
        var confirm = MessageBox.Show(
            "Are you sure you want to sign out?",
            "ASAP ERP",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        if (Application.Current is App app)
        {
            Close();
            app.PresentLoginWindow();
        }
    }

    private void LoadNavigationTree()
    {
        var nodes = _configurationService.LoadNavigation()
            .Select(node => new NavigationNodeViewModel(node))
            .ToList();

        NavigationTree.ItemsSource = new ObservableCollection<NavigationNodeViewModel>(nodes);

        var startupNode = FindNodeByModuleId(nodes, "dashboard");
        if (startupNode is null)
        {
            startupNode = nodes.Select(ResolveNavigableNode).FirstOrDefault(node => node is not null);
        }

        if (startupNode is null)
        {
            StatusText.Text = "Navigation loaded. Select a module to begin.";
            return;
        }

        _selectedNode = startupNode;
        LoadModule(startupNode);
    }

    private void NavigationTree_OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is not NavigationNodeViewModel node)
        {
            return;
        }

        var targetNode = ResolveNavigableNode(node);
        if (targetNode is null)
        {
            _selectedNode = null;
            _selectedSchema = null;
            _selectedTable = null;
            _activeView = null;
            RecordsGrid.ItemsSource = null;
            ResetFilterControls();
            SetButtonsEnabled(false);
            SetDashboardMode(false);
            SetPosMode(false);
            SetReportsMode(null);
            return;
        }

        _selectedNode = targetNode;
        LoadModule(targetNode);
    }

    private static NavigationNodeViewModel? ResolveNavigableNode(NavigationNodeViewModel node)
    {
        if (!string.IsNullOrWhiteSpace(node.ModuleId))
        {
            return node;
        }

        if (node.IsCategory && (node.Depth >= 1 || node.Children.Any(child => child.IsCategory)))
        {
            return null;
        }

        foreach (var child in node.Children)
        {
            var target = ResolveNavigableNode(child);
            if (target is not null)
            {
                return target;
            }
        }

        return null;
    }

    private static NavigationNodeViewModel? FindNodeByModuleId(IEnumerable<NavigationNodeViewModel> nodes, string moduleId)
    {
        foreach (var node in nodes)
        {
            if (node.ModuleId?.Equals(moduleId, StringComparison.OrdinalIgnoreCase) == true)
            {
                return node;
            }

            var childMatch = FindNodeByModuleId(node.Children, moduleId);
            if (childMatch is not null)
            {
                return childMatch;
            }
        }

        return null;
    }

    private void LoadModule(NavigationNodeViewModel node)
    {
        try
        {
            _selectedSchema = _schemaCatalog.GetSchemaOrDefault(node.ModuleId!, node.Title);
            _selectedTable = _recordStore.Load(_selectedSchema);
            _activeView = _selectedTable.DefaultView;

            if (IsSettingsPrefixModule(_selectedSchema.Id))
            {
                EnsurePrefixSettingsDefaults(_selectedTable);
            }
            else if (IsSettingsUsersModule(_selectedSchema.Id))
            {
                EnsureDefaultAdminUser(_selectedTable);
            }

            if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
            {
                NormalizeContactRows(_selectedTable);
            }

            if (IsChartOfAccountsModule(_selectedSchema.Id))
            {
                NormalizeChartOfAccountRows(_selectedTable);
            }

            if (IsPaymentAccountsModule(_selectedSchema.Id))
            {
                NormalizePaymentAccountRows(_selectedTable);
            }

            if (IsSalesInvoiceModule(_selectedSchema.Id) || IsPurchaseModule(_selectedSchema.Id))
            {
                TryEnsureTransactionGlAccounts();
                SyncDocumentPaymentColumns(_selectedTable, _selectedSchema.Id);
            }

            var syncedJournalVouchers = 0;
            var chartSetupChanges = Array.Empty<string>();
            var repostedSales = 0;
            var autoLinkGl = IsJournalVoucherModule(_selectedSchema.Id) || IsChartOfAccountsModule(_selectedSchema.Id);
            if (autoLinkGl)
            {
                var linkResult = _generalLedgerLink.LinkSystem(
                    _workflowService,
                    tryPostDraftSales: IsJournalVoucherModule(_selectedSchema.Id));
                chartSetupChanges = linkResult.AccountsEnsured > 0
                    ? [$"Ensured {linkResult.AccountsEnsured} GL account(s)."]
                    : [];
                repostedSales = linkResult.DraftSalesPosted;
                syncedJournalVouchers = linkResult.DocumentVouchersSynced +
                                        linkResult.PaymentVouchersSynced +
                                        linkResult.ReturnVouchersSynced;
                if (syncedJournalVouchers > 0 || repostedSales > 0 || linkResult.AccountsEnsured > 0)
                {
                    if (IsJournalVoucherModule(_selectedSchema.Id))
                    {
                        _selectedTable = _recordStore.Load(_selectedSchema);
                        _activeView = _selectedTable.DefaultView;
                    }
                }
            }

            ModuleTitleText.Text = _selectedSchema.Title;

            if (IsPosModule(_selectedSchema.Id))
            {
                SetDashboardMode(false);
                SetPosMode(true);
                SetReportsMode(null);
                SetButtonsEnabled(false);
                StatusText.Text = "Ready to launch the POS terminal.";
                return;
            }

            if (IsReportsModule(_selectedSchema.Id))
            {
                SetDashboardMode(false);
                SetPosMode(false);
                SetReportsMode(_selectedSchema.Id);
                SetButtonsEnabled(false);
                ModuleTitleText.Text = _selectedSchema.Title;
                StatusText.Text = $"Loaded {_selectedSchema.Title}.";
                return;
            }

            SetPosMode(false);
            SetReportsMode(null);
            if (IsPurchaseOrderModule(_selectedSchema.Id))
            {
                _purchaseOrderFulfillment.ReconcileAllPurchaseOrderStatuses();
                _selectedTable = _recordStore.Load(_selectedSchema);
                _activeView = _selectedTable.DefaultView;
            }

            var liveStockRefreshed = 0;
            if (IsProductModule(_selectedSchema.Id) || IsStockLevelsModule(_selectedSchema.Id))
            {
                liveStockRefreshed = _productLocationInventory.RefreshProductsFromStockLevels();
                if (IsProductModule(_selectedSchema.Id) && liveStockRefreshed > 0)
                {
                    _selectedTable = _recordStore.Load(_selectedSchema);
                    _activeView = _selectedTable.DefaultView;
                }
            }

            ConfigureGridColumns();
            RecordsGrid.ItemsSource = _activeView;

            ConfigureFilterControls();
            ApplyCurrentFilter();

            var statusMessage = $"Loaded '{_selectedSchema.Title}' with {_selectedTable.Rows.Count} record(s). Data file: {_recordStore.ResolveDataPath(_selectedSchema)}";
            if (IsProductModule(_selectedSchema.Id) && liveStockRefreshed > 0)
            {
                statusMessage += $" Live stock synced for {liveStockRefreshed} product(s) from Stock Levels.";
            }
            else if (IsStockLevelsModule(_selectedSchema.Id) && liveStockRefreshed > 0)
            {
                statusMessage += $" Updated stock on {liveStockRefreshed} product(s) from current levels.";
            }

            if (IsJournalVoucherModule(_selectedSchema.Id) || IsChartOfAccountsModule(_selectedSchema.Id))
            {
                if (chartSetupChanges.Length > 0)
                {
                    statusMessage += $" {string.Join("; ", chartSetupChanges)}";
                }

                if (repostedSales > 0)
                {
                    statusMessage += $" Posted {repostedSales} draft sale(s) to GL.";
                }

                if (syncedJournalVouchers > 0)
                {
                    statusMessage += $" Linked {syncedJournalVouchers} journal voucher(s) from sales, purchases, payments, and returns.";
                }
                else if (IsJournalVoucherModule(_selectedSchema.Id) && _selectedTable.Rows.Count == 0)
                {
                    statusMessage += " No vouchers yet. Complete a POS sale or use Link System.";
                }
                else if (IsChartOfAccountsModule(_selectedSchema.Id))
                {
                    statusMessage += " GL accounts are ready for sales, purchases, and POS posting.";
                }
            }

            StatusText.Text = statusMessage;
            SetButtonsEnabled(true);
            AddButton.Content = _selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase)
                ? "New Contact"
                : IsPosModule(_selectedSchema.Id)
                    ? "Open POS"
                : IsSalesReturnModule(_selectedSchema.Id)
                    ? "Create Sale Return"
                : IsPurchaseReturnModule(_selectedSchema.Id)
                    ? "Create Purchase Return"
                : IsSettingsPrefixModule(_selectedSchema.Id)
                    ? "Update Prefix"
                    : IsSettingsSalesPersonModule(_selectedSchema.Id)
                        ? "Add Sales Person"
                    : IsSettingsUsersModule(_selectedSchema.Id)
                        ? "Add User"
                : IsPurchaseModule(_selectedSchema.Id)
                    ? "Create Purchase"
                    : IsPurchaseOrderModule(_selectedSchema.Id)
                        ? "Create Purchase Order"
                    : IsSalesOrderModule(_selectedSchema.Id)
                        ? "New Order"
                    : IsSalesModule(_selectedSchema.Id)
                        ? "Create Invoice"
                    : IsStockAdjustmentModule(_selectedSchema.Id)
                        ? "Create Adjustment"
                    : IsStockTransferModule(_selectedSchema.Id)
                        ? "Create Transfer"
                        : IsProductCategoryModule(_selectedSchema.Id)
                            ? "Create Category"
                            : IsProductBrandModule(_selectedSchema.Id)
                                ? "Create Brand"
                                : IsProductUnitModule(_selectedSchema.Id)
                                    ? "Create Unit"
                                    : IsProductModule(_selectedSchema.Id)
                                        ? "Create Product"
                                        : IsChartOfAccountsModule(_selectedSchema.Id)
                                            ? "Create Account"
                                            : IsPaymentAccountsModule(_selectedSchema.Id)
                                                ? "Add Payment Account"
                                            : "Add";
            UpdateSelectionButtonState();
            UpdateChartOfAccountsToolbar();

            var isDashboard = IsDashboardModule(_selectedSchema.Id);
            SetDashboardMode(isDashboard);
            if (isDashboard)
            {
                RenderDashboardSnapshot();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = "Failed to load module.";
            SetButtonsEnabled(false);
            SetDashboardMode(false);
            SetPosMode(false);
            SetReportsMode(null);
        }
    }

    private void AddButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        if (IsStockLevelsModule(_selectedSchema.Id))
        {
            return;
        }

        if (IsPosModule(_selectedSchema.Id))
        {
            OpenPosTerminal();
            return;
        }

        if (IsSettingsPrefixModule(_selectedSchema.Id) &&
            _selectedTable.DefaultView.Count > 0 &&
            _selectedTable.DefaultView[0] is DataRowView existingPrefixRow)
        {
            EditDataRow(existingPrefixRow);
            return;
        }

        Dictionary<string, string?> values;
        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            var wizard = new ContactWizardWindow(isEditMode: false) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPurchaseModule(_selectedSchema.Id))
        {
            ReloadSelectedTableFromStore();
            var defaults = new Dictionary<string, string>
            {
                ["purchaseNo"] = GenerateNextDocumentNumber(_selectedTable, "purchaseNo", "PUR"),
                ["purchaseDate"] = TransactionDateTimeHelper.ToStorageNow(),
                ["warehouse"] = _locationLookup.ResolveDefaultLocation(),
                ["status"] = "Draft"
            };

            var wizard = new PurchaseWizardWindow(
                isEditMode: false,
                _documentLineStore,
                _documentCalculationService,
                defaults) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPurchaseOrderModule(_selectedSchema.Id))
        {
            var defaults = new Dictionary<string, string>
            {
                ["poNo"] = GenerateNextDocumentNumber(_selectedTable, "poNo", "PO"),
                ["poDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["expectedDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["termsDays"] = "0",
                ["location"] = _locationLookup.ResolveDefaultLocation(),
                ["poStatus"] = "Pending"
            };

            var wizard = new PurchaseOrderWizardWindow(
                isEditMode: false,
                _documentLineStore,
                _documentCalculationService,
                defaults) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSalesOrderModule(_selectedSchema.Id))
        {
            var defaults = new Dictionary<string, string>
            {
                ["orderNo"] = GenerateNextDocumentNumber(_selectedTable, "orderNo", "SO"),
                ["orderDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["location"] = _locationLookup.ResolveDefaultLocation(),
                ["orderStatus"] = "Draft"
            };

            var wizard = new SalesOrderWizardWindow(
                isEditMode: false,
                _documentLineStore,
                _documentCalculationService,
                defaults) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSalesReturnModule(_selectedSchema.Id))
        {
            var defaults = new Dictionary<string, string>
            {
                ["returnNo"] = GenerateNextDocumentNumber(_selectedTable, "returnNo", "SRN"),
                ["returnDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            };

            var wizard = new SalesReturnWizardWindow(
                isEditMode: false,
                _documentLineStore,
                defaults) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPurchaseReturnModule(_selectedSchema.Id))
        {
            var defaults = new Dictionary<string, string>
            {
                ["returnNo"] = GenerateNextDocumentNumber(_selectedTable, "returnNo", "PRN"),
                ["returnDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            };

            var wizard = new PurchaseReturnWizardWindow(
                isEditMode: false,
                _documentLineStore,
                defaults) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSalesModule(_selectedSchema.Id))
        {
            var defaults = new Dictionary<string, string>
            {
                ["invoiceNo"] = GenerateNextDocumentNumber(_selectedTable, "invoiceNo", "INV"),
                ["invoiceDate"] = TransactionDateTimeHelper.ToStorageNow(),
                ["warehouse"] = _locationLookup.ResolveDefaultLocation(),
                ["status"] = "Draft"
            };

            var wizard = new SalesWizardWindow(
                isEditMode: false,
                _documentLineStore,
                _documentCalculationService,
                defaults) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsStockAdjustmentModule(_selectedSchema.Id))
        {
            var defaults = new Dictionary<string, string>
            {
                ["adjustmentNo"] = GenerateNextDocumentNumber(_selectedTable, "adjustmentNo", "ADJ"),
                ["adjustmentDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["location"] = _locationLookup.ResolveDefaultLocation(),
                ["adjustmentType"] = "Increase",
                ["postingStatus"] = "Draft"
            };

            var wizard = new StockAdjustmentWizardWindow(
                isEditMode: false,
                _stockMovementLineStore,
                _workflowService,
                defaults) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsStockTransferModule(_selectedSchema.Id))
        {
            var defaults = new Dictionary<string, string>
            {
                ["transferNo"] = GenerateNextDocumentNumber(_selectedTable, "transferNo", "TRF"),
                ["transferDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["fromLocation"] = _locationLookup.ResolveDefaultLocation(),
                ["toLocation"] = GetSecondDefaultLocation(),
                ["postingStatus"] = "Draft"
            };

            var wizard = new StockTransferWizardWindow(
                isEditMode: false,
                _stockMovementLineStore,
                _workflowService,
                defaults) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductCategoryModule(_selectedSchema.Id))
        {
            var wizard = new ProductCategoryWizardWindow(isEditMode: false) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductBrandModule(_selectedSchema.Id))
        {
            var wizard = new ProductBrandWizardWindow(isEditMode: false) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductUnitModule(_selectedSchema.Id))
        {
            var wizard = new ProductUnitWizardWindow(isEditMode: false) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSettingsSalesPersonModule(_selectedSchema.Id))
        {
            var wizard = new SalesPersonWizardWindow(isEditMode: false) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductModule(_selectedSchema.Id))
        {
            var defaults = new Dictionary<string, string>
            {
                ["sku"] = GenerateNextProductSku(_selectedTable),
                ["productType"] = "Single",
                ["stockType"] = "Stock Item",
                ["category"] = _productMasterLookup.ResolveDefaultCategory(),
                ["unit"] = _productMasterLookup.ResolveDefaultUnit(),
                ["brand"] = _productMasterLookup.ResolveDefaultBrand(),
                ["status"] = "Active"
            };
            var wizard = new ProductWizardWindow(isEditMode: false, defaults) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsChartOfAccountsModule(_selectedSchema.Id))
        {
            var wizard = new ChartOfAccountWizardWindow(
                isEditMode: false,
                accountsTable: _selectedTable) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPaymentAccountsModule(_selectedSchema.Id))
        {
            var wizard = new PaymentAccountWizardWindow(isEditMode: false) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else
        {
            var editor = new RecordEditorWindow(_selectedSchema) { Owner = this };
            if (editor.ShowDialog() != true)
            {
                return;
            }

            values = editor.Values;
        }

        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            // Contact defaults are applied after row population.
        }
        else if (IsChartOfAccountsModule(_selectedSchema.Id))
        {
            if (!TryPrepareChartOfAccountValues(values, currentRow: null, out var validationMessage))
            {
                MessageBox.Show(this, validationMessage, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else if (IsJournalVoucherModule(_selectedSchema.Id))
        {
            if (!TryPrepareJournalVoucherValues(values, currentRow: null, out var validationMessage))
            {
                MessageBox.Show(this, validationMessage, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        var row = _selectedTable.NewRow();
        foreach (var field in _selectedSchema.Fields)
        {
            row[field.Key] = values.TryGetValue(field.Key, out var value) ? value ?? string.Empty : string.Empty;
        }

        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            EnsureContactDefaults(row, _selectedTable);
        }

        _selectedTable.Rows.Add(row);
        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            NormalizeContactRows(_selectedTable);
        }
        else if (IsChartOfAccountsModule(_selectedSchema.Id))
        {
            NormalizeChartOfAccountRows(_selectedTable);
        }
        else if (IsPaymentAccountsModule(_selectedSchema.Id))
        {
            NormalizePaymentAccountRows(_selectedTable);
        }

        var addAutoPostResult = TryAutoPostOnSave(row);
        ApplyCurrentFilter();
        PersistSelectedModule();
        SyncPurchaseOrderFromPurchaseValues(values);
        SyncProductLocationInventory(values);
        StatusText.Text = BuildSaveStatusMessage(
            $"Added one record to '{_selectedSchema.Title}'. Changes were saved automatically.",
            addAutoPostResult);
        ShowAutoPostWarningIfNeeded(addAutoPostResult);
    }

    private void EditButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (RecordsGrid.SelectedItem is not DataRowView selectedRow)
        {
            MessageBox.Show(this, "Select a row to edit.", "Edit", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        EditDataRow(selectedRow);
    }

    private void DeleteButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (RecordsGrid.SelectedItem is not DataRowView selectedRow)
        {
            MessageBox.Show(this, "Select a row to delete.", "Delete", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        DeleteDataRow(selectedRow);
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        try
        {
            _recordStore.Save(_selectedSchema, _selectedTable);
            StatusText.Text = $"Saved {_selectedTable.Rows.Count} record(s) to {_recordStore.ResolveDataPath(_selectedSchema)}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ReloadButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedNode is null || !_selectedNode.IsLeaf || string.IsNullOrWhiteSpace(_selectedNode.ModuleId))
        {
            return;
        }

        LoadModule(_selectedNode);
    }

    private void DashboardNewSaleButton_OnClick(object sender, RoutedEventArgs e)
    {
        OpenDashboardQuickEntry("sales-list", "Sales Invoices");
    }

    private void DashboardNewPurchaseButton_OnClick(object sender, RoutedEventArgs e)
    {
        OpenDashboardQuickEntry("purchases-list", "Purchases");
    }

    private void OpenDashboardQuickEntry(string moduleId, string title)
    {
        var node = new NavigationNodeViewModel(new NavigationNode
        {
            Title = title,
            ModuleId = moduleId
        });

        _selectedNode = node;
        LoadModule(node);
        AddButton_OnClick(this, new RoutedEventArgs());
    }

    private void OpenPosTerminal()
    {
        var registerWindow = new PosOpenRegisterWindow { Owner = this };
        if (registerWindow.ShowDialog() != true)
        {
            StatusText.Text = "POS register open cancelled.";
            return;
        }

        var posWindow = new PosWindow(
            _recordStore,
            _schemaCatalog,
            _documentLineStore,
            _workflowService,
            registerWindow.OpeningCashAmount)
        {
            Owner = this
        };

        posWindow.ShowDialog();
        if (_selectedNode is not null && IsPosModule(_selectedNode.ModuleId ?? string.Empty))
        {
            StatusText.Text = "POS session closed. Click Open POS to start again.";
            return;
        }

        if (_selectedNode is not null)
        {
            LoadModule(_selectedNode);
        }
    }

    private AutoPostResult TryAutoPostOnSave(DataRow row)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return AutoPostResult.NotApplicable;
        }

        return TryAutoPostOnSave(_selectedSchema, _selectedTable, row);
    }

    private AutoPostResult TryAutoPostOnSave(ModuleSchema schema, DataTable table, DataRow row)
    {
        if (!IsAutoPostOnSaveModule(schema.Id))
        {
            return AutoPostResult.NotApplicable;
        }

        if (ReadRowText(row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase))
        {
            return AutoPostResult.NotApplicable;
        }

        if (IsSalesModule(schema.Id) || IsSalesInvoiceModule(schema.Id) || IsPosModule(schema.Id))
        {
            var invoiceNo = ReadRowText(row, "invoiceNo");
            var warehouse = ReadRowText(row, "warehouse");
            if (string.IsNullOrWhiteSpace(warehouse))
            {
                warehouse = _locationLookup.ResolveDefaultLocation();
            }

            var lines = _documentLineStore.Load("sales-lines.json", invoiceNo);
            if (lines.Count > 0)
            {
                var stockError = _salesStockAvailability.ValidateSaleLines(lines, warehouse);
                if (!string.IsNullOrWhiteSpace(stockError))
                {
                    return new AutoPostResult(
                        Posted: false,
                        Summary: string.Empty,
                        ErrorMessage: stockError);
                }
            }
        }

        try
        {
            var result = _workflowService.Post(schema, table, row);
            return new AutoPostResult(
                Posted: true,
                Summary: result.Summary,
                ErrorMessage: null);
        }
        catch (Exception ex)
        {
            return new AutoPostResult(
                Posted: false,
                Summary: string.Empty,
                ErrorMessage: ex.Message);
        }
    }

    private static string BuildSaveStatusMessage(string baseMessage, AutoPostResult autoPostResult)
    {
        if (autoPostResult.Posted && !string.IsNullOrWhiteSpace(autoPostResult.Summary))
        {
            return $"{baseMessage} Auto-post completed: {autoPostResult.Summary}";
        }

        if (!string.IsNullOrWhiteSpace(autoPostResult.ErrorMessage))
        {
            return $"{baseMessage} Saved as Draft because auto-post failed.";
        }

        return baseMessage;
    }

    private void ShowAutoPostWarningIfNeeded(AutoPostResult autoPostResult)
    {
        if (string.IsNullOrWhiteSpace(autoPostResult.ErrorMessage))
        {
            return;
        }

        MessageBox.Show(
            this,
            $"Record saved as Draft. Auto-post failed:{Environment.NewLine}{autoPostResult.ErrorMessage}",
            "Auto-post warning",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private void RenderDashboardSnapshot()
    {
        var salesTable = LoadTableForDashboard("sales-list", "Sales Invoices");
        var purchasesTable = LoadTableForDashboard("purchases-list", "Purchases");
        var contactsTable = LoadTableForDashboard("contacts", "Contacts");
        var productsTable = LoadTableForDashboard("products-list", "Products");
        var stockTable = LoadTableForDashboard("stock-levels", "Stock Levels");
        var expensesTable = LoadTableForDashboard("finance-expenses", "Expenses");

        var currentMonth = DateTime.Today.Month;
        var currentYear = DateTime.Today.Year;
        var previousMonthDate = DateTime.Today.AddMonths(-1);

        var salesThisMonth = SumByMonth(salesTable, "invoiceTotal", "invoiceDate", currentMonth, currentYear);
        var purchasesThisMonth = SumByMonth(purchasesTable, "grandTotal", "purchaseDate", currentMonth, currentYear);
        var expensesThisMonth = SumByMonth(expensesTable, "amount", "expenseDate", currentMonth, currentYear);
        var salesLastMonth = SumByMonth(salesTable, "invoiceTotal", "invoiceDate", previousMonthDate.Month, previousMonthDate.Year);
        var purchasesLastMonth = SumByMonth(purchasesTable, "grandTotal", "purchaseDate", previousMonthDate.Month, previousMonthDate.Year);
        var expensesLastMonth = SumByMonth(expensesTable, "amount", "expenseDate", previousMonthDate.Month, previousMonthDate.Year);

        var netThisMonth = salesThisMonth - purchasesThisMonth - expensesThisMonth;
        var netLastMonth = salesLastMonth - purchasesLastMonth - expensesLastMonth;

        KpiSalesValueText.Text = FormatCompactAmount(salesThisMonth);
        KpiSalesSecondaryText.Text = $"Last month: {FormatCompactAmount(salesLastMonth)}";
        KpiPurchasesValueText.Text = FormatCompactAmount(purchasesThisMonth);
        KpiPurchasesSecondaryText.Text = $"Last month: {FormatCompactAmount(purchasesLastMonth)}";
        KpiExpensesValueText.Text = FormatCompactAmount(expensesThisMonth);
        KpiExpensesSecondaryText.Text = $"Last month: {FormatCompactAmount(expensesLastMonth)}";
        KpiNetValueText.Text = FormatCompactAmount(netThisMonth);
        KpiNetSecondaryText.Text = $"Last month: {FormatCompactAmount(netLastMonth)}";

        var maxRevenue = Math.Max(1m, Math.Max(salesThisMonth, Math.Max(purchasesThisMonth, expensesThisMonth)));
        SalesBar.Height = 20 + (double)(120m * salesThisMonth / maxRevenue);
        PurchasesBar.Height = 20 + (double)(120m * purchasesThisMonth / maxRevenue);
        ExpensesBar.Height = 20 + (double)(120m * expensesThisMonth / maxRevenue);
        SalesBarValueText.Text = FormatCompactAmount(salesThisMonth);
        PurchasesBarValueText.Text = FormatCompactAmount(purchasesThisMonth);
        ExpensesBarValueText.Text = FormatCompactAmount(expensesThisMonth);

        var receivable = 0m;
        var payable = 0m;
        var activeCustomers = 0;
        var activeSuppliers = 0;
        foreach (DataRow row in contactsTable.Rows)
        {
            var type = row.Table.Columns.Contains("contactType")
                ? row["contactType"]?.ToString() ?? string.Empty
                : string.Empty;
            var status = row.Table.Columns.Contains("status")
                ? row["status"]?.ToString() ?? string.Empty
                : string.Empty;
            var balance = ReadDecimal(row, "balance", 0);

            var isCustomer = type.Contains("Customer", StringComparison.OrdinalIgnoreCase);
            var isSupplier = type.Contains("Supplier", StringComparison.OrdinalIgnoreCase);
            var isActive = status.Equals("Active", StringComparison.OrdinalIgnoreCase);

            if (isCustomer && isActive)
            {
                activeCustomers++;
            }

            if (isSupplier && isActive)
            {
                activeSuppliers++;
            }

            if (isCustomer && balance > 0)
            {
                receivable += balance;
            }

            if (isSupplier)
            {
                payable += Math.Abs(Math.Min(balance, 0)) + Math.Max(balance, 0);
            }
        }

        var cash = salesThisMonth - purchasesThisMonth - expensesThisMonth;
        var baseValue = receivable + payable;
        var healthPercent = baseValue <= 0 ? 50 : Math.Clamp((double)(receivable / baseValue * 100m), 0, 100);
        FinancialHealthBar.Value = healthPercent;
        FinancialHealthText.Text = $"{healthPercent:0}%";
        ReceivableText.Text = $"Receivable: {FormatCompactAmount(receivable)}";
        PayableText.Text = $"Payable: {FormatCompactAmount(payable)}";
        CashText.Text = $"Cash: {FormatCompactAmount(cash)}";

        var activeProducts = productsTable.Rows.Cast<DataRow>()
            .Count(row =>
            {
                if (!row.Table.Columns.Contains("status"))
                {
                    return true;
                }

                var value = row["status"]?.ToString() ?? string.Empty;
                return value.Equals("Active", StringComparison.OrdinalIgnoreCase);
            });

        var lowStock = stockTable.Rows.Cast<DataRow>()
            .Count(row =>
            {
                var status = row.Table.Columns.Contains("status") ? row["status"]?.ToString() ?? string.Empty : string.Empty;
                if (status.Contains("low", StringComparison.OrdinalIgnoreCase) ||
                    status.Contains("out", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                var quantity = ReadDecimal(row, "quantity", 0);
                var minimumLevel = ReadDecimal(row, "minimumLevel", 0);
                return minimumLevel > 0 && quantity <= minimumLevel;
            });

        OverviewProductsText.Text = activeProducts.ToString(CultureInfo.InvariantCulture);
        OverviewCustomersText.Text = activeCustomers.ToString(CultureInfo.InvariantCulture);
        OverviewSuppliersText.Text = activeSuppliers.ToString(CultureInfo.InvariantCulture);
        OverviewLowStockText.Text = lowStock.ToString(CultureInfo.InvariantCulture);

        var paid = 0;
        var partial = 0;
        var unpaid = 0;
        foreach (DataRow row in salesTable.Rows)
        {
            var paymentStatus = row.Table.Columns.Contains("paymentStatus")
                ? row["paymentStatus"]?.ToString() ?? string.Empty
                : string.Empty;

            if (paymentStatus.Equals("Paid", StringComparison.OrdinalIgnoreCase))
            {
                paid++;
            }
            else if (paymentStatus.Equals("Partial", StringComparison.OrdinalIgnoreCase))
            {
                partial++;
            }
            else
            {
                unpaid++;
            }
        }

        var totalInvoices = Math.Max(1, paid + partial + unpaid);
        SalesStatusPaidText.Text = $"Paid: {paid}";
        SalesStatusPartialText.Text = $"Partial: {partial}";
        SalesStatusUnpaidText.Text = $"Unpaid: {unpaid}";
        SalesStatusPaidBar.Value = paid * 100.0 / totalInvoices;
        SalesStatusPartialBar.Value = partial * 100.0 / totalInvoices;
        SalesStatusUnpaidBar.Value = unpaid * 100.0 / totalInvoices;

        RecentSalesListBox.ItemsSource = BuildRecentLines(
            salesTable,
            "invoiceDate",
            "invoiceNo",
            "customer",
            "invoiceTotal",
            "No sales invoices yet.");

        RecentPurchasesListBox.ItemsSource = BuildRecentLines(
            purchasesTable,
            "purchaseDate",
            "purchaseNo",
            "supplier",
            "grandTotal",
            "No purchases yet.");

        WelcomeDateText.Text = DateTime.Today.ToString("dddd, MMMM d, yyyy", CultureInfo.InvariantCulture);
    }

    private DataTable LoadTableForDashboard(string moduleId, string titleFallback)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault(moduleId, titleFallback);
        return _recordStore.Load(schema);
    }

    private static decimal SumByMonth(DataTable table, string amountField, string dateField, int month, int year)
    {
        if (!table.Columns.Contains(amountField))
        {
            return 0;
        }

        decimal total = 0;
        foreach (DataRow row in table.Rows)
        {
            if (!TryReadDate(row, dateField, out var date))
            {
                continue;
            }

            if (date.Month != month || date.Year != year)
            {
                continue;
            }

            total += ReadDecimal(row, amountField, 0);
        }

        return total;
    }

    private static bool TryReadDate(DataRow row, string dateField, out DateTime value)
    {
        value = default;
        if (!row.Table.Columns.Contains(dateField))
        {
            return false;
        }

        var raw = row[dateField]?.ToString();
        return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out value) ||
               DateTime.TryParse(raw, out value);
    }

    private static List<string> BuildRecentLines(
        DataTable table,
        string dateField,
        string numberField,
        string partyField,
        string amountField,
        string emptyMessage)
    {
        var rows = table.Rows.Cast<DataRow>()
            .OrderByDescending(row => TryReadDate(row, dateField, out var date) ? date : DateTime.MinValue)
            .Take(6)
            .Select(row =>
            {
                var number = row.Table.Columns.Contains(numberField) ? row[numberField]?.ToString() ?? "-" : "-";
                var party = row.Table.Columns.Contains(partyField) ? row[partyField]?.ToString() ?? "-" : "-";
                var amount = ReadDecimal(row, amountField, 0);
                return $"{number}  |  {party}  |  {FormatCompactAmount(amount)}";
            })
            .ToList();

        if (rows.Count == 0)
        {
            rows.Add(emptyMessage);
        }

        return rows;
    }

    private static string FormatCompactAmount(decimal value)
    {
        var prefix = value < 0 ? "- " : string.Empty;
        var abs = Math.Abs(value);
        if (abs >= 1_000_000m)
        {
            return $"{prefix}{abs / 1_000_000m:0.##}M";
        }

        if (abs >= 1_000m)
        {
            return $"{prefix}{abs / 1_000m:0.##}K";
        }

        return $"{prefix}{abs:0.##}";
    }

    private void SqlButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        try
        {
            var script = _sqlBuilder.BuildCreateTableScript(_selectedSchema);
            var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var outputDirectory = Path.Combine(localData, "AsapErpClone", "Sql");
            Directory.CreateDirectory(outputDirectory);

            var fileName = $"{_selectedSchema.Id}.sql";
            var outputPath = Path.Combine(outputDirectory, fileName);
            File.WriteAllText(outputPath, script);

            StatusText.Text = $"SQL script generated at: {outputPath}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "SQL Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetButtonsEnabled(bool enabled)
    {
        AddButton.IsEnabled = enabled;
        AddButton.Content = "Add";
        if (!enabled)
        {
            EditButton.IsEnabled = false;
            DeleteButton.IsEnabled = false;
            UpdateChartOfAccountsToolbar();
            return;
        }

        UpdateSelectionButtonState();
        UpdateChartOfAccountsToolbar();
    }

    private void TryEnsureTransactionGlAccounts()
    {
        try
        {
            new ChartOfAccountPostingSetupService(_recordStore, _schemaCatalog).EnsureRequiredAccounts();
        }
        catch
        {
            // Do not block sales/purchase screens when chart data is incomplete.
        }
    }

    private void UpdateChartOfAccountsToolbar()
    {
        var isChart = _selectedSchema is not null && IsChartOfAccountsModule(_selectedSchema.Id);
        var isJournal = _selectedSchema is not null && IsJournalVoucherModule(_selectedSchema.Id);
        var isTransactionalGl =
            _selectedSchema is not null &&
            (IsSalesInvoiceModule(_selectedSchema.Id) || IsPurchaseModule(_selectedSchema.Id));
        var hasTable = _selectedTable is not null;
        var chartVisibility = isChart && hasTable ? Visibility.Visible : Visibility.Collapsed;
        var linkVisibility = (isChart || isJournal || isTransactionalGl) && hasTable
            ? Visibility.Visible
            : Visibility.Collapsed;

        LoadChartDefaultsButton.Visibility = chartVisibility;
        LoadChartDefaultsButton.IsEnabled = isChart && hasTable;
        LinkGlSystemButton.Visibility = linkVisibility;
        LinkGlSystemButton.IsEnabled = linkVisibility == Visibility.Visible;
    }

    private void LinkGlSystemButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        if (!IsChartOfAccountsModule(_selectedSchema.Id) &&
            !IsJournalVoucherModule(_selectedSchema.Id) &&
            !IsSalesInvoiceModule(_selectedSchema.Id) &&
            !IsPurchaseModule(_selectedSchema.Id))
        {
            return;
        }

        try
        {
            var linkResult = _generalLedgerLink.LinkSystem(
                _workflowService,
                tryPostDraftSales: IsJournalVoucherModule(_selectedSchema.Id) ||
                                  IsSalesInvoiceModule(_selectedSchema.Id));

            if (IsJournalVoucherModule(_selectedSchema.Id))
            {
                _selectedTable = _recordStore.Load(_selectedSchema);
                _activeView = _selectedTable.DefaultView;
                RecordsGrid.ItemsSource = _activeView;
                ApplyCurrentFilter();
            }

            StatusText.Text = linkResult.Summary;
            MessageBox.Show(this, linkResult.Summary, "Link System", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Link System", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LoadChartDefaultsButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSchema is null || _selectedTable is null || !IsChartOfAccountsModule(_selectedSchema.Id))
        {
            return;
        }

        var existingCount = _selectedTable.Rows.Count;
        var warning = existingCount > 0
            ? $"This will permanently delete all {existingCount} existing chart account(s) and replace them with the standard default chart.\n\n" +
              "Any custom accounts, codes, and parent links will be lost. Journal vouchers and other postings that reference removed account names may need review.\n\n" +
              "Do you want to continue?"
            : "Load the standard default chart of accounts?\n\n" +
              "This will create header groups and detail accounts required for sales, purchases, and financial reports.";

        var confirm = MessageBox.Show(
            this,
            warning,
            "Load Default Chart of Accounts",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var count = ChartOfAccountDefaultRecordsService.ReplaceWithDefaults(_selectedTable);
            NormalizeChartOfAccountRows(_selectedTable);
            ApplyCurrentFilter();
            PersistSelectedModule();

            var linkResult = _generalLedgerLink.LinkSystem(_workflowService, tryPostDraftSales: true);
            StatusText.Text = $"Loaded {count} default chart account(s) and saved. {linkResult.Summary}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Load Defaults", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SetDashboardMode(bool enabled)
    {
        if (enabled)
        {
            PosLauncherPanel.Visibility = Visibility.Collapsed;
            ReportsHostPanel.Visibility = Visibility.Collapsed;
        }

        DashboardScrollViewer.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        UpdateStandardModuleChromeVisibility();
    }

    private void SetPosMode(bool enabled)
    {
        if (enabled)
        {
            DashboardScrollViewer.Visibility = Visibility.Collapsed;
            ReportsHostPanel.Visibility = Visibility.Collapsed;
        }

        PosLauncherPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        UpdateStandardModuleChromeVisibility();
    }

    private void SetReportsMode(string? moduleId)
    {
        if (!string.IsNullOrWhiteSpace(moduleId))
        {
            DashboardScrollViewer.Visibility = Visibility.Collapsed;
            PosLauncherPanel.Visibility = Visibility.Collapsed;
            ReportsHostPanel.Visibility = Visibility.Visible;
            ReportsHostPanel.ShowReport(moduleId);
        }
        else
        {
            ReportsHostPanel.HideAll();
            ReportsHostPanel.Visibility = Visibility.Collapsed;
        }

        UpdateStandardModuleChromeVisibility();
    }

    private void UpdateStandardModuleChromeVisibility()
    {
        var showStandardGrid = DashboardScrollViewer.Visibility != Visibility.Visible &&
                               PosLauncherPanel.Visibility != Visibility.Visible &&
                               ReportsHostPanel.Visibility != Visibility.Visible;
        var chromeVisibility = showStandardGrid ? Visibility.Visible : Visibility.Collapsed;

        RecordsGrid.Visibility = chromeVisibility;
        FilterSectionBorder.Visibility = chromeVisibility;
        ToolbarSectionBorder.Visibility = chromeVisibility;
        var showAdd = showStandardGrid &&
                      _selectedSchema is not null &&
                      !IsStockLevelsModule(_selectedSchema.Id);
        AddButton.Visibility = showAdd ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LaunchPosButton_OnClick(object sender, RoutedEventArgs e)
    {
        OpenPosTerminal();
    }

    private void RecordsGrid_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateSelectionButtonState();
    }

    private void UpdateSelectionButtonState()
    {
        var hasSelection = RecordsGrid.SelectedItem is DataRowView;
        var hasModule = _selectedSchema is not null && _selectedTable is not null;
        EditButton.IsEnabled = hasModule && hasSelection;
        DeleteButton.IsEnabled = hasModule && hasSelection;
        if (hasModule &&
            hasSelection &&
            _selectedSchema is not null &&
            IsPurchaseOrderModule(_selectedSchema.Id) &&
            RecordsGrid.SelectedItem is DataRowView selectedRow &&
            IsReadOnlyPurchaseOrderStatus(ReadRowText(selectedRow.Row, "poStatus")))
        {
            EditButton.IsEnabled = false;
            DeleteButton.IsEnabled = false;
        }

        if (hasModule &&
            hasSelection &&
            _selectedSchema is not null &&
            IsSettingsUsersModule(_selectedSchema.Id) &&
            RecordsGrid.SelectedItem is DataRowView selectedUserRow &&
            SystemUserBootstrapService.IsProtectedSuperAdmin(selectedUserRow.Row))
        {
            DeleteButton.IsEnabled = false;
        }
    }

    private void PostButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        if (RecordsGrid.SelectedItem is not DataRowView selectedRow)
        {
            MessageBox.Show(this, "Select a row to post.", "Post Transaction", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            var result = _workflowService.Post(_selectedSchema, _selectedTable, selectedRow.Row);
            PersistSelectedModule();
            _generalLedgerLink.LinkSystem(_workflowService);
            RefreshLiveProductStockAfterInventoryChange();
            RecordsGrid.Items.Refresh();
            ApplyCurrentFilter();
            StatusText.Text = result.Summary;
            MessageBox.Show(
                this,
                string.Join(Environment.NewLine, result.Details),
                result.Summary,
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Posting Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LinesButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        if (RecordsGrid.SelectedItem is not DataRowView selectedRow)
        {
            MessageBox.Show(this, "Select a row to manage line items.", "Line Items", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!TryGetDocumentNo(_selectedSchema.Id, selectedRow.Row, out var documentNo))
        {
            MessageBox.Show(
                this,
                "This row requires Purchase No or Invoice No before line items can be managed.",
                "Line Items",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var storageFile = ResolveLineStorageFile(_selectedSchema.Id);
        var existingLines = _documentLineStore.Load(storageFile, documentNo);
        var lineMode = IsPurchaseModule(_selectedSchema.Id)
            ? "purchase"
            : IsSalesModule(_selectedSchema.Id) || IsPosModule(_selectedSchema.Id)
                ? "sales"
                : "generic";
        var editor = new DocumentLinesWindow(_selectedSchema.Title, documentNo, existingLines, lineMode) { Owner = this };
        if (editor.ShowDialog() != true)
        {
            return;
        }

        _documentLineStore.Save(storageFile, documentNo, editor.Lines);
        if (TryRecalculateFromLines(_selectedSchema.Id, selectedRow.Row, out var summary))
        {
            _recordStore.Save(_selectedSchema, _selectedTable);
        }

        RecordsGrid.Items.Refresh();
        StatusText.Text = summary;
        ApplyCurrentFilter();
    }

    private void RecalculateButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        if (RecordsGrid.SelectedItem is not DataRowView selectedRow)
        {
            MessageBox.Show(this, "Select a row to recalculate.", "Recalculate", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!TryRecalculateFromLines(_selectedSchema.Id, selectedRow.Row, out var summary))
        {
            MessageBox.Show(this, summary, "Recalculate", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _recordStore.Save(_selectedSchema, _selectedTable);
        RecordsGrid.Items.Refresh();
        StatusText.Text = summary;
        ApplyCurrentFilter();
    }

    private bool TryRecalculateFromLines(string moduleId, DataRow row, out string summary)
    {
        summary = "No line items found.";
        if (!TryGetDocumentNo(moduleId, row, out var documentNo))
        {
            summary = "Document number is missing. Save Purchase No / Invoice No first.";
            return false;
        }

        var lines = _documentLineStore.Load(ResolveLineStorageFile(moduleId), documentNo);
        if (lines.Count == 0)
        {
            summary = $"No line items found for document '{documentNo}'.";
            return false;
        }

        var taxPercent = ReadDecimal(row, "taxPercent", 0);
        var discount = ReadDecimal(row, "discount", 0);
        var totals = _documentCalculationService.Calculate(lines, taxPercent, discount);

        ApplyTotalsToRow(moduleId, row, totals, lines);
        summary = $"Recalculated {lines.Count} line(s): Subtotal {totals.Subtotal:0.00}, Tax {totals.TaxAmount:0.00}, Total {totals.Total:0.00}.";
        return true;
    }

    private static bool TryGetDocumentNo(string moduleId, DataRow row, out string documentNo)
    {
        documentNo = string.Empty;
        if (IsPurchaseModule(moduleId))
        {
            documentNo = row.Table.Columns.Contains("purchaseNo")
                ? row["purchaseNo"]?.ToString() ?? string.Empty
                : string.Empty;
        }
        else if (IsSalesModule(moduleId) || IsPosModule(moduleId))
        {
            documentNo = row.Table.Columns.Contains("invoiceNo")
                ? row["invoiceNo"]?.ToString() ?? string.Empty
                : string.Empty;
        }

        documentNo = documentNo.Trim();
        return !string.IsNullOrWhiteSpace(documentNo);
    }

    private static string ResolveLineStorageFile(string moduleId)
    {
        if (IsPurchaseModule(moduleId))
        {
            return "purchase-lines.json";
        }

        if (IsSalesOrderModule(moduleId))
        {
            return "sales-orders-lines.json";
        }

        if (IsSalesModule(moduleId) || IsPosModule(moduleId))
        {
            return "sales-lines.json";
        }

        return "document-lines.json";
    }

    private static bool IsPurchaseModule(string moduleId) =>
        moduleId.StartsWith("purchases", StringComparison.OrdinalIgnoreCase);

    private static bool IsPurchaseOrderModule(string moduleId) =>
        moduleId.StartsWith("purchase-orders", StringComparison.OrdinalIgnoreCase);

    private static bool IsDashboardModule(string moduleId) =>
        moduleId.Equals("dashboard", StringComparison.OrdinalIgnoreCase);

    private static bool IsStockAdjustmentModule(string moduleId) =>
        moduleId.Equals("stock-adjustments", StringComparison.OrdinalIgnoreCase);

    private static bool IsStockLevelsModule(string moduleId) =>
        moduleId.Equals("stock-levels", StringComparison.OrdinalIgnoreCase);

    private static bool IsStockTransferModule(string moduleId) =>
        moduleId.Equals("stock-transfers", StringComparison.OrdinalIgnoreCase);

    private static bool IsSalesOrderModule(string moduleId) =>
        moduleId.Equals("sales-orders", StringComparison.OrdinalIgnoreCase);

    private static bool IsSalesReturnModule(string moduleId) =>
        moduleId.Equals("sales-returns", StringComparison.OrdinalIgnoreCase);

    private static bool IsPurchaseReturnModule(string moduleId) =>
        moduleId.Equals("purchase-returns", StringComparison.OrdinalIgnoreCase);

    private static bool IsPosModule(string moduleId) =>
        moduleId.Equals("sales-pos", StringComparison.OrdinalIgnoreCase);

    private static bool IsReportsModule(string moduleId) =>
        moduleId.StartsWith("reports-", StringComparison.OrdinalIgnoreCase);

    private static bool IsSalesModule(string moduleId) =>
        moduleId.StartsWith("sales", StringComparison.OrdinalIgnoreCase) &&
        !IsSalesOrderModule(moduleId) &&
        !IsSalesReturnModule(moduleId) &&
        !IsPosModule(moduleId);

    private static bool IsSalesInvoiceModule(string moduleId) =>
        moduleId.Equals("sales-list", StringComparison.OrdinalIgnoreCase) ||
        moduleId.Equals("sales-create", StringComparison.OrdinalIgnoreCase) ||
        IsPosModule(moduleId);

    private static bool IsProductModule(string moduleId) =>
        moduleId.Equals("products-list", StringComparison.OrdinalIgnoreCase) ||
        moduleId.Equals("products-create", StringComparison.OrdinalIgnoreCase);

    private static bool IsProductCategoryModule(string moduleId) =>
        moduleId.Equals("product-categories", StringComparison.OrdinalIgnoreCase);

    private static bool IsProductBrandModule(string moduleId) =>
        moduleId.Equals("product-brands", StringComparison.OrdinalIgnoreCase);

    private static bool IsProductUnitModule(string moduleId) =>
        moduleId.Equals("product-units", StringComparison.OrdinalIgnoreCase);

    private static bool IsChartOfAccountsModule(string moduleId) =>
        moduleId.Equals("accounting-chart-of-accounts", StringComparison.OrdinalIgnoreCase);

    private static bool IsPaymentAccountsModule(string moduleId) =>
        moduleId.Equals("accounting-payment-accounts", StringComparison.OrdinalIgnoreCase);

    private static bool IsJournalVoucherModule(string moduleId) =>
        moduleId.Equals("accounting-journal-vouchers", StringComparison.OrdinalIgnoreCase);

    private static bool IsSettingsPrefixModule(string moduleId) =>
        moduleId.Equals("settings-prefixes", StringComparison.OrdinalIgnoreCase);

    private static bool IsSettingsSalesPersonModule(string moduleId) =>
        moduleId.Equals("settings-sales-persons", StringComparison.OrdinalIgnoreCase);

    private static bool IsSettingsUsersModule(string moduleId) =>
        moduleId.Equals("admin-users", StringComparison.OrdinalIgnoreCase);

    private static bool IsDocumentModule(string moduleId) =>
        IsPurchaseModule(moduleId) || IsSalesModule(moduleId) || IsPosModule(moduleId);

    private static bool IsAutoPostOnSaveModule(string moduleId) =>
        IsPurchaseModule(moduleId) || IsSalesModule(moduleId);

    private static bool IsReadOnlyPurchaseOrderStatus(string status)
    {
        return status.Equals("Completed", StringComparison.OrdinalIgnoreCase) ||
               status.Equals("Received", StringComparison.OrdinalIgnoreCase) ||
               status.Equals("Closed", StringComparison.OrdinalIgnoreCase) ||
               status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshPurchaseOrderRowFromStore(DataRowView rowView, string poNo)
    {
        if (_selectedSchema is null || string.IsNullOrWhiteSpace(poNo))
        {
            return;
        }

        try
        {
            var freshTable = _recordStore.Load(_selectedSchema);
            var freshRow = freshTable.Rows.Cast<DataRow>()
                .FirstOrDefault(row =>
                    row.Table.Columns.Contains("poNo") &&
                    ReadRowText(row, "poNo").Equals(poNo, StringComparison.OrdinalIgnoreCase));
            if (freshRow is null)
            {
                return;
            }

            foreach (DataColumn column in rowView.Row.Table.Columns)
            {
                if (freshRow.Table.Columns.Contains(column.ColumnName))
                {
                    rowView.Row[column.ColumnName] = freshRow[column.ColumnName];
                }
            }
        }
        catch
        {
            // Keep the in-memory row if refresh fails.
        }
    }

    private static string GenerateNextDocumentNumber(DataTable table, string column, string prefix)
    {
        var max = 0;
        if (!table.Columns.Contains(column))
        {
            return $"{prefix}-{DateTime.Today:yyyy}-{1:0000}";
        }

        foreach (DataRow row in table.Rows)
        {
            var raw = row[column]?.ToString() ?? string.Empty;
            var digits = new string(raw.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            if (int.TryParse(digits, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
            {
                max = Math.Max(max, value);
            }
        }

        return $"{prefix}-{DateTime.Today:yyyy}-{(max + 1):0000}";
    }

    private static string GenerateNextProductSku(DataTable table)
    {
        const string column = "sku";
        const string prefix = "PRD";
        if (!table.Columns.Contains(column))
        {
            return $"{prefix}-{1:0000}";
        }

        var max = 0;
        foreach (DataRow row in table.Rows)
        {
            var raw = row[column]?.ToString() ?? string.Empty;
            var digits = new string(raw.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            if (int.TryParse(digits, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
            {
                max = Math.Max(max, value);
            }
        }

        return $"{prefix}-{(max + 1):0000}";
    }

    private static decimal ReadDecimal(DataRow row, string column, decimal fallback)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var text = row[column]?.ToString();
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    private static void ApplyTotalsToRow(string moduleId, DataRow row, DocumentTotals totals, IReadOnlyList<DocumentLine> lines)
    {
        if (row.Table.Columns.Contains("subtotal"))
        {
            row["subtotal"] = totals.Subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (row.Table.Columns.Contains("taxAmount"))
        {
            row["taxAmount"] = totals.TaxAmount.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (row.Table.Columns.Contains("lineItemsCount"))
        {
            row["lineItemsCount"] = lines.Count.ToString(CultureInfo.InvariantCulture);
        }

        if (row.Table.Columns.Contains("quantity"))
        {
            row["quantity"] = totals.TotalQuantity.ToString("0.##", CultureInfo.InvariantCulture);
        }

        if (lines.Count > 0)
        {
            if (row.Table.Columns.Contains("sku"))
            {
                row["sku"] = lines[0].Sku;
            }

            if (row.Table.Columns.Contains("productName"))
            {
                row["productName"] = lines[0].ProductName;
            }
        }

        if (moduleId.StartsWith("purchase", StringComparison.OrdinalIgnoreCase) && row.Table.Columns.Contains("grandTotal"))
        {
            row["grandTotal"] = totals.Total.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (moduleId.StartsWith("sales", StringComparison.OrdinalIgnoreCase) && row.Table.Columns.Contains("invoiceTotal"))
        {
            row["invoiceTotal"] = totals.Total.ToString("0.00", CultureInfo.InvariantCulture);
        }
    }

    private void NormalizeContactRows(DataTable table)
    {
        var prefixes = GetContactPrefixSettings();
        foreach (DataRow row in table.Rows)
        {
            EnsureContactDefaults(row, table);
            EnsureContactCode(row, table, prefixes);
        }
    }

    private static void EnsureContactCode(DataRow row, DataTable table, ContactPrefixSettings prefixes)
    {
        if (!table.Columns.Contains("contactCode"))
        {
            return;
        }

        var contactType = ReadRowText(row, "contactType");
        var expectedPrefix = ResolveContactPrefixByType(contactType, prefixes);
        var existingCode = ReadRowText(row, "contactCode");
        if (TryParseContactCodeSequence(existingCode, expectedPrefix, out _))
        {
            return;
        }

        var nextSequence = GetNextContactCodeSequence(table, expectedPrefix) + 1;
        row["contactCode"] = FormatContactCode(expectedPrefix, nextSequence);
    }

    private static string ResolveContactPrefixByType(string contactType, ContactPrefixSettings prefixes)
    {
        if (contactType.Contains("supplier", StringComparison.OrdinalIgnoreCase) &&
            !contactType.Contains("customer", StringComparison.OrdinalIgnoreCase))
        {
            return prefixes.SupplierPrefix;
        }

        if (contactType.Contains("customer", StringComparison.OrdinalIgnoreCase))
        {
            return prefixes.CustomerPrefix;
        }

        return "CNT";
    }

    private static int GetNextContactCodeSequence(DataTable table, string prefix)
    {
        var max = 0;
        foreach (DataRow row in table.Rows)
        {
            if (TryParseContactCodeSequence(ReadRowText(row, "contactCode"), prefix, out var sequence))
            {
                max = Math.Max(max, sequence);
            }
        }

        return max;
    }

    private static bool TryParseContactCodeSequence(string contactCode, string prefix, out int sequence)
    {
        sequence = 0;
        if (string.IsNullOrWhiteSpace(contactCode) || string.IsNullOrWhiteSpace(prefix))
        {
            return false;
        }

        var expectedStart = $"{prefix}-";
        if (!contactCode.StartsWith(expectedStart, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var suffix = contactCode[expectedStart.Length..];
        return int.TryParse(suffix, NumberStyles.Any, CultureInfo.InvariantCulture, out sequence);
    }

    private static string FormatContactCode(string prefix, int sequence)
    {
        return $"{prefix}-{sequence:000}";
    }

    private ContactPrefixSettings GetContactPrefixSettings()
    {
        try
        {
            var prefixSchema = _schemaCatalog.GetSchemaOrDefault("settings-prefixes", "Prefix Setup");
            var prefixTable = _recordStore.Load(prefixSchema);
            if (prefixTable.Rows.Count == 0)
            {
                return DefaultContactPrefixes;
            }

            var row = prefixTable.Rows[0];
            var customerPrefix = NormalizePrefixValue(ReadRowText(row, "customerPrefix"), DefaultContactPrefixes.CustomerPrefix);
            var supplierPrefix = NormalizePrefixValue(ReadRowText(row, "supplierPrefix"), DefaultContactPrefixes.SupplierPrefix);
            return new ContactPrefixSettings(customerPrefix, supplierPrefix);
        }
        catch
        {
            return DefaultContactPrefixes;
        }
    }

    private static string NormalizePrefixValue(string prefix, string fallback)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return fallback;
        }

        return prefix.Trim();
    }

    private static void EnsureContactDefaults(DataRow row, DataTable table)
    {
        if (table.Columns.Contains("contactName") && string.IsNullOrWhiteSpace(row["contactName"]?.ToString()))
        {
            var businessName = table.Columns.Contains("businessName") ? row["businessName"]?.ToString() ?? string.Empty : string.Empty;
            var first = table.Columns.Contains("firstName") ? row["firstName"]?.ToString() ?? string.Empty : string.Empty;
            var last = table.Columns.Contains("lastName") ? row["lastName"]?.ToString() ?? string.Empty : string.Empty;
            var merged = $"{first} {last}".Trim();
            var fallbackName = string.IsNullOrWhiteSpace(businessName) ? merged : businessName.Trim();
            row["contactName"] = string.IsNullOrWhiteSpace(fallbackName) ? "Unnamed Contact" : fallbackName;
        }

        if (table.Columns.Contains("businessType") && string.IsNullOrWhiteSpace(row["businessType"]?.ToString()))
        {
            row["businessType"] = "Individual";
        }

        if (table.Columns.Contains("manager") && string.IsNullOrWhiteSpace(row["manager"]?.ToString()))
        {
            var clientManager = table.Columns.Contains("clientManager")
                ? row["clientManager"]?.ToString() ?? string.Empty
                : string.Empty;
            row["manager"] = string.IsNullOrWhiteSpace(clientManager) ? "All Managers" : clientManager;
        }

        if (table.Columns.Contains("filer") && string.IsNullOrWhiteSpace(row["filer"]?.ToString()))
        {
            row["filer"] = "Filer";
        }

        if (table.Columns.Contains("status") && string.IsNullOrWhiteSpace(row["status"]?.ToString()))
        {
            row["status"] = "Active";
        }

        if (table.Columns.Contains("country") && string.IsNullOrWhiteSpace(row["country"]?.ToString()))
        {
            row["country"] = "Pakistan";
        }

        if (table.Columns.Contains("opening"))
        {
            var opening = decimal.TryParse(row["opening"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedOpening)
                ? parsedOpening
                : 0m;
            row["opening"] = opening.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (table.Columns.Contains("advance"))
        {
            var advance = decimal.TryParse(row["advance"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedAdvance)
                ? parsedAdvance
                : 0m;
            row["advance"] = advance.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (table.Columns.Contains("closing"))
        {
            var opening = decimal.TryParse(table.Columns.Contains("opening") ? row["opening"]?.ToString() : "0", NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedOpening)
                ? parsedOpening
                : 0m;
            var advance = decimal.TryParse(table.Columns.Contains("advance") ? row["advance"]?.ToString() : "0", NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedAdvance)
                ? parsedAdvance
                : 0m;
            row["closing"] = (opening + advance).ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (table.Columns.Contains("balance"))
        {
            var closing = decimal.TryParse(table.Columns.Contains("closing") ? row["closing"]?.ToString() : "0", NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedClosing)
                ? parsedClosing
                : 0m;
            row["balance"] = closing.ToString("0.00", CultureInfo.InvariantCulture);
        }
    }

    private void EnsurePrefixSettingsDefaults(DataTable table)
    {
        if (_selectedSchema is null || !IsSettingsPrefixModule(_selectedSchema.Id))
        {
            return;
        }

        var changed = false;
        DataRow row;
        if (table.Rows.Count == 0)
        {
            row = table.NewRow();
            table.Rows.Add(row);
            changed = true;
        }
        else
        {
            row = table.Rows[0];
        }

        changed |= SetDefaultValue(row, "customerPrefix", DefaultContactPrefixes.CustomerPrefix);
        changed |= SetDefaultValue(row, "supplierPrefix", DefaultContactPrefixes.SupplierPrefix);

        if (changed)
        {
            _recordStore.Save(_selectedSchema, table);
        }
    }

    private void EnsureDefaultAdminUser(DataTable table)
    {
        if (_selectedSchema is null || !IsSettingsUsersModule(_selectedSchema.Id))
        {
            return;
        }

        if (SystemUserBootstrapService.EnsureSuperAdminRow(table))
        {
            _recordStore.Save(_selectedSchema, table);
        }
    }

    private static bool SetDefaultValue(DataRow row, string columnName, string defaultValue)
    {
        if (!row.Table.Columns.Contains(columnName))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(row[columnName]?.ToString()))
        {
            return false;
        }

        row[columnName] = defaultValue;
        return true;
    }

    private static void NormalizeChartOfAccountRows(DataTable table)
    {
        if (table.Rows.Count == 0)
        {
            return;
        }

        var parentNames = table.Rows
            .Cast<DataRow>()
            .Select(row => ReadRowText(row, "parentAccount"))
            .Where(parent => !string.IsNullOrWhiteSpace(parent))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (DataRow row in table.Rows)
        {
            if (table.Columns.Contains("parentAccount") &&
                ReadRowText(row, "parentAccount").Equals("None (Root Account)", StringComparison.OrdinalIgnoreCase))
            {
                row["parentAccount"] = string.Empty;
            }

            if (table.Columns.Contains("status"))
            {
                var status = ReadRowText(row, "status");
                if (string.IsNullOrWhiteSpace(status) && table.Columns.Contains("active"))
                {
                    status = ReadRowText(row, "active").Equals("true", StringComparison.OrdinalIgnoreCase)
                        ? "Active"
                        : "Inactive";
                }

                row["status"] = string.IsNullOrWhiteSpace(status) ? "Active" : status;
            }

            if (table.Columns.Contains("openingBalance"))
            {
                var opening = decimal.TryParse(row["openingBalance"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedOpening)
                    ? parsedOpening
                    : 0m;
                row["openingBalance"] = opening.ToString("0.00", CultureInfo.InvariantCulture);
            }

            if (table.Columns.Contains("accountClass"))
            {
                var accountClass = ReadRowText(row, "accountClass");
                if (string.IsNullOrWhiteSpace(accountClass))
                {
                    var accountName = ReadRowText(row, "accountName");
                    row["accountClass"] = parentNames.Contains(accountName) ? "Header (Group)" : "Detail Account";
                }
            }

            if (table.Columns.Contains("active"))
            {
                var isActive = !ReadRowText(row, "status").Equals("Inactive", StringComparison.OrdinalIgnoreCase);
                row["active"] = isActive ? "true" : "false";
            }
        }

        if (!table.Columns.Contains("level"))
        {
            return;
        }

        var rowByName = new Dictionary<string, DataRow>(StringComparer.OrdinalIgnoreCase);
        foreach (DataRow row in table.Rows)
        {
            var accountName = ReadRowText(row, "accountName");
            if (!string.IsNullOrWhiteSpace(accountName) && !rowByName.ContainsKey(accountName))
            {
                rowByName[accountName] = row;
            }
        }

        foreach (DataRow row in table.Rows)
        {
            var level = ResolveChartLevel(row, rowByName, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            row["level"] = level.ToString(CultureInfo.InvariantCulture);
        }

        static int ResolveChartLevel(DataRow row, IReadOnlyDictionary<string, DataRow> lookup, HashSet<string> trail)
        {
            var accountName = ReadRowText(row, "accountName");
            if (string.IsNullOrWhiteSpace(accountName) || !trail.Add(accountName))
            {
                return 0;
            }

            var parentName = ReadRowText(row, "parentAccount");
            if (string.IsNullOrWhiteSpace(parentName) || !lookup.TryGetValue(parentName, out var parentRow))
            {
                return 0;
            }

            return 1 + ResolveChartLevel(parentRow, lookup, trail);
        }
    }

    private static void NormalizePaymentAccountRows(DataTable table)
    {
        if (!table.Columns.Contains("status"))
        {
            return;
        }

        foreach (DataRow row in table.Rows)
        {
            row["status"] = NormalizePaymentAccountStatus(ReadRowText(row, "status"));
        }
    }

    private static string NormalizePaymentAccountStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return "Active";
        }

        if (status.Contains("Inactive", StringComparison.OrdinalIgnoreCase))
        {
            return "Inactive";
        }

        if (status.Contains("Active", StringComparison.OrdinalIgnoreCase))
        {
            return "Active";
        }

        return status.Trim();
    }

    private bool TryPrepareChartOfAccountValues(
        IDictionary<string, string?> values,
        DataRow? currentRow,
        out string validationMessage)
    {
        validationMessage = string.Empty;
        if (_selectedTable is null)
        {
            validationMessage = "Chart of accounts table is not loaded.";
            return false;
        }

        var accountCode = ReadValue(values, "accountCode");
        var accountName = ReadValue(values, "accountName");
        var accountType = ReadValue(values, "accountType");
        var parentAccount = ReadValue(values, "parentAccount");
        var accountClass = ReadValue(values, "accountClass", "Detail Account");
        var status = ReadValue(values, "status", "Active");
        var openingBalance = decimal.TryParse(
            ReadValue(values, "openingBalance", "0"),
            NumberStyles.Any,
            CultureInfo.InvariantCulture,
            out var parsedOpeningBalance)
            ? parsedOpeningBalance
            : 0m;

        if (string.IsNullOrWhiteSpace(accountCode))
        {
            validationMessage = "Account Code is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(accountName))
        {
            validationMessage = "Account Name is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(accountType))
        {
            validationMessage = "Account Type is required.";
            return false;
        }

        foreach (DataRow row in _selectedTable.Rows)
        {
            if (currentRow is not null && ReferenceEquals(row, currentRow))
            {
                continue;
            }

            if (ReadRowText(row, "accountCode").Equals(accountCode, StringComparison.OrdinalIgnoreCase))
            {
                validationMessage = $"Account Code '{accountCode}' already exists.";
                return false;
            }

            if (ReadRowText(row, "accountName").Equals(accountName, StringComparison.OrdinalIgnoreCase))
            {
                validationMessage = $"Account Name '{accountName}' already exists.";
                return false;
            }
        }

        if (accountClass.StartsWith("Detail", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(parentAccount))
        {
            validationMessage = "Detail accounts must have a parent account.";
            return false;
        }

        var currentAccountName = currentRow is null ? string.Empty : ReadRowText(currentRow, "accountName");
        if (!string.IsNullOrWhiteSpace(parentAccount))
        {
            var parentRow = FindChartAccountRowByName(_selectedTable, parentAccount);
            if (parentRow is null)
            {
                validationMessage = $"Parent account '{parentAccount}' does not exist.";
                return false;
            }

            var parentClass = ReadRowText(parentRow, "accountClass");
            var parentName = ReadRowText(parentRow, "accountName");
            var parentCanHaveChildren = parentClass.StartsWith("Header", StringComparison.OrdinalIgnoreCase) ||
                                        HasDirectChartChildren(_selectedTable, parentName);
            if (!parentCanHaveChildren)
            {
                validationMessage = $"Parent account '{parentName}' is not a header account.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(currentAccountName))
            {
                if (parentName.Equals(currentAccountName, StringComparison.OrdinalIgnoreCase))
                {
                    validationMessage = "An account cannot be its own parent.";
                    return false;
                }

                if (IsCircularChartParentSelection(_selectedTable, parentName, currentAccountName))
                {
                    validationMessage = "Selected parent is inside the current account hierarchy.";
                    return false;
                }
            }

            var parentType = ReadRowText(parentRow, "accountType");
            if (!string.IsNullOrWhiteSpace(parentType))
            {
                accountType = parentType;
            }
        }

        if (currentRow is not null &&
            accountClass.StartsWith("Detail", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(currentAccountName) &&
            HasDirectChartChildren(_selectedTable, currentAccountName))
        {
            validationMessage = "Header accounts with child accounts cannot be converted to detail accounts.";
            return false;
        }

        values["accountCode"] = accountCode;
        values["accountName"] = accountName;
        values["accountType"] = accountType;
        values["parentAccount"] = parentAccount;
        values["accountClass"] = accountClass;
        values["status"] = status;
        values["openingBalance"] = openingBalance.ToString("0.00", CultureInfo.InvariantCulture);
        values["description"] = ReadValue(values, "description");
        values["level"] = "0";

        if (_selectedTable.Columns.Contains("active"))
        {
            values["active"] = status.Equals("Inactive", StringComparison.OrdinalIgnoreCase)
                ? "false"
                : "true";
        }

        return true;
    }

    private bool TryPrepareJournalVoucherValues(
        IDictionary<string, string?> values,
        DataRow? currentRow,
        out string validationMessage)
    {
        validationMessage = string.Empty;
        if (_selectedTable is null)
        {
            validationMessage = "Journal vouchers table is not loaded.";
            return false;
        }

        var voucherNo = ReadValue(values, "voucherNo");
        var voucherDateRaw = ReadValue(values, "voucherDate");
        var debitAccountRaw = ReadValue(values, "debitAccount");
        var creditAccountRaw = ReadValue(values, "creditAccount");
        var amountRaw = ReadValue(values, "amount");
        var reference = ReadValue(values, "reference");
        var narration = ReadValue(values, "narration");
        var sourceModule = ReadValue(values, "sourceModule");
        var sourceDocument = ReadValue(values, "sourceDocument");
        var isAutoPosted = ReadValue(values, "isAutoPosted", "false");

        if (string.IsNullOrWhiteSpace(voucherNo))
        {
            validationMessage = "Voucher No is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(voucherDateRaw) ||
            !DateTime.TryParse(voucherDateRaw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var voucherDate))
        {
            validationMessage = "Voucher Date is invalid.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(debitAccountRaw))
        {
            validationMessage = "Debit Account is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(creditAccountRaw))
        {
            validationMessage = "Credit Account is required.";
            return false;
        }

        if (debitAccountRaw.Equals(creditAccountRaw, StringComparison.OrdinalIgnoreCase))
        {
            validationMessage = "Debit and Credit accounts cannot be the same.";
            return false;
        }

        if (!decimal.TryParse(amountRaw, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount) || amount <= 0)
        {
            validationMessage = "Amount must be greater than zero.";
            return false;
        }

        foreach (DataRow row in _selectedTable.Rows)
        {
            if (currentRow is not null && ReferenceEquals(row, currentRow))
            {
                continue;
            }

            if (ReadRowText(row, "voucherNo").Equals(voucherNo, StringComparison.OrdinalIgnoreCase))
            {
                validationMessage = $"Voucher No '{voucherNo}' already exists.";
                return false;
            }
        }

        try
        {
            var debitAccount = _chartAccountValidation.ResolvePostingAccount(debitAccountRaw);
            var creditAccount = _chartAccountValidation.ResolvePostingAccount(creditAccountRaw);
            values["debitAccount"] = debitAccount.AccountName;
            values["creditAccount"] = creditAccount.AccountName;
        }
        catch (InvalidOperationException ex)
        {
            validationMessage = ex.Message;
            return false;
        }

        values["voucherNo"] = voucherNo;
        values["voucherDate"] = voucherDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        values["reference"] = reference;
        values["amount"] = amount.ToString("0.00", CultureInfo.InvariantCulture);
        values["narration"] = narration;
        values["sourceModule"] = sourceModule;
        values["sourceDocument"] = sourceDocument;
        values["isAutoPosted"] = isAutoPosted.Equals("true", StringComparison.OrdinalIgnoreCase) ? "true" : "false";

        return true;
    }

    private static void UpdateChartParentReferencesForRename(DataTable table, string previousAccountName, string newAccountName)
    {
        if (string.IsNullOrWhiteSpace(previousAccountName) ||
            string.IsNullOrWhiteSpace(newAccountName) ||
            previousAccountName.Equals(newAccountName, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (DataRow row in table.Rows)
        {
            if (ReadRowText(row, "parentAccount").Equals(previousAccountName, StringComparison.OrdinalIgnoreCase))
            {
                row["parentAccount"] = newAccountName;
            }
        }
    }

    private static bool HasDirectChartChildren(DataTable table, string accountName)
    {
        if (string.IsNullOrWhiteSpace(accountName))
        {
            return false;
        }

        foreach (DataRow row in table.Rows)
        {
            if (ReadRowText(row, "parentAccount").Equals(accountName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsCircularChartParentSelection(DataTable table, string selectedParentName, string currentAccountName)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cursor = selectedParentName;
        while (!string.IsNullOrWhiteSpace(cursor) && seen.Add(cursor))
        {
            if (cursor.Equals(currentAccountName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var row = FindChartAccountRowByName(table, cursor);
            cursor = row is null ? string.Empty : ReadRowText(row, "parentAccount");
        }

        return false;
    }

    private static DataRow? FindChartAccountRowByName(DataTable table, string accountName)
    {
        if (string.IsNullOrWhiteSpace(accountName))
        {
            return null;
        }

        foreach (DataRow row in table.Rows)
        {
            if (ReadRowText(row, "accountName").Equals(accountName, StringComparison.OrdinalIgnoreCase))
            {
                return row;
            }
        }

        return null;
    }

    private static string ReadValue(IDictionary<string, string?> values, string key, string fallback = "")
    {
        if (!values.TryGetValue(key, out var value))
        {
            return fallback;
        }

        return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
    }

    private void ConfigureGridColumns()
    {
        RecordsGrid.Columns.Clear();
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            ConfigureContactsGridColumns();
            return;
        }

        if (IsStockLevelsModule(_selectedSchema.Id))
        {
            ConfigureStockLevelsGridColumns();
            return;
        }

        if (IsSalesOrderModule(_selectedSchema.Id))
        {
            ConfigureSalesOrdersGridColumns();
            return;
        }

        if (IsSalesInvoiceModule(_selectedSchema.Id))
        {
            ConfigureSalesInvoicesGridColumns();
            return;
        }

        if (IsPurchaseModule(_selectedSchema.Id))
        {
            ConfigurePurchasesGridColumns();
            return;
        }

        if (IsPurchaseOrderModule(_selectedSchema.Id))
        {
            ConfigurePurchaseOrdersGridColumns();
            return;
        }

        if (IsPurchaseReturnModule(_selectedSchema.Id))
        {
            NormalizePurchaseReturnDisplayFields();
            ConfigurePurchaseReturnsGridColumns();
            return;
        }

        if (IsChartOfAccountsModule(_selectedSchema.Id))
        {
            ConfigureChartOfAccountsGridColumns();
            return;
        }

        if (IsPaymentAccountsModule(_selectedSchema.Id))
        {
            ConfigurePaymentAccountsGridColumns();
            return;
        }

        if (IsSettingsUsersModule(_selectedSchema.Id))
        {
            ConfigureUsersGridColumns();
            return;
        }

        var displayKeys = _selectedSchema.Fields.Select(field => field.Key).ToList();
        if (IsProductModule(_selectedSchema.Id))
        {
            displayKeys =
            [
                "sku",
                "name",
                "category",
                "unit",
                "brand",
                "costPrice",
                "salePrice",
                "stock",
                "status"
            ];
        }

        foreach (var fieldKey in displayKeys)
        {
            var field = _selectedSchema.Fields.FirstOrDefault(item =>
                string.Equals(item.Key, fieldKey, StringComparison.OrdinalIgnoreCase));
            if (field is null)
            {
                continue;
            }

            if (!_selectedTable.Columns.Contains(field.Key))
            {
                continue;
            }

            var binding = new Binding($"[{field.Key}]");
            if (field.Type.Equals("currency", StringComparison.OrdinalIgnoreCase))
            {
                binding.StringFormat = "{}{0:0.00}";
            }

            var column = new DataGridTextColumn
            {
                Header = field.Label,
                Binding = binding,
                Width = DataGridLength.Auto,
                IsReadOnly = true
            };

            RecordsGrid.Columns.Add(column);
        }

        var actions = new DataGridTemplateColumn
        {
            Header = "Actions",
            CellTemplate = BuildActionsTemplate(),
            Width = new DataGridLength(120)
        };
        RecordsGrid.Columns.Add(actions);
    }

    private void ConfigureUsersGridColumns()
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        string[] displayKeys =
        [
            "fullName",
            "username",
            "email",
            "role",
            "phone",
            "lastLogin",
            "status"
        ];

        foreach (var fieldKey in displayKeys)
        {
            var field = _selectedSchema.Fields.FirstOrDefault(item =>
                string.Equals(item.Key, fieldKey, StringComparison.OrdinalIgnoreCase));
            if (field is null || !_selectedTable.Columns.Contains(field.Key))
            {
                continue;
            }

            RecordsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = field.Label,
                Binding = new Binding($"[{field.Key}]"),
                Width = DataGridLength.Auto,
                IsReadOnly = true
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Actions",
            CellTemplate = BuildUsersActionsTemplate(),
            Width = new DataGridLength(120)
        });
    }

    private void ConfigureContactsGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        ApplyContactsGridLayout();

        if (_selectedTable.Columns.Contains("contactCode"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "contactCode",
                "#",
                ContactGridWidths.Code,
                TextAlignment.Left,
                FontWeights.SemiBold));
        }

        if (_selectedTable.Columns.Contains("contactType"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "TYPE",
                Width = ContactGridWidths.Type,
                MinWidth = 132,
                CellTemplate = BuildContactBadgeTemplate("contactType")
            });
        }

        if (_selectedTable.Columns.Contains("contactName"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "NAME",
                Width = ContactGridWidths.Name,
                MinWidth = 160,
                CellTemplate = BuildContactNameTemplate("contactName")
            });
        }

        if (_selectedTable.Columns.Contains("businessName"))
        {
            var businessColumn = CreateContactTextColumn(
                "businessName",
                "BUSINESS",
                ContactGridWidths.Business,
                TextAlignment.Left,
                FontWeights.Normal);
            businessColumn.MinWidth = 150;
            RecordsGrid.Columns.Add(businessColumn);
        }

        if (_selectedTable.Columns.Contains("mobile"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "mobile",
                "MOBILE",
                ContactGridWidths.Mobile,
                TextAlignment.Left,
                FontWeights.Normal));
        }

        if (_selectedTable.Columns.Contains("opening"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "OPENING",
                Width = ContactGridWidths.Amount,
                MinWidth = 92,
                CellTemplate = BuildContactAmountTemplate("opening", new SolidColorBrush(Color.FromRgb(71, 85, 105)))
            });
        }

        if (_selectedTable.Columns.Contains("advance"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "ADVANCE",
                Width = ContactGridWidths.Amount,
                MinWidth = 92,
                CellTemplate = BuildContactAmountTemplate("advance", new SolidColorBrush(Color.FromRgb(59, 130, 246)))
            });
        }

        if (_selectedTable.Columns.Contains("closing"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "CLOSING",
                Width = ContactGridWidths.Amount,
                MinWidth = 92,
                CellTemplate = BuildContactAmountTemplate("closing", new SolidColorBrush(Color.FromRgb(15, 23, 42)), dynamicBalanceColor: true)
            });
        }

        if (_selectedTable.Columns.Contains("filer"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "FILER",
                Width = ContactGridWidths.Filer,
                MinWidth = 64,
                CellTemplate = BuildContactBadgeTemplate("filer")
            });
        }

        if (_selectedTable.Columns.Contains("status"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "STATUS",
                Width = ContactGridWidths.Status,
                MinWidth = 72,
                CellTemplate = BuildContactBadgeTemplate("status")
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTIONS",
            Width = ContactGridWidths.Actions,
            MinWidth = 124,
            CellTemplate = BuildContactsActionsTemplate()
        });
    }

    private void ApplyContactsGridLayout()
    {
        RecordsGrid.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        RecordsGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
        RecordsGrid.ColumnHeaderHeight = 36;
        RecordsGrid.RowHeight = 40;
        RecordsGrid.ColumnWidth = new DataGridLength(1, DataGridLengthUnitType.Pixel);
    }

    private static class ContactGridWidths
    {
        public static readonly DataGridLength Code = new(88);
        public static readonly DataGridLength Type = new(148);
        public static readonly DataGridLength Name = new(1.15, DataGridLengthUnitType.Star);
        public static readonly DataGridLength Business = new(1, DataGridLengthUnitType.Star);
        public static readonly DataGridLength Mobile = new(118);
        public static readonly DataGridLength Amount = new(98);
        public static readonly DataGridLength Filer = new(68);
        public static readonly DataGridLength Status = new(76);
        public static readonly DataGridLength Actions = new(132);
    }

    private DataTemplate BuildContactsActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var view = new FrameworkElementFactory(typeof(Button));
        view.SetValue(Button.ContentProperty, "\uE890");
        view.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        view.SetValue(Button.FontSizeProperty, 12.0);
        view.SetValue(Button.WidthProperty, 28.0);
        view.SetValue(Button.HeightProperty, 24.0);
        view.SetValue(Button.PaddingProperty, new Thickness(0));
        view.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        view.SetValue(Button.ForegroundProperty, Brushes.White);
        view.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(59, 130, 246)));
        view.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235)));
        view.SetValue(Button.ToolTipProperty, "View");
        view.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowViewButton_OnClick));

        var edit = new FrameworkElementFactory(typeof(Button));
        edit.SetValue(Button.ContentProperty, "\uE70F");
        edit.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        edit.SetValue(Button.FontSizeProperty, 12.0);
        edit.SetValue(Button.WidthProperty, 28.0);
        edit.SetValue(Button.HeightProperty, 24.0);
        edit.SetValue(Button.PaddingProperty, new Thickness(0));
        edit.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        edit.SetValue(Button.ForegroundProperty, Brushes.White);
        edit.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(245, 158, 11)));
        edit.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(217, 119, 6)));
        edit.SetValue(Button.ToolTipProperty, "Edit");
        edit.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowEditButton_OnClick));

        var ledger = new FrameworkElementFactory(typeof(Button));
        ledger.SetValue(Button.ContentProperty, "\uE9D2");
        ledger.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        ledger.SetValue(Button.FontSizeProperty, 12.0);
        ledger.SetValue(Button.WidthProperty, 28.0);
        ledger.SetValue(Button.HeightProperty, 24.0);
        ledger.SetValue(Button.PaddingProperty, new Thickness(0));
        ledger.SetValue(Button.ForegroundProperty, Brushes.White);
        ledger.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(22, 163, 74)));
        ledger.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(21, 128, 61)));
        ledger.SetValue(Button.ToolTipProperty, "View Ledger");
        ledger.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowContactLedgerButton_OnClick));

        panel.AppendChild(view);
        panel.AppendChild(edit);
        panel.AppendChild(ledger);
        return new DataTemplate { VisualTree = panel };
    }

    private void ConfigureStockLevelsGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        string[] displayKeys = ["sku", "productName", "category", "location", "quantity", "value", "status"];

        foreach (var fieldKey in displayKeys)
        {
            if (!_selectedTable.Columns.Contains(fieldKey))
            {
                continue;
            }

            var field = _selectedSchema?.Fields.FirstOrDefault(item =>
                string.Equals(item.Key, fieldKey, StringComparison.OrdinalIgnoreCase));
            var header = field?.Label ?? fieldKey.ToUpperInvariant();

            RecordsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding($"[{fieldKey}]"),
                Width = fieldKey.Equals("productName", StringComparison.OrdinalIgnoreCase)
                    ? new DataGridLength(220)
                    : DataGridLength.Auto,
                IsReadOnly = true
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTIONS",
            Width = new DataGridLength(120),
            CellTemplate = BuildStockLevelsActionsTemplate()
        });
    }

    private DataTemplate BuildStockLevelsActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var view = new FrameworkElementFactory(typeof(Button));
        view.SetValue(Button.ContentProperty, "\uE890");
        view.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        view.SetValue(Button.FontSizeProperty, 12.0);
        view.SetValue(Button.WidthProperty, 28.0);
        view.SetValue(Button.HeightProperty, 24.0);
        view.SetValue(Button.PaddingProperty, new Thickness(0));
        view.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        view.SetValue(Button.ForegroundProperty, Brushes.White);
        view.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(59, 130, 246)));
        view.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235)));
        view.SetValue(Button.ToolTipProperty, "View");
        view.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowViewButton_OnClick));

        var ledger = new FrameworkElementFactory(typeof(Button));
        ledger.SetValue(Button.ContentProperty, "\uE9D2");
        ledger.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        ledger.SetValue(Button.FontSizeProperty, 12.0);
        ledger.SetValue(Button.WidthProperty, 28.0);
        ledger.SetValue(Button.HeightProperty, 24.0);
        ledger.SetValue(Button.PaddingProperty, new Thickness(0));
        ledger.SetValue(Button.ForegroundProperty, Brushes.White);
        ledger.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(22, 163, 74)));
        ledger.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(21, 128, 61)));
        ledger.SetValue(Button.ToolTipProperty, "View Ledger");
        ledger.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowLedgerButton_OnClick));

        panel.AppendChild(view);
        panel.AppendChild(ledger);
        return new DataTemplate { VisualTree = panel };
    }

    private void ConfigureSalesOrdersGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        if (_selectedTable.Columns.Contains("orderNo"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "orderNo",
                "ORDER NO",
                new DataGridLength(150),
                TextAlignment.Left,
                FontWeights.SemiBold,
                new SolidColorBrush(Color.FromRgb(67, 56, 202))));
        }

        if (_selectedTable.Columns.Contains("customer"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "customer",
                "CUSTOMER",
                new DataGridLength(230),
                TextAlignment.Left,
                FontWeights.SemiBold));
        }

        if (_selectedTable.Columns.Contains("orderDate"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "orderDate",
                "DATE",
                new DataGridLength(120),
                TextAlignment.Left,
                FontWeights.Normal));
        }

        if (_selectedTable.Columns.Contains("orderTotal"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "TOTAL",
                Width = new DataGridLength(110),
                CellTemplate = BuildContactAmountTemplate("orderTotal", new SolidColorBrush(Color.FromRgb(15, 23, 42)))
            });
        }

        if (_selectedTable.Columns.Contains("orderStatus"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "STATUS",
                Width = new DataGridLength(110),
                CellTemplate = BuildSalesOrderStatusTemplate("orderStatus")
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(132),
            CellTemplate = BuildSalesOrderActionsTemplate()
        });
    }

    private void NormalizePurchaseReturnDisplayFields()
    {
        if (_selectedTable is null)
        {
            return;
        }

        if (!_selectedTable.Columns.Contains("status"))
        {
            _selectedTable.Columns.Add("status", typeof(string));
        }

        foreach (DataRow row in _selectedTable.Rows)
        {
            var settlementStatus = ReadRowText(row, "settlementStatus");
            row["status"] = settlementStatus.Equals("Completed", StringComparison.OrdinalIgnoreCase)
                ? "Completed"
                : "Pending";
        }
    }

    private void ConfigurePurchaseReturnsGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        RecordsGrid.LoadingRow -= PurchaseReturnsGrid_OnLoadingRow;
        RecordsGrid.LoadingRow += PurchaseReturnsGrid_OnLoadingRow;

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "#",
            Width = new DataGridLength(48),
            CellTemplate = BuildDataGridRowIndexTemplate()
        });

        if (_selectedTable.Columns.Contains("returnNo"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "RETURN NO",
                Width = new DataGridLength(170),
                CellTemplate = BuildContactNameTemplate("returnNo")
            });
        }

        if (_selectedTable.Columns.Contains("referenceBill"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "referenceBill",
                "INVOICE NO",
                new DataGridLength(150),
                TextAlignment.Left,
                FontWeights.SemiBold,
                new SolidColorBrush(Color.FromRgb(37, 99, 235))));
        }

        if (_selectedTable.Columns.Contains("supplier"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "supplier",
                "SUPPLIER",
                new DataGridLength(1, DataGridLengthUnitType.Star),
                TextAlignment.Left,
                FontWeights.SemiBold));
        }

        if (_selectedTable.Columns.Contains("returnDate"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "RETURN DATE",
                Width = new DataGridLength(130),
                CellTemplate = BuildFormattedDateTemplate("returnDate")
            });
        }

        if (_selectedTable.Columns.Contains("returnAmount"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "AMOUNT",
                Width = new DataGridLength(110),
                CellTemplate = BuildContactAmountTemplate("returnAmount", new SolidColorBrush(Color.FromRgb(15, 23, 42)))
            });
        }

        if (_selectedTable.Columns.Contains("status"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "STATUS",
                Width = new DataGridLength(110),
                CellTemplate = BuildPurchaseReturnStatusTemplate()
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(96),
            CellTemplate = BuildPurchaseReturnActionsTemplate()
        });
    }

    private void PurchaseReturnsGrid_OnLoadingRow(object sender, DataGridRowEventArgs e)
    {
        if (_selectedSchema is null || !IsPurchaseReturnModule(_selectedSchema.Id))
        {
            return;
        }

        e.Row.Header = (e.Row.GetIndex() + 1).ToString(CultureInfo.InvariantCulture);
    }

    private static DataTemplate BuildDataGridRowIndexTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding
        {
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(DataGridRow), 1),
            Path = new PropertyPath("Header")
        });
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(100, 116, 139)));
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        return new DataTemplate { VisualTree = text };
    }

    private static DataTemplate BuildFormattedDateTemplate(string fieldKey)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{fieldKey}]")
        {
            Converter = new DateDisplayConverter()
        });
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        return new DataTemplate { VisualTree = text };
    }

    private static DataTemplate BuildPurchaseReturnStatusTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 245, 249)));
        border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(203, 213, 225)));
        border.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("[status]")
        {
            Converter = new PurchaseReturnStatusDisplayConverter()
        });
        text.SetValue(TextBlock.FontSizeProperty, 11.0);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);

        var borderStyle = new Style(typeof(Border));
        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.FontSizeProperty, 11.0));
        textStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));

        AddStatusTrigger("Pending", "#FEF3C7", "#FCD34D", "#B45309");
        AddStatusTrigger("Completed", "#DCFCE7", "#86EFAC", "#15803D");

        border.SetValue(Border.StyleProperty, borderStyle);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        border.AppendChild(text);
        return new DataTemplate { VisualTree = border };

        void AddStatusTrigger(string value, string backgroundHex, string borderHex, string foregroundHex)
        {
            var borderTrigger = new DataTrigger
            {
                Binding = new Binding("[status]"),
                Value = value
            };
            borderTrigger.Setters.Add(new Setter(Border.BackgroundProperty, (Brush)new BrushConverter().ConvertFromString(backgroundHex)!));
            borderTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, (Brush)new BrushConverter().ConvertFromString(borderHex)!));

            var textTrigger = new DataTrigger
            {
                Binding = new Binding("[status]"),
                Value = value
            };
            textTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, (Brush)new BrushConverter().ConvertFromString(foregroundHex)!));

            borderStyle.Triggers.Add(borderTrigger);
            textStyle.Triggers.Add(textTrigger);
        }
    }

    private DataTemplate BuildPurchaseReturnActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var view = new FrameworkElementFactory(typeof(Button));
        view.SetValue(Button.ContentProperty, "\uE890");
        view.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        view.SetValue(Button.FontSizeProperty, 12.0);
        view.SetValue(Button.WidthProperty, 28.0);
        view.SetValue(Button.HeightProperty, 24.0);
        view.SetValue(Button.PaddingProperty, new Thickness(0));
        view.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        view.SetValue(Button.ForegroundProperty, Brushes.White);
        view.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(59, 130, 246)));
        view.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235)));
        view.SetValue(Button.ToolTipProperty, "View");
        view.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowViewButton_OnClick));

        var edit = new FrameworkElementFactory(typeof(Button));
        edit.SetValue(Button.ContentProperty, "\uE70F");
        edit.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        edit.SetValue(Button.FontSizeProperty, 12.0);
        edit.SetValue(Button.WidthProperty, 28.0);
        edit.SetValue(Button.HeightProperty, 24.0);
        edit.SetValue(Button.PaddingProperty, new Thickness(0));
        edit.SetValue(Button.ForegroundProperty, Brushes.White);
        edit.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(245, 158, 11)));
        edit.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(217, 119, 6)));
        edit.SetValue(Button.ToolTipProperty, "Edit");
        edit.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowEditButton_OnClick));
        var editStyle = new Style(typeof(Button));
        editStyle.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Visible));
        var completedTrigger = new DataTrigger
        {
            Binding = new Binding("[status]"),
            Value = "Completed"
        };
        completedTrigger.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
        editStyle.Triggers.Add(completedTrigger);
        edit.SetValue(Button.StyleProperty, editStyle);

        panel.AppendChild(view);
        panel.AppendChild(edit);
        return new DataTemplate { VisualTree = panel };
    }

    private void ConfigurePurchaseOrdersGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        if (_selectedTable.Columns.Contains("poNo"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "poNo",
                "PO NUMBER",
                new DataGridLength(170),
                TextAlignment.Left,
                FontWeights.SemiBold,
                new SolidColorBrush(Color.FromRgb(67, 56, 202))));
        }

        if (_selectedTable.Columns.Contains("supplier"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "supplier",
                "SUPPLIER",
                new DataGridLength(310),
                TextAlignment.Left,
                FontWeights.SemiBold));
        }

        if (_selectedTable.Columns.Contains("poDate"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "poDate",
                "DATE",
                new DataGridLength(120),
                TextAlignment.Left,
                FontWeights.Normal));
        }

        if (_selectedTable.Columns.Contains("poAmount"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "TOTAL",
                Width = new DataGridLength(110),
                CellTemplate = BuildContactAmountTemplate("poAmount", new SolidColorBrush(Color.FromRgb(15, 23, 42)))
            });
        }

        if (_selectedTable.Columns.Contains("poStatus"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "STATUS",
                Width = new DataGridLength(110),
                CellTemplate = BuildPurchaseOrderStatusTemplate("poStatus")
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(132),
            CellTemplate = BuildPurchaseOrderActionsTemplate()
        });
    }

    private void ConfigureSalesInvoicesGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        if (_selectedTable.Columns.Contains("invoiceNo"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "invoiceNo",
                "INVOICE",
                new DataGridLength(180),
                TextAlignment.Left,
                FontWeights.SemiBold,
                new SolidColorBrush(Color.FromRgb(67, 56, 202))));
        }

        if (_selectedTable.Columns.Contains("customer"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "customer",
                "CUSTOMER",
                new DataGridLength(280),
                TextAlignment.Left,
                FontWeights.SemiBold));
        }

        if (_selectedTable.Columns.Contains("invoiceDate"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "invoiceDate",
                "DATE",
                new DataGridLength(120),
                TextAlignment.Left,
                FontWeights.Normal));
        }

        if (_selectedTable.Columns.Contains("invoiceTotal"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "TOTAL",
                Width = new DataGridLength(110),
                CellTemplate = BuildContactAmountTemplate("invoiceTotal", new SolidColorBrush(Color.FromRgb(15, 23, 42)))
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "BALANCE",
            Width = new DataGridLength(110),
            CellTemplate = BuildSalesBalanceTemplate()
        });

        if (_selectedTable.Columns.Contains("paymentStatus"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "PAYMENT",
                Width = new DataGridLength(110),
                CellTemplate = BuildPurchasePaymentStatusTemplate()
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(132),
            CellTemplate = BuildSalesInvoiceActionsTemplate()
        });
    }

    private void ConfigureChartOfAccountsGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "accountCode",
            "ACCOUNT CODE",
            new DataGridLength(130),
            TextAlignment.Left,
            FontWeights.SemiBold,
            new SolidColorBrush(Color.FromRgb(37, 99, 235))));
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "accountName",
            "ACCOUNT NAME",
            new DataGridLength(260),
            TextAlignment.Left,
            FontWeights.SemiBold));
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "accountType",
            "ACCOUNT TYPE",
            new DataGridLength(120),
            TextAlignment.Left,
            FontWeights.Normal));
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "accountClass",
            "CLASS",
            new DataGridLength(130),
            TextAlignment.Left,
            FontWeights.Normal));
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "parentAccount",
            "PARENT ACCOUNT",
            new DataGridLength(200),
            TextAlignment.Left,
            FontWeights.Normal));
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "level",
            "LEVEL",
            new DataGridLength(70),
            TextAlignment.Center,
            FontWeights.Normal));
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "openingBalance",
            "OPENING BALANCE",
            new DataGridLength(130),
            TextAlignment.Right,
            FontWeights.Normal));
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "status",
            "STATUS",
            new DataGridLength(100),
            TextAlignment.Left,
            FontWeights.SemiBold));
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(96),
            CellTemplate = BuildActionsTemplate(compactIcons: true)
        });
    }

    private void ConfigurePaymentAccountsGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "accountName",
            "ACCOUNT NAME",
            new DataGridLength(1.6, DataGridLengthUnitType.Star),
            TextAlignment.Left,
            FontWeights.SemiBold));
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "accountNumber",
            "ACCOUNT NUMBER",
            new DataGridLength(130),
            TextAlignment.Left,
            FontWeights.Normal));
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "bankName",
            "BANK NAME",
            new DataGridLength(140),
            TextAlignment.Left,
            FontWeights.Normal));
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "BALANCE",
            Width = new DataGridLength(110),
            CellTemplate = BuildContactAmountTemplate("balance", new SolidColorBrush(Color.FromRgb(15, 23, 42)))
        });
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "STATUS",
            Width = new DataGridLength(100),
            CellTemplate = BuildRecordStatusTemplate("status")
        });
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(96),
            CellTemplate = BuildPaymentAccountActionsTemplate()
        });
    }

    private DataTemplate BuildPaymentAccountActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var view = new FrameworkElementFactory(typeof(Button));
        view.SetValue(Button.ContentProperty, "\uE890");
        view.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        view.SetValue(Button.FontSizeProperty, 12.0);
        view.SetValue(Button.WidthProperty, 28.0);
        view.SetValue(Button.HeightProperty, 24.0);
        view.SetValue(Button.PaddingProperty, new Thickness(0));
        view.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        view.SetValue(Button.ForegroundProperty, Brushes.White);
        view.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(59, 130, 246)));
        view.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235)));
        view.SetValue(Button.ToolTipProperty, "View");
        view.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowViewButton_OnClick));

        var edit = new FrameworkElementFactory(typeof(Button));
        edit.SetValue(Button.ContentProperty, "\uE70F");
        edit.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        edit.SetValue(Button.FontSizeProperty, 12.0);
        edit.SetValue(Button.WidthProperty, 28.0);
        edit.SetValue(Button.HeightProperty, 24.0);
        edit.SetValue(Button.PaddingProperty, new Thickness(0));
        edit.SetValue(Button.ForegroundProperty, Brushes.White);
        edit.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(245, 158, 11)));
        edit.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(217, 119, 6)));
        edit.SetValue(Button.ToolTipProperty, "Edit");
        edit.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowEditButton_OnClick));

        panel.AppendChild(view);
        panel.AppendChild(edit);
        return new DataTemplate { VisualTree = panel };
    }

    private void OpenPaymentAccountWizard(DataRowView rowView, bool isViewMode)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);

        if (isViewMode)
        {
            var details = new PaymentAccountDetailsWindow(initialValues, _paymentAccountLedgerService) { Owner = this };
            details.ShowDialog();
            if (details.AccountUpdated)
            {
                foreach (var field in _selectedSchema.Fields)
                {
                    if (details.AccountValues.TryGetValue(field.Key, out var updated))
                    {
                        rowView.Row[field.Key] = updated;
                    }
                }

                RecordsGrid.Items.Refresh();
                ApplyCurrentFilter();
                PersistSelectedModule();
            }

            return;
        }

        var wizard = new PaymentAccountWizardWindow(
            isEditMode: true,
            isViewMode: false,
            initialValues: initialValues) { Owner = this };
        if (wizard.ShowDialog() == true)
        {
            foreach (var field in _selectedSchema.Fields)
            {
                rowView.Row[field.Key] = wizard.Values.TryGetValue(field.Key, out var value)
                    ? value ?? string.Empty
                    : string.Empty;
            }

            RecordsGrid.Items.Refresh();
            ApplyCurrentFilter();
            PersistSelectedModule();
        }
    }

    private static DataTemplate BuildRecordStatusTemplate(string fieldKey)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 245, 249)));
        border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(203, 213, 225)));
        border.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);

        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{fieldKey}]"));
        text.SetValue(TextBlock.FontSizeProperty, 11.0);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);

        var borderStyle = new Style(typeof(Border));
        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.FontSizeProperty, 11.0));
        textStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));

        void AddStatusTrigger(string value, string backgroundHex, string borderHex, string foregroundHex)
        {
            var trigger = new DataTrigger
            {
                Binding = new Binding($"[{fieldKey}]"),
                Value = value
            };
            trigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush((Color)ColorConverter.ConvertFromString(backgroundHex)!)));
            trigger.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush((Color)ColorConverter.ConvertFromString(borderHex)!)));
            var textTrigger = new Setter(TextBlock.ForegroundProperty, new SolidColorBrush((Color)ColorConverter.ConvertFromString(foregroundHex)!));
            borderStyle.Triggers.Add(trigger);

            var textDataTrigger = new DataTrigger
            {
                Binding = new Binding($"[{fieldKey}]"),
                Value = value
            };
            textDataTrigger.Setters.Add(textTrigger);
            textStyle.Triggers.Add(textDataTrigger);
        }

        AddStatusTrigger("Active", "#DCFCE7", "#86EFAC", "#15803D");
        AddStatusTrigger("Inactive", "#FEE2E2", "#FECACA", "#B91C1C");

        border.SetValue(Border.StyleProperty, borderStyle);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        border.AppendChild(text);
        return new DataTemplate { VisualTree = border };
    }

    private void ConfigurePurchasesGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        if (_selectedTable.Columns.Contains("purchaseNo"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "INVOICE",
                Width = new DataGridLength(220),
                CellTemplate = BuildPurchaseNumberTemplate()
            });
        }

        if (_selectedTable.Columns.Contains("supplier"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "supplier",
                "SUPPLIER",
                new DataGridLength(300),
                TextAlignment.Left,
                FontWeights.SemiBold));
        }

        if (_selectedTable.Columns.Contains("purchaseDate"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "purchaseDate",
                "DATE",
                new DataGridLength(120),
                TextAlignment.Left,
                FontWeights.Normal));
        }

        if (_selectedTable.Columns.Contains("grandTotal"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "TOTAL",
                Width = new DataGridLength(110),
                CellTemplate = BuildContactAmountTemplate("grandTotal", new SolidColorBrush(Color.FromRgb(15, 23, 42)))
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "BALANCE",
            Width = new DataGridLength(110),
            CellTemplate = BuildPurchaseBalanceTemplate()
        });

        if (_selectedTable.Columns.Contains("paymentStatus"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "PAYMENT",
                Width = new DataGridLength(110),
                CellTemplate = BuildPurchasePaymentStatusTemplate()
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(132),
            CellTemplate = BuildPurchaseActionsTemplate()
        });
    }

    private static DataTemplate BuildSalesOrderStatusTemplate(string fieldKey)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 245, 249)));
        border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(203, 213, 225)));
        border.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);

        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{fieldKey}]"));
        text.SetValue(TextBlock.FontSizeProperty, 11.0);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(30, 41, 59)));
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);

        var borderStyle = new Style(typeof(Border));
        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.FontSizeProperty, 11.0));
        textStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
        textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(30, 41, 59))));

        AddStatusTrigger("Draft", "#E2E8F0", "#CBD5E1", "#334155");
        AddStatusTrigger("Confirmed", "#DBEAFE", "#93C5FD", "#1D4ED8");
        AddStatusTrigger("Processing", "#FEF3C7", "#FCD34D", "#B45309");
        AddStatusTrigger("Completed", "#DCFCE7", "#86EFAC", "#15803D");
        AddStatusTrigger("Cancelled", "#FEE2E2", "#FECACA", "#B91C1C");

        border.SetValue(Border.StyleProperty, borderStyle);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        border.AppendChild(text);
        return new DataTemplate { VisualTree = border };

        void AddStatusTrigger(string value, string backgroundHex, string borderHex, string foregroundHex)
        {
            var borderTrigger = new DataTrigger
            {
                Binding = new Binding($"[{fieldKey}]"),
                Value = value
            };
            borderTrigger.Setters.Add(new Setter(Border.BackgroundProperty, (Brush)new BrushConverter().ConvertFromString(backgroundHex)!));
            borderTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, (Brush)new BrushConverter().ConvertFromString(borderHex)!));
            borderStyle.Triggers.Add(borderTrigger);

            var textTrigger = new DataTrigger
            {
                Binding = new Binding($"[{fieldKey}]"),
                Value = value
            };
            textTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, (Brush)new BrushConverter().ConvertFromString(foregroundHex)!));
            textStyle.Triggers.Add(textTrigger);
        }
    }

    private static DataTemplate BuildPurchaseOrderStatusTemplate(string fieldKey)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 245, 249)));
        border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(203, 213, 225)));
        border.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);

        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{fieldKey}]"));
        text.SetValue(TextBlock.FontSizeProperty, 11.0);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(30, 41, 59)));
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);

        var borderStyle = new Style(typeof(Border));
        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.FontSizeProperty, 11.0));
        textStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
        textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(30, 41, 59))));

        AddStatusTrigger("Pending", "#FEF3C7", "#FCD34D", "#B45309");
        AddStatusTrigger("Partial", "#FFEDD5", "#FDBA74", "#C2410C");
        AddStatusTrigger("Approved", "#DBEAFE", "#93C5FD", "#1D4ED8");
        AddStatusTrigger("Completed", "#DCFCE7", "#86EFAC", "#15803D");
        AddStatusTrigger("Received", "#DCFCE7", "#86EFAC", "#15803D");
        AddStatusTrigger("Closed", "#E2E8F0", "#CBD5E1", "#334155");
        AddStatusTrigger("Cancelled", "#FEE2E2", "#FECACA", "#B91C1C");

        border.SetValue(Border.StyleProperty, borderStyle);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        border.AppendChild(text);
        return new DataTemplate { VisualTree = border };

        void AddStatusTrigger(string value, string backgroundHex, string borderHex, string foregroundHex)
        {
            var borderTrigger = new DataTrigger
            {
                Binding = new Binding($"[{fieldKey}]"),
                Value = value
            };
            borderTrigger.Setters.Add(new Setter(Border.BackgroundProperty, (Brush)new BrushConverter().ConvertFromString(backgroundHex)!));
            borderTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, (Brush)new BrushConverter().ConvertFromString(borderHex)!));
            borderStyle.Triggers.Add(borderTrigger);

            var textTrigger = new DataTrigger
            {
                Binding = new Binding($"[{fieldKey}]"),
                Value = value
            };
            textTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, (Brush)new BrushConverter().ConvertFromString(foregroundHex)!));
            textStyle.Triggers.Add(textTrigger);
        }
    }

    private static DataTemplate BuildPurchasePaymentStatusTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 245, 249)));
        border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(203, 213, 225)));
        border.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);

        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("[paymentStatus]"));
        text.SetValue(TextBlock.FontSizeProperty, 11.0);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(30, 41, 59)));
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);

        var borderStyle = new Style(typeof(Border));
        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.FontSizeProperty, 11.0));
        textStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
        textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(30, 41, 59))));

        AddStatusTrigger("Unpaid", "#FEE2E2", "#FECACA", "#B91C1C");
        AddStatusTrigger("Partial", "#FEF3C7", "#FCD34D", "#B45309");
        AddStatusTrigger("Paid", "#DCFCE7", "#86EFAC", "#15803D");

        border.SetValue(Border.StyleProperty, borderStyle);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        border.AppendChild(text);
        return new DataTemplate { VisualTree = border };

        void AddStatusTrigger(string value, string backgroundHex, string borderHex, string foregroundHex)
        {
            var borderTrigger = new DataTrigger
            {
                Binding = new Binding("[paymentStatus]"),
                Value = value
            };
            borderTrigger.Setters.Add(new Setter(Border.BackgroundProperty, (Brush)new BrushConverter().ConvertFromString(backgroundHex)!));
            borderTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, (Brush)new BrushConverter().ConvertFromString(borderHex)!));
            borderStyle.Triggers.Add(borderTrigger);

            var textTrigger = new DataTrigger
            {
                Binding = new Binding("[paymentStatus]"),
                Value = value
            };
            textTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, (Brush)new BrushConverter().ConvertFromString(foregroundHex)!));
            textStyle.Triggers.Add(textTrigger);
        }
    }

    private static DataTemplate BuildPurchaseBalanceTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        var outstandingBinding = new MultiBinding
        {
            Converter = OutstandingAmountValueConverter,
            StringFormat = "{}{0:0.00}"
        };
        outstandingBinding.Bindings.Add(new Binding("[grandTotal]"));
        outstandingBinding.Bindings.Add(new Binding("[paymentAmount]"));
        text.SetBinding(TextBlock.TextProperty, outstandingBinding);
        text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(220, 38, 38)));

        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(220, 38, 38))));
        var paidTrigger = new DataTrigger
        {
            Binding = new Binding("[paymentStatus]"),
            Value = "Paid"
        };
        paidTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(22, 163, 74))));
        textStyle.Triggers.Add(paidTrigger);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        return new DataTemplate { VisualTree = text };
    }

    private static DataTemplate BuildSalesBalanceTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        var outstandingBinding = new MultiBinding
        {
            Converter = OutstandingAmountValueConverter,
            StringFormat = "{}{0:0.00}"
        };
        outstandingBinding.Bindings.Add(new Binding("[invoiceTotal]"));
        outstandingBinding.Bindings.Add(new Binding("[paymentAmount]"));
        text.SetBinding(TextBlock.TextProperty, outstandingBinding);
        text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(220, 38, 38)));

        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(220, 38, 38))));
        var paidTrigger = new DataTrigger
        {
            Binding = new Binding("[paymentStatus]"),
            Value = "Paid"
        };
        paidTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(22, 163, 74))));
        textStyle.Triggers.Add(paidTrigger);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        return new DataTemplate { VisualTree = text };
    }

    private static DataTemplate BuildPurchaseNumberTemplate()
    {
        var stack = new FrameworkElementFactory(typeof(StackPanel));
        stack.SetValue(StackPanel.OrientationProperty, Orientation.Vertical);

        var purchaseNoText = new FrameworkElementFactory(typeof(TextBlock));
        purchaseNoText.SetBinding(TextBlock.TextProperty, new Binding("[purchaseNo]"));
        purchaseNoText.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(67, 56, 202)));
        purchaseNoText.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);

        var poText = new FrameworkElementFactory(typeof(TextBlock));
        poText.SetBinding(TextBlock.TextProperty, new Binding("[purchaseOrderNo]"));
        poText.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(100, 116, 139)));
        poText.SetValue(TextBlock.FontSizeProperty, 11.0);
        var poStyle = new Style(typeof(TextBlock));
        poStyle.Setters.Add(new Setter(TextBlock.VisibilityProperty, Visibility.Visible));
        var hideTrigger = new DataTrigger
        {
            Binding = new Binding("[purchaseOrderNo]"),
            Value = string.Empty
        };
        hideTrigger.Setters.Add(new Setter(TextBlock.VisibilityProperty, Visibility.Collapsed));
        poStyle.Triggers.Add(hideTrigger);
        poText.SetValue(TextBlock.StyleProperty, poStyle);

        stack.AppendChild(purchaseNoText);
        stack.AppendChild(poText);
        return new DataTemplate { VisualTree = stack };
    }

    private DataGridTextColumn CreateContactTextColumn(
        string fieldKey,
        string header,
        DataGridLength width,
        TextAlignment textAlignment,
        FontWeight fontWeight,
        Brush? foreground = null)
    {
        var elementStyle = new Style(typeof(TextBlock));
        elementStyle.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
        elementStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, textAlignment));
        elementStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, fontWeight));
        if (foreground is not null)
        {
            elementStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, foreground));
        }

        return new DataGridTextColumn
        {
            Header = header,
            Width = width,
            Binding = new Binding($"[{fieldKey}]"),
            IsReadOnly = true,
            ElementStyle = elementStyle
        };
    }

    private static DataTemplate BuildContactNameTemplate(string fieldKey)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{fieldKey}]"));
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235)));
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        return new DataTemplate { VisualTree = text };
    }

    private static DataTemplate BuildContactAmountTemplate(string fieldKey, Brush baseBrush, bool dynamicBalanceColor = false)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{fieldKey}]"));
        text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        if (dynamicBalanceColor)
        {
            text.SetBinding(TextBlock.ForegroundProperty, new Binding($"[{fieldKey}]")
            {
                Converter = ClosingBalanceBrushConverter
            });
        }
        else
        {
            text.SetValue(TextBlock.ForegroundProperty, baseBrush);
        }

        return new DataTemplate { VisualTree = text };
    }

    private static DataTemplate BuildContactBadgeTemplate(string fieldKey)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 245, 249)));
        border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(203, 213, 225)));
        border.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);

        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{fieldKey}]"));
        text.SetValue(TextBlock.FontSizeProperty, 11.0);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(30, 41, 59)));
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);

        var borderStyle = new Style(typeof(Border));
        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.FontSizeProperty, 11.0));
        textStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
        textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(30, 41, 59))));

        AddBadgeTrigger("Customer", "CUSTOMER", "#DCFCE7", "#86EFAC", "#15803D");
        AddBadgeTrigger("Supplier", "SUPPLIER", "#DBEAFE", "#93C5FD", "#1D4ED8");
        AddBadgeTrigger("Customer & Supplier", "BOTH", "#EDE9FE", "#C4B5FD", "#7C3AED");
        AddBadgeTrigger("Both", "BOTH", "#EDE9FE", "#C4B5FD", "#7C3AED");
        AddBadgeTrigger("Filer", "FILER", "#DCFCE7", "#86EFAC", "#15803D");
        AddBadgeTrigger("Non-Filer", "NON-FILER", "#FEE2E2", "#FECACA", "#B91C1C");
        AddBadgeTrigger("Active", "ACTIVE", "#DCFCE7", "#86EFAC", "#15803D");
        AddBadgeTrigger("Inactive", "INACTIVE", "#FEE2E2", "#FECACA", "#B91C1C");

        border.SetValue(Border.StyleProperty, borderStyle);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        border.AppendChild(text);
        return new DataTemplate { VisualTree = border };

        void AddBadgeTrigger(string matchValue, string displayText, string backgroundHex, string borderHex, string foregroundHex)
        {
            var borderTrigger = new DataTrigger
            {
                Binding = new Binding($"[{fieldKey}]"),
                Value = matchValue
            };
            borderTrigger.Setters.Add(new Setter(Border.BackgroundProperty, (Brush)new BrushConverter().ConvertFromString(backgroundHex)!));
            borderTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, (Brush)new BrushConverter().ConvertFromString(borderHex)!));
            borderStyle.Triggers.Add(borderTrigger);

            var textTrigger = new DataTrigger
            {
                Binding = new Binding($"[{fieldKey}]"),
                Value = matchValue
            };
            textTrigger.Setters.Add(new Setter(TextBlock.TextProperty, displayText));
            textTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, (Brush)new BrushConverter().ConvertFromString(foregroundHex)!));
            textStyle.Triggers.Add(textTrigger);
        }
    }

    private DataTemplate BuildUsersActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var edit = new FrameworkElementFactory(typeof(Button));
        edit.SetValue(Button.ContentProperty, "Edit");
        edit.SetValue(Button.WidthProperty, 50.0);
        edit.SetValue(Button.HeightProperty, 24.0);
        edit.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        edit.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowEditButton_OnClick));

        var delete = new FrameworkElementFactory(typeof(Button));
        delete.SetValue(Button.ContentProperty, "Del");
        delete.SetValue(Button.WidthProperty, 50.0);
        delete.SetValue(Button.HeightProperty, 24.0);
        delete.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowDeleteButton_OnClick));

        var deleteStyle = new Style(typeof(Button));
        deleteStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        var hideDeleteTrigger = new DataTrigger
        {
            Binding = new Binding(".") { Converter = new ProtectedSuperAdminConverter() },
            Value = true
        };
        hideDeleteTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        deleteStyle.Triggers.Add(hideDeleteTrigger);
        delete.SetValue(FrameworkElement.StyleProperty, deleteStyle);

        panel.AppendChild(edit);
        panel.AppendChild(delete);
        return new DataTemplate { VisualTree = panel };
    }

    private DataTemplate BuildActionsTemplate(bool compactIcons = false)
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        if (compactIcons)
        {
            var view = new FrameworkElementFactory(typeof(Button));
            view.SetValue(Button.ContentProperty, "\uE890");
            view.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
            view.SetValue(Button.FontSizeProperty, 12.0);
            view.SetValue(Button.WidthProperty, 28.0);
            view.SetValue(Button.HeightProperty, 24.0);
            view.SetValue(Button.PaddingProperty, new Thickness(0));
            view.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
            view.SetValue(Button.ForegroundProperty, Brushes.White);
            view.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(59, 130, 246)));
            view.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235)));
            view.SetValue(Button.ToolTipProperty, "View");
            view.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowViewButton_OnClick));

            var edit = new FrameworkElementFactory(typeof(Button));
            edit.SetValue(Button.ContentProperty, "\uE70F");
            edit.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
            edit.SetValue(Button.FontSizeProperty, 12.0);
            edit.SetValue(Button.WidthProperty, 28.0);
            edit.SetValue(Button.HeightProperty, 24.0);
            edit.SetValue(Button.PaddingProperty, new Thickness(0));
            edit.SetValue(Button.ForegroundProperty, Brushes.White);
            edit.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(245, 158, 11)));
            edit.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(217, 119, 6)));
            edit.SetValue(Button.ToolTipProperty, "Edit");
            edit.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowEditButton_OnClick));

            panel.AppendChild(view);
            panel.AppendChild(edit);
            return new DataTemplate { VisualTree = panel };
        }

        var genericEdit = new FrameworkElementFactory(typeof(Button));
        genericEdit.SetValue(Button.ContentProperty, "Edit");
        genericEdit.SetValue(Button.WidthProperty, 50.0);
        genericEdit.SetValue(Button.HeightProperty, 24.0);
        genericEdit.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        genericEdit.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowEditButton_OnClick));

        var genericDelete = new FrameworkElementFactory(typeof(Button));
        genericDelete.SetValue(Button.ContentProperty, "Del");
        genericDelete.SetValue(Button.WidthProperty, 50.0);
        genericDelete.SetValue(Button.HeightProperty, 24.0);
        genericDelete.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowDeleteButton_OnClick));

        panel.AppendChild(genericEdit);
        panel.AppendChild(genericDelete);
        return new DataTemplate { VisualTree = panel };
    }

    private DataTemplate BuildSalesOrderActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var view = new FrameworkElementFactory(typeof(Button));
        view.SetValue(Button.ContentProperty, "\uE890");
        view.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        view.SetValue(Button.FontSizeProperty, 12.0);
        view.SetValue(Button.WidthProperty, 28.0);
        view.SetValue(Button.HeightProperty, 24.0);
        view.SetValue(Button.PaddingProperty, new Thickness(0));
        view.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        view.SetValue(Button.ForegroundProperty, Brushes.White);
        view.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(59, 130, 246)));
        view.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235)));
        view.SetValue(Button.ToolTipProperty, "View / Edit");
        view.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowViewButton_OnClick));

        var convert = new FrameworkElementFactory(typeof(Button));
        convert.SetValue(Button.ContentProperty, "\uE8C8");
        convert.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        convert.SetValue(Button.FontSizeProperty, 12.0);
        convert.SetValue(Button.WidthProperty, 28.0);
        convert.SetValue(Button.HeightProperty, 24.0);
        convert.SetValue(Button.PaddingProperty, new Thickness(0));
        convert.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        convert.SetValue(Button.ForegroundProperty, Brushes.White);
        convert.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(22, 163, 74)));
        convert.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(21, 128, 61)));
        convert.SetValue(Button.ToolTipProperty, "Convert to Invoice");
        convert.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowConvertSalesOrderButton_OnClick));
        var convertStyle = new Style(typeof(Button));
        convertStyle.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Visible));
        AddStatusHideTrigger("Completed");
        AddStatusHideTrigger("Invoiced");
        AddStatusHideTrigger("Cancelled");
        convert.SetValue(Button.StyleProperty, convertStyle);

        var edit = new FrameworkElementFactory(typeof(Button));
        edit.SetValue(Button.ContentProperty, "\uE70F");
        edit.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        edit.SetValue(Button.FontSizeProperty, 12.0);
        edit.SetValue(Button.WidthProperty, 28.0);
        edit.SetValue(Button.HeightProperty, 24.0);
        edit.SetValue(Button.PaddingProperty, new Thickness(0));
        edit.SetValue(Button.ForegroundProperty, Brushes.White);
        edit.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(245, 158, 11)));
        edit.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(217, 119, 6)));
        edit.SetValue(Button.ToolTipProperty, "Edit");
        edit.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowEditButton_OnClick));

        panel.AppendChild(view);
        panel.AppendChild(convert);
        panel.AppendChild(edit);
        return new DataTemplate { VisualTree = panel };

        void AddStatusHideTrigger(string status)
        {
            var trigger = new DataTrigger
            {
                Binding = new Binding("[orderStatus]"),
                Value = status
            };
            trigger.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
            convertStyle.Triggers.Add(trigger);
        }
    }

    private DataTemplate BuildPurchaseOrderActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var view = new FrameworkElementFactory(typeof(Button));
        view.SetValue(Button.ContentProperty, "\uE890");
        view.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        view.SetValue(Button.FontSizeProperty, 12.0);
        view.SetValue(Button.WidthProperty, 28.0);
        view.SetValue(Button.HeightProperty, 24.0);
        view.SetValue(Button.PaddingProperty, new Thickness(0));
        view.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        view.SetValue(Button.ForegroundProperty, Brushes.White);
        view.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(59, 130, 246)));
        view.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235)));
        view.SetValue(Button.ToolTipProperty, "View");
        view.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowViewButton_OnClick));

        var convert = new FrameworkElementFactory(typeof(Button));
        convert.SetValue(Button.ContentProperty, "\uE8C8");
        convert.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        convert.SetValue(Button.FontSizeProperty, 12.0);
        convert.SetValue(Button.WidthProperty, 28.0);
        convert.SetValue(Button.HeightProperty, 24.0);
        convert.SetValue(Button.PaddingProperty, new Thickness(0));
        convert.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        convert.SetValue(Button.ForegroundProperty, Brushes.White);
        convert.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(22, 163, 74)));
        convert.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(21, 128, 61)));
        convert.SetValue(Button.ToolTipProperty, "Convert / Edit");
        convert.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowConvertPurchaseOrderButton_OnClick));
        var convertStyle = new Style(typeof(Button));
        convertStyle.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Visible));
        AddLockedStatusHideTrigger(convertStyle, "Completed");
        AddLockedStatusHideTrigger(convertStyle, "Received");
        AddLockedStatusHideTrigger(convertStyle, "Closed");
        AddLockedStatusHideTrigger(convertStyle, "Cancelled");
        convert.SetValue(Button.StyleProperty, convertStyle);

        var edit = new FrameworkElementFactory(typeof(Button));
        edit.SetValue(Button.ContentProperty, "\uE70F");
        edit.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        edit.SetValue(Button.FontSizeProperty, 12.0);
        edit.SetValue(Button.WidthProperty, 28.0);
        edit.SetValue(Button.HeightProperty, 24.0);
        edit.SetValue(Button.PaddingProperty, new Thickness(0));
        edit.SetValue(Button.ForegroundProperty, Brushes.White);
        edit.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(245, 158, 11)));
        edit.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(217, 119, 6)));
        edit.SetValue(Button.ToolTipProperty, "Edit");
        edit.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowEditButton_OnClick));
        var editStyle = new Style(typeof(Button));
        editStyle.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Visible));
        AddLockedStatusHideTrigger(editStyle, "Completed");
        AddLockedStatusHideTrigger(editStyle, "Received");
        AddLockedStatusHideTrigger(editStyle, "Closed");
        AddLockedStatusHideTrigger(editStyle, "Cancelled");
        edit.SetValue(Button.StyleProperty, editStyle);

        panel.AppendChild(view);
        panel.AppendChild(convert);
        panel.AppendChild(edit);
        return new DataTemplate { VisualTree = panel };

        static void AddLockedStatusHideTrigger(Style style, string status)
        {
            var trigger = new DataTrigger
            {
                Binding = new Binding("[poStatus]"),
                Value = status
            };
            trigger.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
            style.Triggers.Add(trigger);
        }
    }

    private DataTemplate BuildSalesInvoiceActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var view = new FrameworkElementFactory(typeof(Button));
        view.SetValue(Button.ContentProperty, "\uE890");
        view.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        view.SetValue(Button.FontSizeProperty, 12.0);
        view.SetValue(Button.WidthProperty, 28.0);
        view.SetValue(Button.HeightProperty, 24.0);
        view.SetValue(Button.PaddingProperty, new Thickness(0));
        view.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        view.SetValue(Button.ForegroundProperty, Brushes.White);
        view.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(59, 130, 246)));
        view.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235)));
        view.SetValue(Button.ToolTipProperty, "View / Edit");
        view.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowViewButton_OnClick));

        var delete = new FrameworkElementFactory(typeof(Button));
        delete.SetValue(Button.ContentProperty, "\uE74D");
        delete.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        delete.SetValue(Button.FontSizeProperty, 12.0);
        delete.SetValue(Button.WidthProperty, 28.0);
        delete.SetValue(Button.HeightProperty, 24.0);
        delete.SetValue(Button.PaddingProperty, new Thickness(0));
        delete.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        delete.SetValue(Button.ForegroundProperty, Brushes.White);
        delete.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(245, 158, 11)));
        delete.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(217, 119, 6)));
        delete.SetValue(Button.ToolTipProperty, "Delete");
        delete.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowDeleteButton_OnClick));

        panel.AppendChild(view);
        panel.AppendChild(delete);
        AppendPaymentActionButtons(panel, RowRecordPaymentButton_OnClick, RowApprovePaymentButton_OnClick, RowRejectPaymentButton_OnClick);
        return new DataTemplate { VisualTree = panel };
    }

    private DataTemplate BuildPurchaseActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var view = new FrameworkElementFactory(typeof(Button));
        view.SetValue(Button.ContentProperty, "\uE890");
        view.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        view.SetValue(Button.FontSizeProperty, 12.0);
        view.SetValue(Button.WidthProperty, 28.0);
        view.SetValue(Button.HeightProperty, 24.0);
        view.SetValue(Button.PaddingProperty, new Thickness(0));
        view.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        view.SetValue(Button.ForegroundProperty, Brushes.White);
        view.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(59, 130, 246)));
        view.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235)));
        view.SetValue(Button.ToolTipProperty, "View / Edit");
        view.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowViewButton_OnClick));

        var delete = new FrameworkElementFactory(typeof(Button));
        delete.SetValue(Button.ContentProperty, "\uE74D");
        delete.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        delete.SetValue(Button.FontSizeProperty, 12.0);
        delete.SetValue(Button.WidthProperty, 28.0);
        delete.SetValue(Button.HeightProperty, 24.0);
        delete.SetValue(Button.PaddingProperty, new Thickness(0));
        delete.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        delete.SetValue(Button.ForegroundProperty, Brushes.White);
        delete.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(245, 158, 11)));
        delete.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(217, 119, 6)));
        delete.SetValue(Button.ToolTipProperty, "Delete");
        delete.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowDeleteButton_OnClick));

        panel.AppendChild(view);
        panel.AppendChild(delete);
        AppendPaymentActionButtons(panel, RowRecordPurchasePaymentButton_OnClick, RowApprovePaymentButton_OnClick, RowRejectPaymentButton_OnClick);
        return new DataTemplate { VisualTree = panel };
    }

    private static void AppendPaymentActionButtons(
        FrameworkElementFactory panel,
        RoutedEventHandler recordPaymentHandler,
        RoutedEventHandler approveHandler,
        RoutedEventHandler rejectHandler)
    {
        var approve = new FrameworkElementFactory(typeof(Button));
        approve.SetValue(Button.ContentProperty, "\uE73E");
        approve.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        approve.SetValue(Button.FontSizeProperty, 12.0);
        approve.SetValue(Button.WidthProperty, 28.0);
        approve.SetValue(Button.HeightProperty, 24.0);
        approve.SetValue(Button.PaddingProperty, new Thickness(0));
        approve.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        approve.SetValue(Button.ForegroundProperty, Brushes.White);
        approve.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(22, 163, 74)));
        approve.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(21, 128, 61)));
        approve.SetValue(Button.ToolTipProperty, "Approve Payment");
        approve.AddHandler(Button.ClickEvent, approveHandler);
        var approveStyle = new Style(typeof(Button));
        approveStyle.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
        var approveTrigger = new DataTrigger
        {
            Binding = new Binding("[pendingPaymentFlag]"),
            Value = "Yes"
        };
        approveTrigger.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Visible));
        approveStyle.Triggers.Add(approveTrigger);
        approve.SetValue(Button.StyleProperty, approveStyle);

        var reject = new FrameworkElementFactory(typeof(Button));
        reject.SetValue(Button.ContentProperty, "\uE711");
        reject.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        reject.SetValue(Button.FontSizeProperty, 12.0);
        reject.SetValue(Button.WidthProperty, 28.0);
        reject.SetValue(Button.HeightProperty, 24.0);
        reject.SetValue(Button.PaddingProperty, new Thickness(0));
        reject.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        reject.SetValue(Button.ForegroundProperty, Brushes.White);
        reject.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(220, 38, 38)));
        reject.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(185, 28, 28)));
        reject.SetValue(Button.ToolTipProperty, "Reject Payment");
        reject.AddHandler(Button.ClickEvent, rejectHandler);
        reject.SetValue(Button.StyleProperty, approveStyle);

        var payment = new FrameworkElementFactory(typeof(Button));
        payment.SetValue(Button.ContentProperty, "\uE8C7");
        payment.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        payment.SetValue(Button.FontSizeProperty, 12.0);
        payment.SetValue(Button.WidthProperty, 28.0);
        payment.SetValue(Button.HeightProperty, 24.0);
        payment.SetValue(Button.PaddingProperty, new Thickness(0));
        payment.SetValue(Button.ForegroundProperty, Brushes.White);
        payment.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(22, 163, 74)));
        payment.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(21, 128, 61)));
        payment.SetValue(Button.ToolTipProperty, "Record Payment");
        payment.AddHandler(Button.ClickEvent, recordPaymentHandler);

        var paymentStyle = new Style(typeof(Button));
        paymentStyle.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Visible));
        paymentStyle.Setters.Add(new Setter(Button.ForegroundProperty, Brushes.White));
        paymentStyle.Setters.Add(new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(22, 163, 74))));
        paymentStyle.Setters.Add(new Setter(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(21, 128, 61))));
        var pendingTrigger = new DataTrigger
        {
            Binding = new Binding("[pendingPaymentFlag]"),
            Value = "Yes"
        };
        pendingTrigger.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
        paymentStyle.Triggers.Add(pendingTrigger);
        var partialTrigger = new DataTrigger
        {
            Binding = new Binding("[paymentStatus]"),
            Value = "Partial"
        };
        partialTrigger.Setters.Add(new Setter(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(245, 158, 11))));
        partialTrigger.Setters.Add(new Setter(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(217, 119, 6))));
        paymentStyle.Triggers.Add(partialTrigger);
        var paidTrigger = new DataTrigger
        {
            Binding = new Binding("[paymentStatus]"),
            Value = "Paid"
        };
        paidTrigger.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
        paymentStyle.Triggers.Add(paidTrigger);
        payment.SetValue(Button.StyleProperty, paymentStyle);

        panel.AppendChild(approve);
        panel.AppendChild(reject);
        panel.AppendChild(payment);
    }

    private void RowViewButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        if (_selectedSchema?.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase) == true)
        {
            ViewContactRow(rowView);
            return;
        }

        if (_selectedSchema is not null && IsPaymentAccountsModule(_selectedSchema.Id))
        {
            OpenPaymentAccountWizard(rowView, isViewMode: true);
            return;
        }

        if (_selectedSchema is not null && IsStockLevelsModule(_selectedSchema.Id))
        {
            ViewStockLevelRow(rowView);
            return;
        }

        if (_selectedSchema is not null && IsSalesInvoiceModule(_selectedSchema.Id))
        {
            ViewSalesInvoiceRow(rowView);
            return;
        }

        if (_selectedSchema is not null && IsPurchaseModule(_selectedSchema.Id))
        {
            ViewPurchaseRow(rowView);
            return;
        }

        EditDataRow(rowView);
    }

    private void RowLedgerButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        if (_selectedSchema is null || !IsStockLevelsModule(_selectedSchema.Id))
        {
            return;
        }

        OpenStockMovementLedger(rowView);
    }

    private void RowContactLedgerButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        if (_selectedSchema is null || !_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        OpenContactLedger(rowView);
    }

    private void OpenContactLedger(DataRowView selectedRow)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        try
        {
            var contactValues = _selectedSchema.Fields.ToDictionary(
                field => field.Key,
                field => selectedRow.Row[field.Key]?.ToString() ?? string.Empty);

            var ledger = _contactLedgerService.Build(contactValues);
            var window = new ContactAccountLedgerWindow(ledger) { Owner = this };
            window.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Contact Ledger", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ViewStockLevelRow(DataRowView selectedRow)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => selectedRow.Row[field.Key]?.ToString() ?? string.Empty);

        var viewWindow = new StockLevelViewWindow(
            initialValues,
            _productStockMovementLedgerService,
            _locationLookup) { Owner = this };
        viewWindow.ShowDialog();
    }

    private void OpenStockMovementLedger(DataRowView selectedRow)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        try
        {
            var request = new StockMovementLedgerRequest
            {
                Sku = ReadRowText(selectedRow.Row, "sku"),
                ProductName = ReadRowText(selectedRow.Row, "productName"),
                Location = "All Warehouses",
                FromDate = new DateTime(2020, 1, 1),
                ToDate = DateTime.Today
            };

            var ledger = _productStockMovementLedgerService.Build(request);
            var window = new ProductStockMovementLedgerWindow(
                ledger,
                _productStockMovementLedgerService,
                _locationLookup,
                request) { Owner = this };
            window.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Stock Movement Ledger", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ViewContactRow(DataRowView selectedRow)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => selectedRow.Row[field.Key]?.ToString() ?? string.Empty);

        var viewWindow = new ContactViewWindow(initialValues, _contactLedgerService) { Owner = this };
        viewWindow.ShowDialog();

        if (!viewWindow.ContactUpdated || viewWindow.UpdatedValues is null)
        {
            return;
        }

        foreach (var field in _selectedSchema.Fields)
        {
            if (viewWindow.UpdatedValues.TryGetValue(field.Key, out var value))
            {
                selectedRow.Row[field.Key] = value ?? string.Empty;
            }
        }

        EnsureContactDefaults(selectedRow.Row, _selectedTable);
        NormalizeContactRows(_selectedTable);
        ApplyCurrentFilter();
        PersistSelectedModule();
        StatusText.Text = $"Updated contact '{ReadRowText(selectedRow.Row, "contactName")}'. Changes were saved automatically.";
    }

    private void RowEditButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        EditDataRow(rowView);
    }

    private void RowDeleteButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        if (TryBlockProtectedSuperAdminDelete(rowView.Row))
        {
            return;
        }

        DeleteDataRow(rowView);
    }

    private void RowConvertSalesOrderButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        ConvertSalesOrderToInvoice(rowView);
    }

    private void RowConvertPurchaseOrderButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        EditDataRow(rowView);
    }

    private void RowRecordPaymentButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        if (_selectedSchema is null || _selectedTable is null || !IsSalesInvoiceModule(_selectedSchema.Id))
        {
            return;
        }

        if (IsInvoiceFullyPaid(rowView.Row))
        {
            return;
        }

        if (HasPendingPayment(rowView.Row))
        {
            MessageBox.Show(this, "A payment is already pending approval for this invoice.", "Record Payment", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var invoiceNo = ReadRowText(rowView.Row, "invoiceNo");
        var approvedPaid = GetApprovedPaidAmount(DocumentPaymentStore.SaleDocumentType, invoiceNo, rowView.Row);
        var paymentWindow = new RecordPaymentWindow(rowView.Row, approvedPaidOverride: approvedPaid) { Owner = this };
        if (paymentWindow.ShowDialog() != true)
        {
            return;
        }

        ApplyInvoicePayment(rowView.Row, paymentWindow);
    }

    private void RowRecordPurchasePaymentButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        if (_selectedSchema is null || _selectedTable is null || !IsPurchaseModule(_selectedSchema.Id))
        {
            return;
        }

        if (IsInvoiceFullyPaid(rowView.Row))
        {
            return;
        }

        if (HasPendingPayment(rowView.Row))
        {
            MessageBox.Show(this, "A payment is already pending approval for this purchase.", "Record Payment", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var purchaseNo = ReadRowText(rowView.Row, "purchaseNo");
        var approvedPaid = GetApprovedPaidAmount(DocumentPaymentStore.PurchaseDocumentType, purchaseNo, rowView.Row);
        var paymentWindow = new RecordPaymentWindow(
            rowView.Row,
            documentNoColumn: "purchaseNo",
            partyColumn: "supplier",
            dateColumn: "purchaseDate",
            totalColumn: "grandTotal",
            sectionTitle: "Purchase Details",
            documentNoLabel: "Purchase No:",
            partyLabel: "Supplier:",
            dateLabel: "Purchase Date:",
            approvedPaidOverride: approvedPaid) { Owner = this };

        if (paymentWindow.ShowDialog() != true)
        {
            return;
        }

        ApplyPurchasePayment(rowView.Row, paymentWindow);
    }

    private static bool IsInvoiceFullyPaid(DataRow row)
    {
        if (row.Table.Columns.Contains("paymentStatus"))
        {
            var status = row["paymentStatus"]?.ToString() ?? string.Empty;
            if (status.Equals("Paid", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var totalColumn = row.Table.Columns.Contains("invoiceTotal")
            ? "invoiceTotal"
            : row.Table.Columns.Contains("grandTotal")
                ? "grandTotal"
                : null;
        if (totalColumn is null)
        {
            return false;
        }

        var total = ReadDecimal(row, totalColumn, 0);
        var paid = ReadDecimal(row, "paymentAmount", 0);
        return total > 0 && paid >= total;
    }

    private void ApplyInvoicePayment(DataRow invoiceRow, RecordPaymentWindow paymentWindow)
    {
        var payment = _paymentRecordingService.RecordPendingPayment(
            DocumentPaymentStore.SaleDocumentType,
            invoiceRow,
            "invoiceNo",
            "customer",
            "invoiceTotal",
            paymentWindow.PaymentAmount,
            paymentWindow.PaymentDate,
            paymentWindow.PaymentMethod,
            paymentWindow.PaymentAccount,
            paymentWindow.ReferenceNo,
            paymentWindow.Notes,
            paymentWindow.IsChequePayment ? paymentWindow.ChequeNumber : null,
            paymentWindow.IsChequePayment ? paymentWindow.ChequeBankName : null,
            paymentWindow.IsChequePayment ? paymentWindow.ChequeExpectedCreditDate : null);

        UpdatePendingPaymentFlags(invoiceRow, payment);
        PersistSelectedModule();
        RefreshRecordsGridBindings();
        ApplyCurrentFilter();
        StatusText.Text = $"Payment {payment.PaymentId} submitted for approval against invoice {payment.DocumentNo}.";
    }

    private void ApplyPurchasePayment(DataRow purchaseRow, RecordPaymentWindow paymentWindow)
    {
        var payment = _paymentRecordingService.RecordPendingPayment(
            DocumentPaymentStore.PurchaseDocumentType,
            purchaseRow,
            "purchaseNo",
            "supplier",
            "grandTotal",
            paymentWindow.PaymentAmount,
            paymentWindow.PaymentDate,
            paymentWindow.PaymentMethod,
            paymentWindow.PaymentAccount,
            paymentWindow.ReferenceNo,
            paymentWindow.Notes,
            paymentWindow.IsChequePayment ? paymentWindow.ChequeNumber : null,
            paymentWindow.IsChequePayment ? paymentWindow.ChequeBankName : null,
            paymentWindow.IsChequePayment ? paymentWindow.ChequeExpectedCreditDate : null);

        UpdatePendingPaymentFlags(purchaseRow, payment);
        PersistSelectedModule();
        RefreshRecordsGridBindings();
        ApplyCurrentFilter();
        StatusText.Text = $"Payment {payment.PaymentId} submitted for approval against purchase {payment.DocumentNo}.";
    }

    private void RowApprovePaymentButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView || _selectedSchema is null)
        {
            return;
        }

        var (documentType, documentNo, totalColumn) = ResolvePaymentDocumentContext(rowView.Row);
        if (string.IsNullOrWhiteSpace(documentNo))
        {
            return;
        }

        var pending = _documentPaymentStore.GetLatestPending(documentType, documentNo);
        if (pending is null)
        {
            MessageBox.Show(this, "No pending payment was found for this document.", "Approve Payment", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var approvalWindow = new ApprovePaymentWindow(pending) { Owner = this };
        if (approvalWindow.ShowDialog() != true || approvalWindow.Result is null)
        {
            return;
        }

        string? statusMessage = null;
        if (documentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            statusMessage = ApproveSalePayment(rowView.Row, pending, approvalWindow.Result, totalColumn);
        }
        else if (documentType.Equals(DocumentPaymentStore.PurchaseDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            statusMessage = ApprovePurchasePayment(rowView.Row, pending, approvalWindow.Result, totalColumn);
        }

        UpdatePendingPaymentFlags(rowView.Row, null);
        PersistSelectedModule();
        RefreshRecordsGridBindings();
        ApplyCurrentFilter();
        StatusText.Text = statusMessage ?? "Payment approved.";
    }

    private void RowRejectPaymentButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        var (documentType, documentNo, _) = ResolvePaymentDocumentContext(rowView.Row);
        var pending = _documentPaymentStore.GetLatestPending(documentType, documentNo);
        if (pending is null)
        {
            return;
        }

        var confirm = MessageBox.Show(
            $"Reject payment {pending.PaymentId} for Rs. {pending.Amount:0.00}?",
            "Reject Payment",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        _paymentRecordingService.RejectPayment(pending, rowView.Row);
        UpdatePendingPaymentFlags(rowView.Row, null);
        PersistSelectedModule();
        RefreshRecordsGridBindings();
        ApplyCurrentFilter();
        StatusText.Text = $"Payment {pending.PaymentId} rejected.";
    }

    private string ApproveSalePayment(
        DataRow invoiceRow,
        DocumentPaymentRecord pending,
        PaymentApprovalResult approval,
        string totalColumn)
    {
        var statusMessage = $"Payment {pending.PaymentId} approved for invoice {pending.DocumentNo}.";
        var voucherNo = _paymentRecordingService.ApprovePayment(
            pending,
            approval,
            invoiceRow,
            totalColumn,
            payment =>
            {
                if (_selectedSchema is null)
                {
                    return null;
                }

                try
                {
                    return _workflowService.RecordSalePayment(
                        invoiceRow,
                        _selectedSchema,
                        payment.Amount,
                        payment.CreditDate ?? payment.PaymentDate,
                        payment.PaymentMethod,
                        payment.PaymentAccount);
                }
                catch (Exception ex)
                {
                    statusMessage += $" GL payment voucher skipped: {ex.Message}";
                    return null;
                }
            });

        if (!string.IsNullOrWhiteSpace(voucherNo))
        {
            statusMessage += $" Journal voucher {voucherNo} created.";
        }

        return statusMessage;
    }

    private string ApprovePurchasePayment(
        DataRow purchaseRow,
        DocumentPaymentRecord pending,
        PaymentApprovalResult approval,
        string totalColumn)
    {
        var statusMessage = $"Payment {pending.PaymentId} approved for purchase {pending.DocumentNo}.";
        var voucherNo = _paymentRecordingService.ApprovePayment(
            pending,
            approval,
            purchaseRow,
            totalColumn,
            payment =>
            {
                if (_selectedSchema is null)
                {
                    return null;
                }

                try
                {
                    return _workflowService.RecordPurchasePayment(
                        purchaseRow,
                        _selectedSchema,
                        payment.Amount,
                        payment.CreditDate ?? payment.PaymentDate,
                        payment.PaymentMethod,
                        payment.PaymentAccount);
                }
                catch (Exception ex)
                {
                    statusMessage += $" GL payment voucher skipped: {ex.Message}";
                    return null;
                }
            });

        if (!string.IsNullOrWhiteSpace(voucherNo))
        {
            statusMessage += $" Journal voucher {voucherNo} created.";
        }

        return statusMessage;
    }

    private void ViewSalesInvoiceRow(DataRowView rowView)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        var invoiceNo = ReadRowText(rowView.Row, "invoiceNo");
        var chequePayment = ResolveChequePaymentForView(DocumentPaymentStore.SaleDocumentType, invoiceNo);
        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty);

        var wizard = new SalesWizardWindow(
            isEditMode: true,
            _documentLineStore,
            _documentCalculationService,
            initialValues,
            isViewOnly: true,
            chequePayment: chequePayment) { Owner = this };
        wizard.ShowDialog();
    }

    private void ViewPurchaseRow(DataRowView rowView)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        var purchaseNo = ReadRowText(rowView.Row, "purchaseNo");
        var chequePayment = ResolveChequePaymentForView(DocumentPaymentStore.PurchaseDocumentType, purchaseNo);
        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty);

        var wizard = new PurchaseWizardWindow(
            isEditMode: true,
            _documentLineStore,
            _documentCalculationService,
            initialValues,
            isViewOnly: true,
            chequePayment: chequePayment) { Owner = this };
        wizard.ShowDialog();
    }

    private DocumentPaymentRecord? ResolveChequePaymentForView(string documentType, string documentNo)
    {
        if (string.IsNullOrWhiteSpace(documentNo))
        {
            return null;
        }

        return _documentPaymentStore.GetForDocument(documentType, documentNo)
            .FirstOrDefault(item => item.IsCheque && !string.IsNullOrWhiteSpace(item.ChequeNumber));
    }

    private static (string DocumentType, string DocumentNo, string TotalColumn) ResolvePaymentDocumentContext(DataRow row)
    {
        if (row.Table.Columns.Contains("invoiceNo"))
        {
            return (DocumentPaymentStore.SaleDocumentType, ReadRowText(row, "invoiceNo"), "invoiceTotal");
        }

        return (DocumentPaymentStore.PurchaseDocumentType, ReadRowText(row, "purchaseNo"), "grandTotal");
    }

    private decimal GetApprovedPaidAmount(string documentType, string documentNo, DataRow row)
    {
        if (string.IsNullOrWhiteSpace(documentNo))
        {
            return ReadDecimal(row, "paymentAmount", 0);
        }

        var approved = _documentPaymentStore.SumApprovedAmount(documentType, documentNo);
        return approved > 0 ? approved : ReadDecimal(row, "paymentAmount", 0);
    }

    private static bool HasPendingPayment(DataRow row) =>
        row.Table.Columns.Contains("pendingPaymentFlag") &&
        ReadRowText(row, "pendingPaymentFlag").Equals("Yes", StringComparison.OrdinalIgnoreCase);

    private void UpdatePendingPaymentFlags(DataRow row, DocumentPaymentRecord? pending)
    {
        if (!row.Table.Columns.Contains("pendingPaymentFlag"))
        {
            row.Table.Columns.Add("pendingPaymentFlag", typeof(string));
        }

        if (!row.Table.Columns.Contains("pendingPaymentId"))
        {
            row.Table.Columns.Add("pendingPaymentId", typeof(string));
        }

        if (pending is not null)
        {
            row["pendingPaymentFlag"] = "Yes";
            row["pendingPaymentId"] = pending.PaymentId;
            return;
        }

        var (documentType, documentNo, totalColumn) = ResolvePaymentDocumentContext(row);
        var latestPending = _documentPaymentStore.GetLatestPending(documentType, documentNo);
        row["pendingPaymentFlag"] = latestPending is null ? string.Empty : "Yes";
        row["pendingPaymentId"] = latestPending?.PaymentId ?? string.Empty;
        _paymentRecordingService.ApplyApprovedTotals(row, documentType, documentNo, totalColumn);
    }

    private void SyncDocumentPaymentColumns(DataTable table, string moduleId)
    {
        if (!table.Columns.Contains("pendingPaymentFlag"))
        {
            table.Columns.Add("pendingPaymentFlag", typeof(string));
        }

        if (!table.Columns.Contains("pendingPaymentId"))
        {
            table.Columns.Add("pendingPaymentId", typeof(string));
        }

        var documentType = IsSalesInvoiceModule(moduleId)
            ? DocumentPaymentStore.SaleDocumentType
            : DocumentPaymentStore.PurchaseDocumentType;
        var documentNoColumn = IsSalesInvoiceModule(moduleId) ? "invoiceNo" : "purchaseNo";
        var totalColumn = IsSalesInvoiceModule(moduleId) ? "invoiceTotal" : "grandTotal";

        foreach (DataRow row in table.Rows)
        {
            var documentNo = ReadRowText(row, documentNoColumn);
            if (string.IsNullOrWhiteSpace(documentNo))
            {
                continue;
            }

            var pending = _documentPaymentStore.GetLatestPending(documentType, documentNo);
            row["pendingPaymentFlag"] = pending is null ? string.Empty : "Yes";
            row["pendingPaymentId"] = pending?.PaymentId ?? string.Empty;
            _paymentRecordingService.ApplyApprovedTotals(row, documentType, documentNo, totalColumn);
        }
    }

    private void ConvertSalesOrderToInvoice(DataRowView salesOrderRow)
    {
        if (_selectedSchema is null || _selectedTable is null || !IsSalesOrderModule(_selectedSchema.Id))
        {
            return;
        }

        var orderNo = ReadRowText(salesOrderRow.Row, "orderNo");
        if (string.IsNullOrWhiteSpace(orderNo))
        {
            MessageBox.Show(this, "Sales order number is missing.", "Convert to Invoice", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var orderStatus = ReadRowText(salesOrderRow.Row, "orderStatus");
        if (IsSalesOrderClosed(orderStatus))
        {
            MessageBox.Show(
                this,
                $"Sales Order {orderNo} is already {orderStatus} and cannot be converted again.",
                "Convert to Invoice",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var customer = ReadRowText(salesOrderRow.Row, "customer");
        if (string.IsNullOrWhiteSpace(customer))
        {
            MessageBox.Show(this, "Customer is required before converting to invoice.", "Convert to Invoice", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var orderLines = _documentLineStore.Load("sales-orders-lines.json", orderNo);
        if (orderLines.Count == 0)
        {
            MessageBox.Show(this, $"Sales order {orderNo} has no item lines to convert.", "Convert to Invoice", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var salesTable = _recordStore.Load(salesSchema);
        var invoiceNo = GenerateNextDocumentNumber(salesTable, "invoiceNo", "INV");
        var location = ReadRowText(salesOrderRow.Row, "location");
        if (string.IsNullOrWhiteSpace(location))
        {
            location = _locationLookup.ResolveDefaultLocation();
        }

        var defaults = new Dictionary<string, string>
        {
            ["invoiceNo"] = invoiceNo,
            ["customer"] = customer,
            ["socPoNo"] = ReadRowText(salesOrderRow.Row, "customerPo"),
            ["invoiceDate"] = TransactionDateTimeHelper.ToStorageNow(),
            ["warehouse"] = location,
            ["termDays"] = "0",
            ["status"] = "Draft",
            ["notes"] = ReadRowText(salesOrderRow.Row, "notes")
        };

        var invoiceLines = orderLines
            .Select((line, index) => CloneOrderLineForInvoice(line, invoiceNo, index + 1, location))
            .ToList();

        var wizard = new SalesWizardWindow(
            isEditMode: false,
            _documentLineStore,
            _documentCalculationService,
            defaults,
            invoiceLines) { Owner = this };

        if (wizard.ShowDialog() != true)
        {
            return;
        }

        var values = wizard.Values;
        var finalInvoiceNo = values.TryGetValue("invoiceNo", out var invoiceValue)
            ? invoiceValue?.Trim() ?? invoiceNo
            : invoiceNo;
        if (string.IsNullOrWhiteSpace(finalInvoiceNo))
        {
            finalInvoiceNo = invoiceNo;
        }

        var invoiceRow = salesTable.NewRow();
        foreach (var field in salesSchema.Fields)
        {
            invoiceRow[field.Key] = values.TryGetValue(field.Key, out var value) ? value ?? string.Empty : string.Empty;
        }

        salesTable.Rows.Add(invoiceRow);
        var conversionAutoPostResult = TryAutoPostOnSave(salesSchema, salesTable, invoiceRow);
        _recordStore.Save(salesSchema, salesTable);

        if (salesOrderRow.Row.Table.Columns.Contains("orderStatus"))
        {
            salesOrderRow.Row["orderStatus"] = "Completed";
        }

        if (salesOrderRow.Row.Table.Columns.Contains("notes"))
        {
            var conversionNote = $"Converted to invoice {finalInvoiceNo} on {DateTime.Today:yyyy-MM-dd}.";
            var existingNotes = ReadRowText(salesOrderRow.Row, "notes");
            salesOrderRow.Row["notes"] = string.IsNullOrWhiteSpace(existingNotes)
                ? conversionNote
                : existingNotes.Contains(conversionNote, StringComparison.OrdinalIgnoreCase)
                    ? existingNotes
                    : $"{existingNotes}{Environment.NewLine}{conversionNote}";
        }

        _recordStore.Save(_selectedSchema, _selectedTable);
        RecordsGrid.Items.Refresh();
        ApplyCurrentFilter();
        StatusText.Text = BuildSaveStatusMessage(
            $"Sales Order {orderNo} converted to Invoice {finalInvoiceNo}.",
            conversionAutoPostResult);
        ShowAutoPostWarningIfNeeded(conversionAutoPostResult);

        var conversionSuccessMessage = conversionAutoPostResult.Posted
            ? $"Sales Order {orderNo} converted successfully to Invoice {finalInvoiceNo}, and it was auto-posted."
            : $"Sales Order {orderNo} converted successfully to Invoice {finalInvoiceNo}.";
        MessageBox.Show(
            this,
            conversionSuccessMessage,
            "Convert to Invoice",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private static string ReadRowText(DataRow row, string columnName, string fallback = "")
    {
        if (!row.Table.Columns.Contains(columnName))
        {
            return fallback;
        }

        var value = row[columnName]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static bool IsSalesOrderClosed(string status)
    {
        return status.Equals("Completed", StringComparison.OrdinalIgnoreCase) ||
               status.Equals("Invoiced", StringComparison.OrdinalIgnoreCase) ||
               status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase);
    }

    private static DocumentLine CloneOrderLineForInvoice(DocumentLine source, string invoiceNo, int lineNo, string warehouse)
    {
        return new DocumentLine
        {
            DocumentNo = invoiceNo,
            LineNo = lineNo,
            Sku = source.Sku,
            ProductName = source.ProductName,
            Quantity = source.Quantity,
            UnitPrice = source.UnitPrice,
            UnitCost = source.UnitCost,
            ConversionFactor = source.ConversionFactor,
            ItemDiscount = source.ItemDiscount,
            AdtRate = source.AdtRate,
            HsCode = source.HsCode,
            UnitName = source.UnitName,
            BatchNumber = source.BatchNumber,
            ExpiryDate = source.ExpiryDate,
            GstRate = source.GstRate,
            Warehouse = string.IsNullOrWhiteSpace(source.Warehouse) ? warehouse : source.Warehouse
        };
    }

    private void EditDataRow(DataRowView selectedRow)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        if (TryBlockProtectedSuperAdminEdit(selectedRow.Row))
        {
            return;
        }

        var previousPostingStatus = IsAutoPostOnSaveModule(_selectedSchema.Id)
            ? ReadRowText(selectedRow.Row, "postingStatus")
            : string.Empty;
        var previousJournalReference = IsAutoPostOnSaveModule(_selectedSchema.Id)
            ? ReadRowText(selectedRow.Row, "journalReference")
            : string.Empty;
        var previousPostedOn = IsAutoPostOnSaveModule(_selectedSchema.Id)
            ? ReadRowText(selectedRow.Row, "postedOn")
            : string.Empty;

        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => selectedRow.Row[field.Key]?.ToString() ?? string.Empty);
        var previousChartAccountName = IsChartOfAccountsModule(_selectedSchema.Id)
            ? ReadRowText(selectedRow.Row, "accountName")
            : string.Empty;

        Dictionary<string, string?> values;
        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            var wizard = new ContactWizardWindow(isEditMode: true, initialValues) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPurchaseModule(_selectedSchema.Id))
        {
            var wizard = new PurchaseWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _documentCalculationService,
                initialValues) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPurchaseOrderModule(_selectedSchema.Id))
        {
            var isReadOnlyPo = IsReadOnlyPurchaseOrderStatus(ReadRowText(selectedRow.Row, "poStatus"));
            var wizard = new PurchaseOrderWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _documentCalculationService,
                initialValues,
                isReadOnlyPo) { Owner = this };

            var poNo = ReadRowText(selectedRow.Row, "poNo");
            wizard.ShowDialog();
            RefreshPurchaseOrderRowFromStore(selectedRow, poNo);

            if (wizard.DialogResult != true)
            {
                ApplyCurrentFilter();
                RecordsGrid.Items.Refresh();
                return;
            }

            values = wizard.Values;
        }
        else if (IsSalesOrderModule(_selectedSchema.Id))
        {
            var wizard = new SalesOrderWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _documentCalculationService,
                initialValues) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSalesReturnModule(_selectedSchema.Id))
        {
            var wizard = new SalesReturnWizardWindow(
                isEditMode: true,
                _documentLineStore,
                initialValues) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPurchaseReturnModule(_selectedSchema.Id))
        {
            var wizard = new PurchaseReturnWizardWindow(
                isEditMode: true,
                _documentLineStore,
                initialValues) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSalesModule(_selectedSchema.Id) || IsPosModule(_selectedSchema.Id))
        {
            var wizard = new SalesWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _documentCalculationService,
                initialValues) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsStockAdjustmentModule(_selectedSchema.Id))
        {
            var wizard = new StockAdjustmentWizardWindow(
                isEditMode: true,
                _stockMovementLineStore,
                _workflowService,
                initialValues) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsStockTransferModule(_selectedSchema.Id))
        {
            var wizard = new StockTransferWizardWindow(
                isEditMode: true,
                _stockMovementLineStore,
                _workflowService,
                initialValues) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductCategoryModule(_selectedSchema.Id))
        {
            var wizard = new ProductCategoryWizardWindow(isEditMode: true, initialValues) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductBrandModule(_selectedSchema.Id))
        {
            var wizard = new ProductBrandWizardWindow(isEditMode: true, initialValues) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductUnitModule(_selectedSchema.Id))
        {
            var wizard = new ProductUnitWizardWindow(isEditMode: true, initialValues) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSettingsSalesPersonModule(_selectedSchema.Id))
        {
            var wizard = new SalesPersonWizardWindow(isEditMode: true, initialValues) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductModule(_selectedSchema.Id))
        {
            var wizard = new ProductWizardWindow(isEditMode: true, initialValues) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsChartOfAccountsModule(_selectedSchema.Id))
        {
            var wizard = new ChartOfAccountWizardWindow(
                isEditMode: true,
                accountsTable: _selectedTable,
                initialValues: initialValues,
                currentAccountName: previousChartAccountName) { Owner = this };

            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPaymentAccountsModule(_selectedSchema.Id))
        {
            var wizard = new PaymentAccountWizardWindow(isEditMode: true, initialValues: initialValues) { Owner = this };
            if (wizard.ShowDialog() != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else
        {
            var editor = new RecordEditorWindow(
                _selectedSchema,
                initialValues,
                GetProtectedUserReadOnlyFieldKeys(selectedRow.Row)) { Owner = this };
            if (editor.ShowDialog() != true)
            {
                return;
            }

            values = editor.Values;
            EnforceProtectedSuperAdminFieldValues(selectedRow.Row, values);
        }

        if (IsChartOfAccountsModule(_selectedSchema.Id))
        {
            if (!TryPrepareChartOfAccountValues(values, selectedRow.Row, out var validationMessage))
            {
                MessageBox.Show(this, validationMessage, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else if (IsJournalVoucherModule(_selectedSchema.Id))
        {
            if (!TryPrepareJournalVoucherValues(values, selectedRow.Row, out var validationMessage))
            {
                MessageBox.Show(this, validationMessage, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        foreach (var field in _selectedSchema.Fields)
        {
            if (values.TryGetValue(field.Key, out var value))
            {
                selectedRow.Row[field.Key] = value ?? string.Empty;
            }
        }

        if (IsAutoPostOnSaveModule(_selectedSchema.Id) &&
            previousPostingStatus.Equals("Posted", StringComparison.OrdinalIgnoreCase))
        {
            if (selectedRow.Row.Table.Columns.Contains("postingStatus"))
            {
                selectedRow.Row["postingStatus"] = "Posted";
            }

            if (selectedRow.Row.Table.Columns.Contains("journalReference"))
            {
                selectedRow.Row["journalReference"] = previousJournalReference;
            }

            if (selectedRow.Row.Table.Columns.Contains("postedOn"))
            {
                selectedRow.Row["postedOn"] = previousPostedOn;
            }
        }

        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            EnsureContactDefaults(selectedRow.Row, _selectedTable);
            NormalizeContactRows(_selectedTable);
        }
        else if (IsChartOfAccountsModule(_selectedSchema.Id))
        {
            UpdateChartParentReferencesForRename(
                _selectedTable,
                previousChartAccountName,
                ReadRowText(selectedRow.Row, "accountName"));
            NormalizeChartOfAccountRows(_selectedTable);
        }

        var editAutoPostResult = TryAutoPostOnSave(selectedRow.Row);
        ApplyCurrentFilter();
        PersistSelectedModule();
        SyncPurchaseOrderFromPurchaseValues(values);
        SyncProductLocationInventory(values);
        StatusText.Text = BuildSaveStatusMessage(
            $"Updated one record in '{_selectedSchema.Title}'. Changes were saved automatically.",
            editAutoPostResult);
        ShowAutoPostWarningIfNeeded(editAutoPostResult);
    }

    private bool TryBlockProtectedSuperAdminDelete(DataRow row)
    {
        if (_selectedSchema is null || !IsSettingsUsersModule(_selectedSchema.Id))
        {
            return false;
        }

        if (!SystemUserBootstrapService.IsProtectedSuperAdmin(row))
        {
            return false;
        }

        MessageBox.Show(
            this,
            "The Super Admin account cannot be deleted.",
            "Delete",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
        return true;
    }

    private bool TryBlockProtectedSuperAdminEdit(DataRow row)
    {
        if (_selectedSchema is null ||
            !IsSettingsUsersModule(_selectedSchema.Id) ||
            AppSession.IsSuperUser ||
            !SystemUserBootstrapService.IsProtectedSuperAdmin(row))
        {
            return false;
        }

        MessageBox.Show(
            this,
            "You do not have permission to view or edit the Super Admin account.",
            "Users",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
        return true;
    }

    private void DeleteDataRow(DataRowView selectedRow)
    {
        if (_selectedTable is null)
        {
            return;
        }

        if (_selectedSchema is not null &&
            IsPurchaseOrderModule(_selectedSchema.Id) &&
            IsReadOnlyPurchaseOrderStatus(ReadRowText(selectedRow.Row, "poStatus")))
        {
            MessageBox.Show(
                this,
                "Completed purchase orders are locked and cannot be deleted.",
                "Delete",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (TryBlockProtectedSuperAdminDelete(selectedRow.Row))
        {
            return;
        }

        var confirm = MessageBox.Show(
            this,
            "Delete selected record?",
            "Delete",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        _selectedTable.Rows.Remove(selectedRow.Row);
        ApplyCurrentFilter();
        PersistSelectedModule();
        StatusText.Text = "Record deleted and saved automatically.";
    }

    private void RefreshLiveProductStockAfterInventoryChange()
    {
        if (_selectedSchema is null)
        {
            return;
        }

        if (!IsProductModule(_selectedSchema.Id) &&
            !IsStockLevelsModule(_selectedSchema.Id) &&
            !IsSalesModule(_selectedSchema.Id) &&
            !IsPurchaseModule(_selectedSchema.Id))
        {
            return;
        }

        try
        {
            var refreshed = _productLocationInventory.RefreshProductsFromStockLevels();
            if (IsProductModule(_selectedSchema.Id) && refreshed > 0 && _selectedTable is not null)
            {
                _selectedTable = _recordStore.Load(_selectedSchema);
                _activeView = _selectedTable.DefaultView;
                RecordsGrid.ItemsSource = _activeView;
                ApplyCurrentFilter();
            }
        }
        catch
        {
            // Live stock refresh is best-effort after posting.
        }
    }

    private void SyncProductLocationInventory(Dictionary<string, string?> values)
    {
        if (_selectedSchema is null || !IsProductModule(_selectedSchema.Id))
        {
            return;
        }

        try
        {
            var entries = ProductLocationInventoryService.ParseEntries(
                values.TryGetValue("productLocations", out var json) ? json : null);
            _productLocationInventory.SyncStockLevels(values, entries);
            var sku = values.TryGetValue("sku", out var skuValue) ? skuValue : null;
            _productLocationInventory.RefreshProductsFromStockLevels(sku);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Product saved, but stock levels could not be synced: {ex.Message}",
                "Stock Sync",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void PersistSelectedModule()
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        try
        {
            if (IsPurchaseModule(_selectedSchema.Id))
            {
                PersistPurchasesMergedWithStore();
                return;
            }

            _recordStore.Save(_selectedSchema, _selectedTable);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ReloadSelectedTableFromStore()
    {
        if (_selectedSchema is null)
        {
            return;
        }

        _selectedTable = _recordStore.Load(_selectedSchema);
        _activeView = _selectedTable.DefaultView;
        RecordsGrid.ItemsSource = _activeView;
        ConfigureFilterControls();
        ApplyCurrentFilter();
    }

    private string GetSecondDefaultLocation()
    {
        var locations = _locationLookup.LoadActiveLocationNames();
        return locations.Count > 1
            ? locations[1]
            : _locationLookup.ResolveDefaultLocation();
    }

    private void SyncPurchaseOrderFromPurchaseValues(IDictionary<string, string?> values)
    {
        if (!values.TryGetValue("purchaseOrderNo", out var poNoValue))
        {
            return;
        }

        var poNo = poNoValue?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(poNo))
        {
            return;
        }

        values.TryGetValue("purchaseNo", out var purchaseNoValue);
        var purchaseNo = purchaseNoValue?.Trim();
        _purchaseOrderFulfillment.SyncPurchaseOrderStatus(poNo, purchaseNo);
    }

    private void PersistPurchasesMergedWithStore()
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        var storeTable = _recordStore.Load(_selectedSchema);
        foreach (DataRow memoryRow in _selectedTable.Rows)
        {
            var purchaseNo = ReadRowText(memoryRow, "purchaseNo");
            if (string.IsNullOrWhiteSpace(purchaseNo))
            {
                continue;
            }

            var storeRow = storeTable.Rows.Cast<DataRow>()
                .FirstOrDefault(row =>
                    row.Table.Columns.Contains("purchaseNo") &&
                    string.Equals(ReadRowText(row, "purchaseNo"), purchaseNo, StringComparison.OrdinalIgnoreCase));

            if (storeRow is null)
            {
                storeRow = storeTable.NewRow();
                storeTable.Rows.Add(storeRow);
            }

            foreach (var field in _selectedSchema.Fields)
            {
                storeRow[field.Key] = memoryRow[field.Key]?.ToString() ?? string.Empty;
            }
        }

        _recordStore.Save(_selectedSchema, storeTable);
        _selectedTable = storeTable;
        _activeView = _selectedTable.DefaultView;
        SyncDocumentPaymentColumns(_selectedTable, _selectedSchema.Id);
        RecordsGrid.ItemsSource = _activeView;
        ApplyCurrentFilter();
        RecordsGrid.Items.Refresh();
    }

    private void RefreshRecordsGridBindings()
    {
        if (_activeView is null)
        {
            return;
        }

        var source = RecordsGrid.ItemsSource;
        RecordsGrid.ItemsSource = null;
        RecordsGrid.ItemsSource = source;
        RecordsGrid.Items.Refresh();
    }

    private void SearchTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_selectedSchema is null || _activeView is null)
        {
            return;
        }

        ApplyCurrentFilter();
    }

    private void ConfigureFilterControls()
    {
        ResetFilterControls();
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        _activeFilterFields = _selectedSchema.FilterFields?
            .Where(field => _selectedTable.Columns.Contains(field))
            .Take(4)
            .ToList() ?? [];

        var labels = new[] { FilterLabelOneText, FilterLabelTwoText, FilterLabelThreeText, FilterLabelFourText };
        var combos = new[] { FilterValueOneCombo, FilterValueTwoCombo, FilterValueThreeCombo, FilterValueFourCombo };

        for (var index = 0; index < labels.Length; index++)
        {
            if (index < _activeFilterFields.Count)
            {
                var field = _activeFilterFields[index];
                labels[index].Visibility = Visibility.Visible;
                combos[index].Visibility = Visibility.Visible;
                labels[index].Text = $"{ResolveFieldLabel(field)}:";
                PopulateFilterValues(field, combos[index]);
            }
            else
            {
                labels[index].Visibility = Visibility.Collapsed;
                combos[index].Visibility = Visibility.Collapsed;
                combos[index].ItemsSource = null;
            }
        }
    }

    private string ResolveFieldLabel(string fieldKey)
    {
        var schemaField = _selectedSchema?.Fields.FirstOrDefault(field =>
            string.Equals(field.Key, fieldKey, StringComparison.OrdinalIgnoreCase));
        return schemaField?.Label ?? fieldKey;
    }

    private void ResetFilterControls()
    {
        _activeFilterFields = [];
        SearchTextBox.Text = string.Empty;
        FilterValueOneCombo.ItemsSource = null;
        FilterValueTwoCombo.ItemsSource = null;
        FilterValueThreeCombo.ItemsSource = null;
        FilterValueFourCombo.ItemsSource = null;
        FilterValueOneCombo.SelectedIndex = -1;
        FilterValueTwoCombo.SelectedIndex = -1;
        FilterValueThreeCombo.SelectedIndex = -1;
        FilterValueFourCombo.SelectedIndex = -1;
        FilterLabelOneText.Visibility = Visibility.Collapsed;
        FilterLabelTwoText.Visibility = Visibility.Collapsed;
        FilterLabelThreeText.Visibility = Visibility.Collapsed;
        FilterLabelFourText.Visibility = Visibility.Collapsed;
    }

    private void PopulateFilterValues(string field, ComboBox valueCombo)
    {
        if (_selectedTable is null)
        {
            valueCombo.ItemsSource = null;
            valueCombo.SelectedIndex = -1;
            return;
        }

        List<string> values;
        if (LocationLookupService.IsLocationFilterField(field))
        {
            values = _locationLookup.LoadFilterOptionsForField(field, _selectedTable).ToList();
        }
        else if (ProductMasterLookupService.IsProductMasterFilterField(field))
        {
            values = _productMasterLookup.LoadFilterOptionsForField(field, _selectedTable).ToList();
        }
        else
        {
            values = _selectedTable.Rows.Cast<DataRow>()
                .Select(row => row[field]?.ToString() ?? string.Empty)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        valueCombo.ItemsSource = values;
        valueCombo.SelectedIndex = -1;
    }

    private void ApplyFilterButton_OnClick(object sender, RoutedEventArgs e) =>
        ApplyCurrentFilter();

    private void ResetFilterButton_OnClick(object sender, RoutedEventArgs e)
    {
        SearchTextBox.Text = string.Empty;
        FilterValueOneCombo.SelectedIndex = -1;
        FilterValueTwoCombo.SelectedIndex = -1;
        FilterValueThreeCombo.SelectedIndex = -1;
        FilterValueFourCombo.SelectedIndex = -1;
        ApplyCurrentFilter();
    }

    private void ApplyCurrentFilter()
    {
        if (_activeView is null || _selectedSchema is null)
        {
            return;
        }

        var conditions = new List<string>();
        var searchText = SearchTextBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var searchFields = _selectedSchema.SearchFields?.Where(field => _activeView.Table.Columns.Contains(field)).ToList()
                ?? [];
            if (searchFields.Count == 0)
            {
                searchFields = _activeView.Table.Columns.Cast<DataColumn>().Select(column => column.ColumnName).ToList();
            }

            var escaped = EscapeFilterValue(searchText);
            var searchCondition = string.Join(
                " OR ",
                searchFields.Select(field => $"Convert([{field}], 'System.String') LIKE '%{escaped}%'"));
            if (!string.IsNullOrWhiteSpace(searchCondition))
            {
                conditions.Add($"({searchCondition})");
            }
        }

        AddFilterCondition(conditions, 0, FilterValueOneCombo);
        AddFilterCondition(conditions, 1, FilterValueTwoCombo);
        AddFilterCondition(conditions, 2, FilterValueThreeCombo);
        AddFilterCondition(conditions, 3, FilterValueFourCombo);

        var usersVisibilityFilter = BuildUsersVisibilityFilter();
        if (!string.IsNullOrWhiteSpace(usersVisibilityFilter))
        {
            conditions.Add(usersVisibilityFilter);
        }

        _activeView.RowFilter = string.Join(" AND ", conditions);
        StatusText.Text = $"Showing {_activeView.Count} row(s) after filter.";
    }

    private void AddFilterCondition(List<string> conditions, int index, ComboBox valueCombo)
    {
        if (_activeFilterFields.Count <= index)
        {
            return;
        }

        var field = _activeFilterFields[index];
        var value = valueCombo.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(field) || string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var escaped = EscapeFilterValue(value);
        conditions.Add($"Convert([{field}], 'System.String') = '{escaped}'");
    }

    private static string EscapeFilterValue(string value) =>
        value.Replace("'", "''", StringComparison.Ordinal);

    private string? BuildUsersVisibilityFilter()
    {
        if (_selectedSchema is null ||
            _activeView is null ||
            !IsSettingsUsersModule(_selectedSchema.Id) ||
            AppSession.IsSuperUser)
        {
            return null;
        }

        var clauses = new List<string>();
        if (_activeView.Table.Columns.Contains("username"))
        {
            var adminUsername = EscapeFilterValue(SystemSuperAdminDefaults.Username);
            clauses.Add($"username <> '{adminUsername}'");
        }

        if (_activeView.Table.Columns.Contains("isSystemUser"))
        {
            clauses.Add(
                "(Convert(isSystemUser, 'System.String') <> 'true' AND Convert(isSystemUser, 'System.String') <> 'True' AND Convert(isSystemUser, 'System.String') <> '1')");
        }

        return clauses.Count == 0 ? null : $"({string.Join(" AND ", clauses)})";
    }

    private static IReadOnlyList<string> GetProtectedUserReadOnlyFieldKeys(DataRow row)
    {
        if (!SystemUserBootstrapService.IsProtectedSuperAdmin(row))
        {
            return [];
        }

        return ["username", "isSystemUser"];
    }

    private static void EnforceProtectedSuperAdminFieldValues(DataRow row, Dictionary<string, string?> values)
    {
        if (!SystemUserBootstrapService.IsProtectedSuperAdmin(row))
        {
            return;
        }

        values["username"] = ReadRowText(row, "username", SystemSuperAdminDefaults.Username);
        values["isSystemUser"] = SystemSuperAdminDefaults.IsSystemUser;
    }

}
