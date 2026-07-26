using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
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
    private static readonly CurrencyDisplayConverter CurrencyDisplayValueConverter = new();
    private static readonly TrueStringVisibilityConverter TrueStringVisibilityConverter = new();
    private static readonly PostedDocumentDeleteVisibilityConverter PostedDocumentDeleteVisibilityConverter = new();
    private static readonly PurchaseReturnBadgeVisibilityConverter PurchaseReturnBadgeVisibilityConverter = new();
    private static readonly SalesReturnBadgeVisibilityConverter SalesReturnBadgeVisibilityConverter = new();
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
    private readonly RoleLookupService _roleLookup;
    private readonly ProductMasterLookupService _productMasterLookup;
    private readonly ProductLocationInventoryService _productLocationInventory;
    private readonly ProductVariantService _productVariantService;
    private readonly PurchaseOrderFulfillmentService _purchaseOrderFulfillment;
    private readonly GeneralLedgerLinkService _generalLedgerLink;
    private readonly ContactLedgerService _contactLedgerService;
    private readonly PaymentAccountLedgerService _paymentAccountLedgerService;
    private readonly ChartOfAccountBalanceService _chartAccountBalanceService;
    private readonly ChartOfAccountLedgerService _chartAccountLedgerService;
    private readonly SalesStockAvailabilityService _salesStockAvailability;
    private readonly ProductStockMovementLedgerService _productStockMovementLedgerService;
    private readonly StockLevelReconciliationService _stockLevelReconciliationService;
    private readonly DocumentPaymentStore _documentPaymentStore;
    private readonly PaymentRecordingService _paymentRecordingService;
    private readonly ContactOpeningBalanceService _contactOpeningBalanceService;
    private readonly LoadFormInvoiceStore _loadFormInvoiceStore = new("AsapErpClone");
    private readonly PaymentSupervisionService _paymentSupervisionService;
    private readonly TaxScheduleService _taxScheduleService;
    private readonly PurchaseStockReceiptRepairService _purchaseStockReceiptRepair;
    private readonly ExpiryAlertSettingsService _expiryAlertSettingsService;
    private readonly ExpiryAlertQueryService _expiryAlertQueryService;
    private readonly UserGridLayoutStore _gridLayoutStore;
    private bool _purchaseStockRepairApplied;
    private bool _purchaseOrderStatusesReconciled;
    private bool _liveStockSyncedThisSession;
    private bool _stockLevelsReconciledThisSession;
    private bool _stockLevelsReconcileDirty = true;
    private int _lastStockLevelsReconciledCount;
    private bool _transactionGlAccountsEnsured;
    private bool _isLoadFormFeatureEnabled;
    private bool _isApplyingRecordsGridLayout;
    private int _dataChangeReloadSuspendCount;
    private readonly Dictionary<string, Window> _openModelessWindows = new(StringComparer.OrdinalIgnoreCase);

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
        _roleLookup = new RoleLookupService(_recordStore, _schemaCatalog);
        _productMasterLookup = new ProductMasterLookupService(_recordStore, _schemaCatalog);
        _productLocationInventory = new ProductLocationInventoryService(_recordStore, _schemaCatalog);
        _productVariantService = new ProductVariantService(_recordStore, _schemaCatalog);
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
        _chartAccountBalanceService = new ChartOfAccountBalanceService(
            _recordStore,
            _schemaCatalog,
            _paymentAccountLedgerService);
        _chartAccountLedgerService = new ChartOfAccountLedgerService(
            _recordStore,
            _schemaCatalog,
            _paymentAccountLedgerService);
        _productStockMovementLedgerService = new ProductStockMovementLedgerService(
            _recordStore,
            _documentLineStore,
            _stockMovementLineStore,
            _schemaCatalog);
        _stockLevelReconciliationService = new StockLevelReconciliationService(
            _recordStore,
            _schemaCatalog,
            _productStockMovementLedgerService,
            _locationLookup);
        _documentPaymentStore = new DocumentPaymentStore();
        _paymentRecordingService = new PaymentRecordingService(_documentPaymentStore);
        _contactOpeningBalanceService = new ContactOpeningBalanceService(_documentPaymentStore);
        _paymentSupervisionService = new PaymentSupervisionService(_documentPaymentStore, _recordStore, _schemaCatalog);
        _taxScheduleService = new TaxScheduleService(_recordStore, _schemaCatalog);
        _salesStockAvailability = new SalesStockAvailabilityService(_recordStore, _schemaCatalog);
        _purchaseStockReceiptRepair = new PurchaseStockReceiptRepairService(
            _recordStore,
            _schemaCatalog,
            _documentLineStore,
            _workflowService);
        _expiryAlertSettingsService = new ExpiryAlertSettingsService(_recordStore, _schemaCatalog);
        _expiryAlertQueryService = new ExpiryAlertQueryService(
            _recordStore,
            _documentLineStore,
            _schemaCatalog,
            _expiryAlertSettingsService);
        _expiryAlertSettingsService.EnsureDefaultPersisted();
        _gridLayoutStore = new UserGridLayoutStore("AsapErpClone");
        _isLoadFormFeatureEnabled = ResolveLoadFormFeatureEnabled();

        SearchTextBox.TextChanged += SearchTextBox_OnTextChanged;
        ReportsHostPanel.Initialize(_recordStore, _documentLineStore, _stockMovementLineStore, _schemaCatalog);
        InitializePaymentSupervisionPanel();
        RecordsGrid.ColumnReordered += RecordsGrid_OnColumnReordered;
        RecordsGrid.Sorting += RecordsGrid_OnSorting;
        DataChangeBus.Changed += DataChangeBus_OnChanged;
        Closed += MainWindow_OnClosed;

        ApplySignedInUserDisplay();
        LoadNavigationTree();
    }

    private void MainWindow_OnClosed(object? sender, EventArgs e)
    {
        SaveCurrentRecordsGridLayout();
        DataChangeBus.Changed -= DataChangeBus_OnChanged;
        RecordsGrid.Sorting -= RecordsGrid_OnSorting;
        RecordsGrid.ColumnReordered -= RecordsGrid_OnColumnReordered;
    }

    private void RecordsGrid_OnColumnReordered(object? sender, DataGridColumnEventArgs e) =>
        SaveCurrentRecordsGridLayout();

    private void RecordsGrid_OnSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        if (_activeView is null || _selectedTable is null)
        {
            return;
        }

        var sortMember = ResolveRecordsGridSortMember(e.Column);
        if (string.IsNullOrWhiteSpace(sortMember) || !_selectedTable.Columns.Contains(sortMember))
        {
            return;
        }

        var newDirection = e.Column.SortDirection != ListSortDirection.Ascending
            ? ListSortDirection.Ascending
            : ListSortDirection.Descending;

        foreach (var column in RecordsGrid.Columns)
        {
            column.SortDirection = null;
        }

        e.Column.SortDirection = newDirection;
        var directionSuffix = newDirection == ListSortDirection.Ascending ? "ASC" : "DESC";
        _activeView.Sort = $"{sortMember} {directionSuffix}";
    }

    private static string? ResolveRecordsGridSortMember(DataGridColumn column)
    {
        if (!string.IsNullOrWhiteSpace(column.SortMemberPath))
        {
            return column.SortMemberPath;
        }

        if (column is DataGridTextColumn textColumn && textColumn.Binding is Binding binding)
        {
            return ExtractDataRowMemberPath(binding.Path?.Path);
        }

        return null;
    }

    private static string? ExtractDataRowMemberPath(string? bindingPath)
    {
        if (string.IsNullOrWhiteSpace(bindingPath))
        {
            return null;
        }

        if (bindingPath.Length >= 2 && bindingPath[0] == '[' && bindingPath[^1] == ']')
        {
            return bindingPath[1..^1];
        }

        return null;
    }

    private void MarkStockLevelsReconcileDirty()
    {
        _stockLevelsReconcileDirty = true;
        _stockLevelsReconciledThisSession = false;
    }

    private static bool IsInventoryChangeScope(string scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
        {
            return false;
        }

        // DataChangeBus publishes keys like "module-file:purchases.json" / "module:purchases-list".
        var normalized = scope.Trim();
        if (normalized.StartsWith("module-file:", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["module-file:".Length..];
        }
        else if (normalized.StartsWith("module:", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized["module:".Length..];
        }

        if (normalized.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^5];
        }

        return normalized.Equals("stock-levels", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("stock-transfers", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("stock-adjustments", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("products", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("products-list", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("product-variants", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("purchases", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("purchases-list", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("sales", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("sales-list", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("sales-returns", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("purchase-returns", StringComparison.OrdinalIgnoreCase) ||
               normalized.Equals("pos-sales", StringComparison.OrdinalIgnoreCase);
    }

    private void DataChangeBus_OnChanged(string scope)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        var isCurrentModuleScope = ModuleStorageScope.MatchesChangeScope(_selectedSchema, scope);
        var isPaymentScope = scope.Equals("document-payments", StringComparison.OrdinalIgnoreCase) &&
                             (IsSalesInvoiceModule(_selectedSchema.Id) ||
                              IsPurchaseModule(_selectedSchema.Id) ||
                              IsPaymentSupervisionModule(_selectedSchema.Id));
        if (!isCurrentModuleScope && !isPaymentScope)
        {
            if (IsInventoryChangeScope(scope))
            {
                MarkStockLevelsReconcileDirty();
            }

            return;
        }

        if (IsInventoryChangeScope(scope))
        {
            MarkStockLevelsReconcileDirty();
        }

        if (_dataChangeReloadSuspendCount > 0)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (_selectedSchema is null || _dataChangeReloadSuspendCount > 0)
            {
                return;
            }

            ReloadSelectedTableFromStore();
        });
    }

    private IDisposable SuspendDataChangeReload()
    {
        _dataChangeReloadSuspendCount++;
        return new DataChangeReloadSuspendScope(this);
    }

    private sealed class DataChangeReloadSuspendScope(MainWindow owner) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            owner._dataChangeReloadSuspendCount = Math.Max(0, owner._dataChangeReloadSuspendCount - 1);
        }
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
        SignedInUserRoleText.Text = roleLabel.ToUpperInvariant();
        SignedInUserInitialsText.Text = BuildUserInitials(fullName);
    }

    private static string BuildUserInitials(string fullName)
    {
        var parts = fullName
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return "U";
        }

        if (parts.Length == 1)
        {
            return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
        }

        return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[^1][0])}";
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
            foreach (var window in Application.Current.Windows.OfType<MainWindow>().ToList())
            {
                window.Close();
            }

            app.PresentLoginWindow();
        }
    }

    private void OpenNewWindowButton_OnClick(object sender, RoutedEventArgs e)
    {
        var window = new MainWindow
        {
            Owner = null,
            ShowInTaskbar = true,
            WindowStyle = WindowStyle.SingleBorderWindow,
            ResizeMode = ResizeMode.CanResize,
            WindowStartupLocation = WindowStartupLocation.Manual,
            WindowState = WindowState.Normal
        };

        PositionFloatingMainWindow(window);
        window.Loaded += FloatingMainWindow_OnLoaded;
        window.Show();
        window.Activate();
    }

    private void FloatingMainWindow_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not MainWindow window)
        {
            return;
        }

        window.Loaded -= FloatingMainWindow_OnLoaded;
        window.WindowStyle = WindowStyle.SingleBorderWindow;
        window.ResizeMode = ResizeMode.CanResize;
        if (window.WindowState != WindowState.Normal)
        {
            window.WindowState = WindowState.Normal;
            PositionFloatingMainWindow(window);
        }
    }

    private void PositionFloatingMainWindow(Window window)
    {
        var area = SystemParameters.WorkArea;
        var width = Math.Min(area.Width * 0.82, Math.Max(window.MinWidth > 0 ? window.MinWidth : 1100, 1180));
        var height = Math.Min(area.Height * 0.82, Math.Max(window.MinHeight > 0 ? window.MinHeight : 650, 740));
        window.Width = width;
        window.Height = height;

        var offset = 36 * Math.Max(1, Application.Current.Windows.OfType<MainWindow>().Count() - 1);
        var left = area.Left + Math.Max(0, (area.Width - width) / 2) + offset;
        var top = area.Top + Math.Max(0, (area.Height - height) / 2) + offset;
        if (left + width > area.Right)
        {
            left = Math.Max(area.Left, area.Right - width);
        }

        if (top + height > area.Bottom)
        {
            top = Math.Max(area.Top, area.Bottom - height);
        }

        window.Left = left;
        window.Top = top;
    }

    private void ModuleHeaderDragArea_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        if (e.OriginalSource is DependencyObject source &&
            FindVisualAncestor<Button>(source) is not null)
        {
            return;
        }

        if (WindowState == WindowState.Maximized)
        {
            var mouseScreen = PointToScreen(e.GetPosition(this));
            var width = ActualWidth > 1 ? ActualWidth : Width;
            var height = ActualHeight > 1 ? ActualHeight : Height;
            WindowState = WindowState.Normal;
            Left = mouseScreen.X - (width / 2);
            Top = Math.Max(SystemParameters.WorkArea.Top, mouseScreen.Y - 24);
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Ignore if drag cannot start (e.g. button already captured mouse).
        }
    }

    private static T? FindVisualAncestor<T>(DependencyObject current)
        where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private void OpenWindowsManagerButton_OnClick(object sender, RoutedEventArgs e)
    {
        ShowModelessUnique(
            "manager:windows",
            () => new OpenWindowsManagerWindow(() =>
                Application.Current.Windows
                    .OfType<Window>()
                    .ToList())
            {
                Owner = this
            });
    }

    private bool TryActivateManagedWindow(string key)
    {
        if (!_openModelessWindows.TryGetValue(key, out var existing) || !existing.IsVisible)
        {
            return false;
        }

        if (existing.WindowState == WindowState.Minimized)
        {
            existing.WindowState = WindowState.Normal;
        }

        existing.Activate();
        existing.Focus();
        return true;
    }

    private void RegisterManagedWorkflowWindow(string key, Window window)
    {
        ModelessDialogRunner.EnableUnattendedClose(window);
        _openModelessWindows[key] = window;
        window.Closed += (_, _) => _openModelessWindows.Remove(key);
    }

    private void ShowModelessUnique(string key, Func<Window> createWindow)
    {
        if (TryActivateManagedWindow(key))
        {
            return;
        }

        var window = createWindow();
        RegisterManagedWorkflowWindow(key, window);
        window.Show();
        window.Activate();
    }

    private bool? ShowAsModelessDialog(Window window)
    {
        var result = ModelessDialogRunner.Show(window);
        if (IsVisible)
        {
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
            Focus();
        }

        return result;
    }

    private void LoadNavigationTree(string? preferredModuleId = null)
    {
        var nodes = BuildVisibleNavigationNodes(_configurationService.LoadNavigation())
            .Select(node => new NavigationNodeViewModel(node))
            .ToList();

        NavigationTree.ItemsSource = new ObservableCollection<NavigationNodeViewModel>(nodes);

        var startupNode = string.IsNullOrWhiteSpace(preferredModuleId)
            ? null
            : FindNodeByModuleId(nodes, preferredModuleId);
        startupNode ??= FindNodeByModuleId(nodes, "dashboard");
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

    private IReadOnlyList<NavigationNode> BuildVisibleNavigationNodes(IReadOnlyList<NavigationNode> nodes)
    {
        var visible = new List<NavigationNode>();
        foreach (var node in nodes)
        {
            var filtered = FilterNavigationNode(node);
            if (filtered is not null)
            {
                visible.Add(filtered);
            }
        }

        return visible;
    }

    private NavigationNode? FilterNavigationNode(NavigationNode node)
    {
        var moduleId = node.ModuleId?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(moduleId))
        {
            if (!_isLoadFormFeatureEnabled &&
                (IsLoadFormModule(moduleId) || IsSettingsDeliveryStatusModule(moduleId)))
            {
                return null;
            }
        }

        var filteredChildren = node.Children
            .Select(FilterNavigationNode)
            .Where(child => child is not null)
            .Cast<NavigationNode>()
            .ToList();

        if (string.IsNullOrWhiteSpace(moduleId) && filteredChildren.Count == 0)
        {
            return null;
        }

        return new NavigationNode
        {
            Title = node.Title,
            ModuleId = node.ModuleId,
            Children = filteredChildren
        };
    }

    private void SetModuleTitle(string title)
    {
        ModuleTitleText.Text = title;
        Title = string.IsNullOrWhiteSpace(title)
            ? "ASAP ERP"
            : $"{title} — ASAP ERP";
    }

    private void NavigationTree_OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        SaveCurrentRecordsGridLayout();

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
            SetPaymentSupervisionMode(false);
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
            var moduleId = ModuleStorageScope.ResolveNavigationModuleId(node.ModuleId!);
            _selectedSchema = _schemaCatalog.GetSchemaOrDefault(moduleId, node.Title);
            if (!_isLoadFormFeatureEnabled && IsLoadFormModule(_selectedSchema.Id))
            {
                StatusText.Text = "Load Form workflow is disabled from Settings.";
                return;
            }

            if (IsPaymentSupervisionModule(_selectedSchema.Id))
            {
                _selectedTable = null;
                _activeView = null;
                SetModuleTitle(_selectedSchema.Title);
                SetDashboardMode(false);
                SetPosMode(false);
                SetReportsMode(null);
                SetPaymentSupervisionMode(true);
                SetButtonsEnabled(false);
                StatusText.Text = "Payment supervision queue ready.";
                return;
            }

            if (IsReportsModule(_selectedSchema.Id))
            {
                _selectedTable = null;
                _activeView = null;
                SetModuleTitle(_selectedSchema.Title);
                SetDashboardMode(false);
                SetPosMode(false);
                SetPaymentSupervisionMode(false);
                SetReportsMode(_selectedSchema.Id);
                SetButtonsEnabled(false);
                StatusText.Text = $"Loaded {_selectedSchema.Title}.";
                return;
            }

            SetPaymentSupervisionMode(false);
            _selectedTable = _recordStore.Load(_selectedSchema);
            _activeView = _selectedTable.DefaultView;

            if (IsSettingsPrefixModule(_selectedSchema.Id))
            {
                EnsurePrefixSettingsDefaults(_selectedTable);
            }
            else if (IsCompanySettingsModule(_selectedSchema.Id))
            {
                EnsureCompanySettingsDefaults(_selectedTable);
            }
            else if (IsSettingsDeliveryStatusModule(_selectedSchema.Id))
            {
                EnsureDeliveryStatusDefaults(_selectedTable);
            }
            else if (IsSettingsUsersModule(_selectedSchema.Id))
            {
                EnsureDefaultAdminUser(_selectedTable);
            }
            else if (IsSettingsRolesModule(_selectedSchema.Id))
            {
                EnsureDefaultRoles(_selectedTable);
            }
            else if (IsSettingsExpiryAlertsModule(_selectedSchema.Id))
            {
                EnsureExpiryAlertSettingsDefaults(_selectedTable);
            }

            if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
            {
                NormalizeContactRows(_selectedTable);
            }

            if (IsChartOfAccountsModule(_selectedSchema.Id))
            {
                NormalizeChartOfAccountRows(_selectedTable);
                RefreshChartOfAccountOpeningBalances();
            }

            if (IsPaymentAccountsModule(_selectedSchema.Id))
            {
                NormalizePaymentAccountRows(_selectedTable);
            }

            if (IsFiscalYearModule(_selectedSchema.Id))
            {
                FiscalYearService.EnsureDefaults(_selectedTable);
            }

            if (IsTaxScheduleModule(_selectedSchema.Id))
            {
                _taxScheduleService.EnsureDefaults(_selectedTable);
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

            SetModuleTitle(_selectedSchema.Title);
            EnsurePurchaseStockReceiptsRepaired();

            if (IsPosModule(_selectedSchema.Id))
            {
                SetDashboardMode(false);
                SetPosMode(true);
                SetReportsMode(null);
                SetButtonsEnabled(false);
                StatusText.Text = "Ready to launch the POS terminal.";
                return;
            }

            SetPosMode(false);
            SetReportsMode(null);
            if (IsPurchaseOrderModule(_selectedSchema.Id))
            {
                if (!_purchaseOrderStatusesReconciled)
                {
                    _purchaseOrderFulfillment.ReconcileAllPurchaseOrderStatuses();
                    _purchaseOrderStatusesReconciled = true;
                    _selectedTable = _recordStore.Load(_selectedSchema);
                    _activeView = _selectedTable.DefaultView;
                }
            }

            var liveStockRefreshed = 0;
            if (IsProductModule(_selectedSchema.Id) || IsStockLevelsModule(_selectedSchema.Id))
            {
                EnsurePurchaseStockReceiptsRepaired();
                // Always re-align stock-levels from posted movements when opening this view
                // so PO→purchase posts cannot leave a stale snapshot (e.g. 10 vs ledger 11).
                EnsureStockLevelsReconciled(force: IsStockLevelsModule(_selectedSchema.Id));
                if (!_liveStockSyncedThisSession)
                {
                    liveStockRefreshed = _productLocationInventory.RefreshProductsFromStockLevels();
                    _liveStockSyncedThisSession = true;
                    if (IsProductModule(_selectedSchema.Id) && liveStockRefreshed > 0)
                    {
                        _selectedTable = _recordStore.Load(_selectedSchema);
                        _activeView = _selectedTable.DefaultView;
                    }
                }
            }

            ConfigureGridColumns();
            RecordsGrid.ItemsSource = _activeView;
            var hasSavedLayout = TryApplySavedRecordsGridLayout();
            if (!hasSavedLayout)
            {
                DataGridAutoSizeHelper.ScheduleApply(RecordsGrid);
            }

            ConfigureFilterControls();
            ApplyCurrentFilter();

            var statusMessage = $"Loaded '{_selectedSchema.Title}' with {_selectedTable.Rows.Count} record(s).";
            if (IsProductModule(_selectedSchema.Id) && liveStockRefreshed > 0)
            {
                statusMessage += $" Live stock synced for {liveStockRefreshed} product(s) from Stock Levels.";
            }
            else if (IsStockLevelsModule(_selectedSchema.Id) && liveStockRefreshed > 0)
            {
                statusMessage += $" Updated stock on {liveStockRefreshed} product(s) from current levels.";
            }
            else if (IsStockLevelsModule(_selectedSchema.Id))
            {
                var reconciled = _lastStockLevelsReconciledCount;
                if (reconciled > 0)
                {
                    statusMessage += $" Reconciled {reconciled} stock row(s) from movement ledger.";
                }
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
                : IsLoadFormModule(_selectedSchema.Id)
                    ? "Create Load Form"
                : IsPurchaseReturnModule(_selectedSchema.Id)
                    ? "Create Purchase Return"
                : IsSettingsPrefixModule(_selectedSchema.Id)
                    ? "Update Prefix"
                : IsCompanySettingsModule(_selectedSchema.Id)
                    ? "Update Company Settings"
                : IsSettingsSalesPersonModule(_selectedSchema.Id)
                        ? "Add Sales Person"
                : IsSettingsExpiryAlertsModule(_selectedSchema.Id)
                        ? "Update Expiry Alerts"
                : IsSettingsDeliveryStatusModule(_selectedSchema.Id)
                        ? "Add Delivery Status"
                    : IsSettingsUsersModule(_selectedSchema.Id)
                        ? "Add User"
                    : IsSettingsRolesModule(_selectedSchema.Id)
                        ? "Add Role"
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
                                            : IsFiscalYearModule(_selectedSchema.Id)
                                                ? "Add Fiscal Year"
                                            : IsTaxScheduleModule(_selectedSchema.Id)
                                                ? "Add New Schedule"
                                            : "Add";
            UpdateSelectionButtonState();
            UpdateChartOfAccountsToolbar();
            UpdateStockAdjustmentToolbar();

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

        if (IsCompanySettingsModule(_selectedSchema.Id) &&
            _selectedTable.DefaultView.Count > 0 &&
            _selectedTable.DefaultView[0] is DataRowView existingCompanyRow)
        {
            EditDataRow(existingCompanyRow);
            return;
        }

        if (IsSettingsExpiryAlertsModule(_selectedSchema.Id) &&
            _selectedTable.DefaultView.Count > 0 &&
            _selectedTable.DefaultView[0] is DataRowView existingExpiryAlertRow)
        {
            EditDataRow(existingExpiryAlertRow);
            return;
        }

        Dictionary<string, string?> values;
        ProductWizardWindow? productWizard = null;
        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            var wizard = new ContactWizardWindow(isEditMode: false) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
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
                ["status"] = "Received"
            };

            var wizard = new PurchaseWizardWindow(
                isEditMode: false,
                _documentLineStore,
                _documentCalculationService,
                defaults) { Owner = this };

            if (ShowAsModelessDialog(wizard) != true)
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

            if (ShowAsModelessDialog(wizard) != true)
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

            if (ShowAsModelessDialog(wizard) != true)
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
                _workflowService,
                defaults) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsLoadFormModule(_selectedSchema.Id))
        {
            var defaults = new Dictionary<string, string>
            {
                ["loadFormNo"] = GenerateNextDocumentNumber(_selectedTable, "loadFormNo", "LF"),
                ["loadFormDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["status"] = "Open"
            };

            var wizard = new LoadFormWizardWindow(
                isEditMode: false,
                _documentLineStore,
                defaults) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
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
                _workflowService,
                defaults) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSalesModule(_selectedSchema.Id))
        {
            var defaults = new Dictionary<string, string>
            {
                ["invoiceNo"] = GenerateNextSalesInvoiceNumber(),
                ["invoiceDate"] = TransactionDateTimeHelper.ToStorageNow(),
                ["warehouse"] = _locationLookup.ResolveDefaultLocation(),
                ["status"] = "Draft"
            };

            var wizard = new SalesWizardWindow(
                isEditMode: false,
                _documentLineStore,
                _documentCalculationService,
                defaults) { Owner = this };

            if (ShowAsModelessDialog(wizard) != true)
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

            if (ShowAsModelessDialog(wizard) != true)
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

            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductCategoryModule(_selectedSchema.Id))
        {
            var wizard = new ProductCategoryWizardWindow(isEditMode: false) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductBrandModule(_selectedSchema.Id))
        {
            var wizard = new ProductBrandWizardWindow(isEditMode: false) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductUnitModule(_selectedSchema.Id))
        {
            var wizard = new ProductUnitWizardWindow(isEditMode: false) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSettingsSalesPersonModule(_selectedSchema.Id))
        {
            var wizard = new SalesPersonWizardWindow(isEditMode: false) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSettingsDeliveryStatusModule(_selectedSchema.Id))
        {
            var wizard = new DeliveryStatusWizardWindow(isEditMode: false) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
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
            productWizard = new ProductWizardWindow(isEditMode: false, defaults) { Owner = this };
            if (ShowAsModelessDialog(productWizard) != true)
            {
                return;
            }

            values = productWizard.Values;
        }
        else if (IsChartOfAccountsModule(_selectedSchema.Id))
        {
            var wizard = new ChartOfAccountWizardWindow(
                isEditMode: false,
                accountsTable: _selectedTable) { Owner = this };

            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPaymentAccountsModule(_selectedSchema.Id))
        {
            var wizard = new PaymentAccountWizardWindow(isEditMode: false) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsFiscalYearModule(_selectedSchema.Id))
        {
            var wizard = new FiscalYearWizardWindow(isEditMode: false) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsTaxScheduleModule(_selectedSchema.Id))
        {
            var wizard = new TaxScheduleWizardWindow(isEditMode: false) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsStockLocationsModule(_selectedSchema.Id))
        {
            var defaults = new Dictionary<string, string>
            {
                ["locationCode"] = _locationLookup.GenerateNextLocationCode(),
                ["status"] = "Active"
            };

            var editor = new RecordEditorWindow(
                _selectedSchema,
                defaults,
                ["locationCode"]) { Owner = this };
            if (ShowAsModelessDialog(editor) != true)
            {
                return;
            }

            values = editor.Values;
        }
        else if (IsSettingsUsersModule(_selectedSchema.Id))
        {
            var editor = new RecordEditorWindow(BuildUsersEditorSchema(_selectedSchema)) { Owner = this };
            if (ShowAsModelessDialog(editor) != true)
            {
                return;
            }

            values = editor.Values;
        }
        else
        {
            var editor = new RecordEditorWindow(_selectedSchema) { Owner = this };
            if (ShowAsModelessDialog(editor) != true)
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
        else if (IsFiscalYearModule(_selectedSchema.Id))
        {
            if (!FiscalYearService.TryValidateValues(values, out var fiscalValidationMessage))
            {
                MessageBox.Show(this, fiscalValidationMessage, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }
        else if (IsTaxScheduleModule(_selectedSchema.Id))
        {
            if (!TaxScheduleService.TryValidateValues(values, out var taxScheduleValidationMessage))
            {
                MessageBox.Show(this, taxScheduleValidationMessage, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        JsonRecordStore.EnsureTableColumns(_selectedTable, _selectedSchema);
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
        Dictionary<string, string?>? createdContactSnapshot = null;
        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            NormalizeContactRows(_selectedTable);
            SyncContactBalances(_selectedTable);
            createdContactSnapshot = _selectedSchema.Fields.ToDictionary(
                field => field.Key,
                field => row[field.Key]?.ToString() ?? string.Empty,
                StringComparer.OrdinalIgnoreCase);
        }
        else if (IsChartOfAccountsModule(_selectedSchema.Id))
        {
            NormalizeChartOfAccountRows(_selectedTable);
        }
        else if (IsPaymentAccountsModule(_selectedSchema.Id))
        {
            NormalizePaymentAccountRows(_selectedTable);
            SyncPaymentAccountBalances(_selectedTable);
        }
        else if (IsFiscalYearModule(_selectedSchema.Id))
        {
            FiscalYearService.ApplyValuesToRow(row, values);
            FiscalYearService.ApplyActivationRules(_selectedTable!, row);
        }
        else if (IsTaxScheduleModule(_selectedSchema.Id))
        {
            _taxScheduleService.ApplyValuesToRow(row, values);
            _taxScheduleService.ApplyDefaultRules(_selectedTable!, row);
            _taxScheduleService.InvalidateCache();
        }

        TryApplyInlineDocumentPayment(_selectedSchema, row, values);
        var addAutoPostResult = TryAutoPostOnSave(row);
        addAutoPostResult = TryAutoFinalizePendingPaymentAfterSave(_selectedSchema, _selectedTable, row, addAutoPostResult);
        PersistSelectedModule();
        if (IsStockTransferModule(_selectedSchema.Id))
        {
            // Align stock-levels with the movement ledger (incl. TRANSFER OUT/IN) so sender
            // product ledgers stay balanced immediately after transfer.
            MarkStockLevelsReconcileDirty();
            EnsureStockLevelsReconciled(force: true);
        }

        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            EnsureContactVisibleAfterSave(createdContactSnapshot);
        }
        else if (IsSalesInvoiceModule(_selectedSchema.Id))
        {
            EnsureSalesInvoiceVisibleAfterSave(ReadRowText(row, "invoiceNo"));
        }
        else
        {
            ApplyCurrentFilter();
        }
        RefreshPaymentAccountBalances();
        RefreshContactBalances();
        SyncPurchaseOrderFromPurchaseValues(values);
        SyncProductLocationInventory(values);
        SyncProductVariantData(productWizard, values);
        StatusText.Text = BuildSaveStatusMessage(
            $"Added one record to '{_selectedSchema.Title}'. Changes were saved automatically.",
            addAutoPostResult);
        ShowAutoPostWarningIfNeeded(addAutoPostResult);
    }

    private void ViewButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (RecordsGrid.SelectedItem is not DataRowView selectedRow)
        {
            MessageBox.Show(this, "Select a row to view.", "View", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_selectedSchema is null)
        {
            return;
        }

        if (IsTaxScheduleModule(_selectedSchema.Id))
        {
            OpenTaxScheduleWizard(selectedRow, isViewMode: true);
            return;
        }

        if (IsFiscalYearModule(_selectedSchema.Id))
        {
            OpenFiscalYearWizard(selectedRow, isViewMode: true);
            return;
        }

        if (IsPaymentAccountsModule(_selectedSchema.Id))
        {
            OpenPaymentAccountWizard(selectedRow, isViewMode: true);
        }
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
            StatusText.Text = $"Saved {_selectedTable.Rows.Count} record(s).";
        }
        catch (InvalidOperationException ex) when (
            ex.Message.Contains("modified in another window", StringComparison.OrdinalIgnoreCase) &&
            TryPersistContactsWithReloadAfterConcurrency())
        {
            StatusText.Text = "Contacts were updated in another window. Your change was merged and saved.";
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
        var registerWindow = new PosOpenRegisterWindow
        {
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterScreen
        };
        if (ShowAsModelessDialog(registerWindow) != true)
        {
            StatusText.Text = "POS register open cancelled.";
            return;
        }

        var posWindow = new PosWindow(
            _recordStore,
            _schemaCatalog,
            _documentLineStore,
            _workflowService,
            registerWindow.OpeningCashAmount);

        ShowAsModelessDialog(posWindow);
        RefreshPaymentAccountBalances();
        RefreshContactBalances();
        MarkStockLevelsReconcileDirty();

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

        if (HasPendingPayment(row))
        {
            return new AutoPostResult(
                Posted: false,
                Summary: "Posting deferred until payment is approved.",
                ErrorMessage: null);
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
            EnsurePurchaseStockReceiptsRepaired();
            EnsureStockLevelsReconciled(force: true);
            RefreshLiveProductStockAfterInventoryChange();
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

        if (!autoPostResult.Posted && !string.IsNullOrWhiteSpace(autoPostResult.Summary))
        {
            return $"{baseMessage} {autoPostResult.Summary}";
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

        var expiryAlerts = _expiryAlertQueryService.BuildAlerts();
        OverviewExpiringSoonText.Text = expiryAlerts.Count.ToString(CultureInfo.InvariantCulture);
        ExpiryAlertsTitleText.Text = $"Expiry Alerts ({expiryAlerts.WarningDays} days)";
        ExpiryAlertsSummaryText.Text = expiryAlerts.Count == 0
            ? $"No products expiring within the next {expiryAlerts.WarningDays} days."
            : $"{expiryAlerts.Count} purchase line(s) expiring within {expiryAlerts.WarningDays} days.";
        ExpiryAlertsListBox.ItemsSource = expiryAlerts.Count == 0
            ? new[] { "No expiry alerts right now." }
            : expiryAlerts.Items.Select(ExpiryAlertQueryService.FormatAlertLine).ToList();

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
            ViewButton.IsEnabled = false;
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
        if (_transactionGlAccountsEnsured)
        {
            return;
        }

        try
        {
            new ChartOfAccountPostingSetupService(_recordStore, _schemaCatalog).EnsureRequiredAccounts();
            _transactionGlAccountsEnsured = true;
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
            PaymentSupervisionPanel.Visibility = Visibility.Collapsed;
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
            PaymentSupervisionPanel.Visibility = Visibility.Collapsed;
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
            PaymentSupervisionPanel.Visibility = Visibility.Collapsed;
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

    private void SetPaymentSupervisionMode(bool enabled)
    {
        if (enabled)
        {
            DashboardScrollViewer.Visibility = Visibility.Collapsed;
            PosLauncherPanel.Visibility = Visibility.Collapsed;
            ReportsHostPanel.Visibility = Visibility.Collapsed;
            PaymentSupervisionPanel.Visibility = Visibility.Visible;
            PaymentSupervisionPanel.RefreshQueue();
        }
        else
        {
            PaymentSupervisionPanel.Visibility = Visibility.Collapsed;
        }

        UpdateStandardModuleChromeVisibility();
    }

    private void UpdateStandardModuleChromeVisibility()
    {
        var showStandardGrid = DashboardScrollViewer.Visibility != Visibility.Visible &&
                               PosLauncherPanel.Visibility != Visibility.Visible &&
                               ReportsHostPanel.Visibility != Visibility.Visible &&
                               PaymentSupervisionPanel.Visibility != Visibility.Visible;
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

    private bool TryApplySavedRecordsGridLayout()
    {
        if (_selectedSchema is null || RecordsGrid.Columns.Count == 0)
        {
            return false;
        }

        var layout = _gridLayoutStore.Load(ResolveGridLayoutUserKey(), _selectedSchema.Id);
        if (layout is null || layout.Columns.Count == 0)
        {
            return false;
        }

        var indexedColumns = BuildGridColumnIdentityMap(RecordsGrid.Columns);
        var maxDisplayIndex = Math.Max(0, RecordsGrid.Columns.Count - 1);
        var applied = false;
        _isApplyingRecordsGridLayout = true;
        try
        {
            foreach (var saved in layout.Columns
                         .Where(item => item.DisplayIndex >= 0)
                         .OrderBy(item => item.DisplayIndex))
            {
                var key = new GridColumnIdentityKey(saved.Header, saved.HeaderOccurrence);
                if (!indexedColumns.TryGetValue(key, out var column))
                {
                    continue;
                }

                if (saved.Width is > 0)
                {
                    var width = saved.Width.Value;
                    // Keep Contacts TYPE compact even if an older saved layout was too wide.
                    if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase) &&
                        saved.Header.Equals("TYPE", StringComparison.OrdinalIgnoreCase))
                    {
                        width = Math.Min(width, 110);
                    }

                    column.Width = new DataGridLength(width);
                    applied = true;
                }

                var desiredIndex = Math.Clamp(saved.DisplayIndex, 0, maxDisplayIndex);
                if (column.DisplayIndex != desiredIndex)
                {
                    column.DisplayIndex = desiredIndex;
                    applied = true;
                }
            }
        }
        catch
        {
            // Ignore malformed or outdated saved layouts.
        }
        finally
        {
            _isApplyingRecordsGridLayout = false;
        }

        return applied;
    }

    private void SaveCurrentRecordsGridLayout()
    {
        if (_isApplyingRecordsGridLayout || _selectedSchema is null || RecordsGrid.Columns.Count == 0)
        {
            return;
        }

        var columns = BuildGridColumnIdentityMap(RecordsGrid.Columns)
            .Select(pair => new GridColumnLayoutDefinition
            {
                Header = pair.Key.Header,
                HeaderOccurrence = pair.Key.Occurrence,
                DisplayIndex = pair.Value.DisplayIndex,
                Width = pair.Value.Width.IsAbsolute && pair.Value.Width.Value > 0 ? pair.Value.Width.Value : null
            })
            .ToList();
        if (columns.Count == 0)
        {
            return;
        }

        _gridLayoutStore.Save(ResolveGridLayoutUserKey(), _selectedSchema.Id, columns);
    }

    private static Dictionary<GridColumnIdentityKey, DataGridColumn> BuildGridColumnIdentityMap(IList<DataGridColumn> columns)
    {
        var occurrences = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var map = new Dictionary<GridColumnIdentityKey, DataGridColumn>();
        foreach (var column in columns)
        {
            var header = (column.Header?.ToString() ?? string.Empty).Trim();
            if (!occurrences.TryGetValue(header, out var current))
            {
                current = 0;
            }

            var next = current + 1;
            occurrences[header] = next;
            map[new GridColumnIdentityKey(header, next)] = column;
        }

        return map;
    }

    private static string ResolveGridLayoutUserKey()
    {
        var user = AppSession.CurrentUser;
        if (user is null)
        {
            return "anonymous";
        }

        if (!string.IsNullOrWhiteSpace(user.Username))
        {
            return user.Username.Trim();
        }

        return string.IsNullOrWhiteSpace(user.Email) ? "anonymous" : user.Email.Trim();
    }

    private sealed record GridColumnIdentityKey(string Header, int Occurrence);

    private void UpdateSelectionButtonState()
    {
        var hasSelection = RecordsGrid.SelectedItem is DataRowView;
        var hasModule = _selectedSchema is not null && _selectedTable is not null;
        var showViewButton = hasModule &&
                             _selectedSchema is not null &&
                             (IsTaxScheduleModule(_selectedSchema.Id) ||
                              IsFiscalYearModule(_selectedSchema.Id) ||
                              IsPaymentAccountsModule(_selectedSchema.Id));
        ViewButton.Visibility = showViewButton ? Visibility.Visible : Visibility.Collapsed;
        ViewButton.IsEnabled = showViewButton && hasSelection;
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

        if (HasPendingPayment(selectedRow.Row))
        {
            MessageBox.Show(
                this,
                "This document has a payment pending approval. Post it after the payment is approved.",
                "Post Transaction",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            var result = _workflowService.Post(_selectedSchema, _selectedTable, selectedRow.Row);
            PersistSelectedModule();
            if (IsPurchaseModule(_selectedSchema.Id))
            {
                SyncPurchaseOrderFromPurchaseRow(selectedRow.Row);
            }
            _generalLedgerLink.LinkSystem(_workflowService);
            MarkStockLevelsReconcileDirty();
            EnsureStockLevelsReconciled(force: true);
            RefreshLiveProductStockAfterInventoryChange();
            RefreshPaymentAccountBalances();
            RefreshContactBalances();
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
        if (ShowAsModelessDialog(editor) != true)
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

    private static bool IsStockLocationsModule(string moduleId) =>
        moduleId.Equals("stock-locations", StringComparison.OrdinalIgnoreCase);

    private static bool IsStockTransferModule(string moduleId) =>
        moduleId.Equals("stock-transfers", StringComparison.OrdinalIgnoreCase);

    private static bool IsSalesOrderModule(string moduleId) =>
        moduleId.Equals("sales-orders", StringComparison.OrdinalIgnoreCase);

    private static bool IsSalesReturnModule(string moduleId) =>
        moduleId.Equals("sales-returns", StringComparison.OrdinalIgnoreCase);

    private static bool IsLoadFormModule(string moduleId) =>
        moduleId.Equals("load-forms", StringComparison.OrdinalIgnoreCase);

    private bool ResolveLoadFormFeatureEnabled() =>
        _roleLookup.IsLoadFormEnabledForRole(AppSession.CurrentUser?.Role ?? string.Empty);

    private void RefreshLoadFormFeatureFromRole()
    {
        var previous = _isLoadFormFeatureEnabled;
        _isLoadFormFeatureEnabled = ResolveLoadFormFeatureEnabled();
        if (previous == _isLoadFormFeatureEnabled)
        {
            return;
        }

        LoadNavigationTree(_selectedNode?.ModuleId);
        if (_selectedSchema is not null &&
            IsSalesInvoiceModule(_selectedSchema.Id) &&
            _selectedTable is not null)
        {
            ConfigureSalesInvoicesGridColumns();
        }
    }

    private static bool IsPurchaseReturnModule(string moduleId) =>
        moduleId.Equals("purchase-returns", StringComparison.OrdinalIgnoreCase);

    private static bool IsPosModule(string moduleId) =>
        moduleId.Equals("sales-pos", StringComparison.OrdinalIgnoreCase);

    private static bool IsReportsModule(string moduleId) =>
        moduleId.StartsWith("reports-", StringComparison.OrdinalIgnoreCase);

    private static bool IsPaymentSupervisionModule(string moduleId) =>
        moduleId.Equals("finance-payment-supervision", StringComparison.OrdinalIgnoreCase);

    private static bool IsSalesModule(string moduleId) =>
        moduleId.StartsWith("sales", StringComparison.OrdinalIgnoreCase) &&
        !IsSalesOrderModule(moduleId) &&
        !IsSalesReturnModule(moduleId) &&
        !IsLoadFormModule(moduleId) &&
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

    private static bool IsFiscalYearModule(string moduleId) =>
        moduleId.Equals("accounting-fiscal-years", StringComparison.OrdinalIgnoreCase);

    private static bool IsTaxScheduleModule(string moduleId) =>
        moduleId.Equals("accounting-tax-schedules", StringComparison.OrdinalIgnoreCase);

    private static bool IsSettingsPrefixModule(string moduleId) =>
        moduleId.Equals("settings-prefixes", StringComparison.OrdinalIgnoreCase);

    private static bool IsCompanySettingsModule(string moduleId) =>
        moduleId.Equals("admin-company-settings", StringComparison.OrdinalIgnoreCase);

    private static bool IsSettingsSalesPersonModule(string moduleId) =>
        moduleId.Equals("settings-sales-persons", StringComparison.OrdinalIgnoreCase);

    private static bool IsSettingsExpiryAlertsModule(string moduleId) =>
        moduleId.Equals(ExpiryAlertSettingsService.ModuleId, StringComparison.OrdinalIgnoreCase);

    private static bool IsSettingsDeliveryStatusModule(string moduleId) =>
        moduleId.Equals("settings-delivery-statuses", StringComparison.OrdinalIgnoreCase);

    private static bool IsSettingsUsersModule(string moduleId) =>
        moduleId.Equals("admin-users", StringComparison.OrdinalIgnoreCase);

    private static bool IsSettingsRolesModule(string moduleId) =>
        moduleId.Equals(RoleLookupService.ModuleId, StringComparison.OrdinalIgnoreCase);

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

    private string GenerateNextSalesInvoiceNumber()
    {
        var canonicalSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var storeTable = _recordStore.Load(canonicalSchema);
        return GenerateNextDocumentNumber(storeTable, "invoiceNo", "INV");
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
        var schema = _selectedSchema is not null &&
                     _selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase)
            ? _selectedSchema
            : _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
        JsonRecordStore.EnsureTableColumns(table, schema);

        var prefixes = GetContactPrefixSettings();
        foreach (DataRow row in table.Rows)
        {
            EnsureContactDefaults(row, table);
            EnsureContactCode(row, table, prefixes);
        }

        SyncContactOpeningPaymentFlags(table);
    }

    private void SyncContactOpeningPaymentFlags(DataTable table)
    {
        if (!table.Columns.Contains("canReceiveOpeningPayment"))
        {
            table.Columns.Add("canReceiveOpeningPayment", typeof(string));
        }

        if (!table.Columns.Contains("outstandingOpening"))
        {
            table.Columns.Add("outstandingOpening", typeof(string));
        }

        if (!table.Columns.Contains("displayBusinessName"))
        {
            table.Columns.Add("displayBusinessName", typeof(string));
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
        foreach (DataRow row in table.Rows)
        {
            row["displayBusinessName"] = ContactPartyMatcher.ResolveGridBusinessName(row);

            if (table.Columns.Contains("opening"))
            {
                var opening = decimal.TryParse(row["opening"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsedOpening)
                    ? parsedOpening
                    : 0m;
                row["opening"] = opening.ToString("0.00", CultureInfo.InvariantCulture);
            }

            var values = schema.Fields.ToDictionary(
                field => field.Key,
                field => row.Table.Columns.Contains(field.Key)
                    ? row[field.Key]?.ToString()
                    : null,
                StringComparer.OrdinalIgnoreCase);

            var outstandingOpening = _contactOpeningBalanceService.GetOutstandingOpening(values);
            row["outstandingOpening"] = outstandingOpening.ToString("0.00", CultureInfo.InvariantCulture);
            row["canReceiveOpeningPayment"] = _contactOpeningBalanceService.ShouldShowOpeningPaymentButton(values)
                ? "true"
                : "false";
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
        if (table.Columns.Contains("contactName"))
        {
            var personName = ContactPartyMatcher.ResolvePersonName(row);
            if (!string.IsNullOrWhiteSpace(personName))
            {
                row["contactName"] = personName;
            }
            else if (table.Columns.Contains("businessName"))
            {
                var businessName = row["businessName"]?.ToString()?.Trim() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(businessName))
                {
                    row["contactName"] = businessName;
                }
                else if (string.IsNullOrWhiteSpace(row["contactName"]?.ToString()))
                {
                    row["contactName"] = "Unnamed Contact";
                }
            }
            else if (string.IsNullOrWhiteSpace(row["contactName"]?.ToString()))
            {
                row["contactName"] = "Unnamed Contact";
            }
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
            TrySaveBestEffortForDefaults(table);
        }
    }

    private void EnsureExpiryAlertSettingsDefaults(DataTable table)
    {
        if (_selectedSchema is null || !IsSettingsExpiryAlertsModule(_selectedSchema.Id))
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

        changed |= SetDefaultValue(row, "warningDays", ExpiryAlertSettingsService.FormatWarningDaysOption(30));

        if (changed)
        {
            TrySaveBestEffortForDefaults(table);
        }
    }

    private void EnsureCompanySettingsDefaults(DataTable table)
    {
        if (_selectedSchema is null || !IsCompanySettingsModule(_selectedSchema.Id))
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

        changed |= SetDefaultValue(row, "defaultCurrency", "PKR");
        changed |= SetDefaultValue(row, "timeZone", "Asia/Karachi");

        if (changed)
        {
            TrySaveBestEffortForDefaults(table);
        }
    }

    private void EnsureDeliveryStatusDefaults(DataTable table)
    {
        if (_selectedSchema is null || !IsSettingsDeliveryStatusModule(_selectedSchema.Id))
        {
            return;
        }

        if (!DeliveryStatusLookupService.EnsureDefaultStatuses(table))
        {
            return;
        }

        TrySaveBestEffortForDefaults(table);
    }

    private void EnsureDefaultRoles(DataTable table)
    {
        if (_selectedSchema is null || !IsSettingsRolesModule(_selectedSchema.Id))
        {
            return;
        }

        if (RoleLookupService.EnsureDefaultRoleRows(table))
        {
            TrySaveBestEffortForDefaults(table);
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
            try
            {
                _recordStore.Save(_selectedSchema, table);
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("modified in another window", StringComparison.OrdinalIgnoreCase))
            {
                // Best-effort guard row update; another window already saved Users.
            }
        }
    }

    private void TrySaveBestEffortForDefaults(DataTable table)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        try
        {
            _recordStore.Save(_selectedSchema, table);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("modified in another window", StringComparison.OrdinalIgnoreCase))
        {
            // Defaults seeding is best-effort. Another window/session already saved.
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

    private bool SyncContactBalances(DataTable table)
    {
        if (_selectedSchema is null ||
            !_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return _contactLedgerService.SyncStoredBalances(_selectedSchema, table);
    }

    private void RefreshContactBalances()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");

        if (_selectedSchema is not null &&
            _selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase) &&
            _selectedTable is not null)
        {
            if (SyncContactBalances(_selectedTable))
            {
                TrySaveSchemaBestEffort(_selectedSchema, _selectedTable);
            }

            SyncContactOpeningPaymentFlags(_selectedTable);
            RecordsGrid.Items.Refresh();
            return;
        }

        var table = _recordStore.Load(schema);
        if (_contactLedgerService.SyncStoredBalances(schema, table))
        {
            TrySaveSchemaBestEffort(schema, table);
        }

        SyncContactOpeningPaymentFlags(table);
        TrySaveSchemaBestEffort(schema, table);
    }

    private void TrySaveSchemaBestEffort(ModuleSchema schema, DataTable table)
    {
        try
        {
            _recordStore.Save(schema, table);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("modified in another window", StringComparison.OrdinalIgnoreCase))
        {
            // Non-critical sync save; another window/session already wrote newer data.
        }
    }

    private bool SyncPaymentAccountBalances(DataTable table)
    {
        if (_selectedSchema is null || !IsPaymentAccountsModule(_selectedSchema.Id))
        {
            return false;
        }

        return _paymentAccountLedgerService.SyncStoredBalances(_selectedSchema, table);
    }

    private void RefreshPaymentAccountBalances()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("accounting-payment-accounts", "Payment Accounts");

        if (_selectedSchema is not null &&
            IsPaymentAccountsModule(_selectedSchema.Id) &&
            _selectedTable is not null)
        {
            if (SyncPaymentAccountBalances(_selectedTable))
            {
                _recordStore.Save(_selectedSchema, _selectedTable);
            }

            RefreshChartOfAccountOpeningBalances();
            RecordsGrid.Items.Refresh();
            return;
        }

        var table = _recordStore.Load(schema);
        if (_paymentAccountLedgerService.SyncStoredBalances(schema, table))
        {
            _recordStore.Save(schema, table);
        }

        RefreshChartOfAccountOpeningBalances();
    }

    private void RefreshChartOfAccountOpeningBalances()
    {
        var chartSchema = _schemaCatalog.GetSchemaOrDefault("accounting-chart-of-accounts", "Chart of Accounts");
        var paymentSchema = _schemaCatalog.GetSchemaOrDefault("accounting-payment-accounts", "Payment Accounts");
        var paymentTable = _recordStore.Load(paymentSchema);
        if (_paymentAccountLedgerService.SyncStoredBalances(paymentSchema, paymentTable))
        {
            _recordStore.Save(paymentSchema, paymentTable);
        }

        if (_selectedSchema is not null &&
            IsChartOfAccountsModule(_selectedSchema.Id) &&
            _selectedTable is not null)
        {
            var changed = SyncChartOpeningBalancesFromLinkedPaymentAccounts(_selectedTable, paymentTable);
            NormalizeChartOfAccountRows(_selectedTable);
            if (_chartAccountBalanceService.SyncStoredBalances(chartSchema, _selectedTable, paymentTable, paymentSchema))
            {
                changed = true;
            }

            if (changed)
            {
                TrySaveSchemaBestEffort(_selectedSchema, _selectedTable);
                RecordsGrid.Items.Refresh();
            }

            return;
        }

        var chartTable = _recordStore.Load(chartSchema);
        var changedOffline = SyncChartOpeningBalancesFromLinkedPaymentAccounts(chartTable, paymentTable);
        NormalizeChartOfAccountRows(chartTable);
        if (_chartAccountBalanceService.SyncStoredBalances(chartSchema, chartTable, paymentTable, paymentSchema))
        {
            changedOffline = true;
        }

        if (!changedOffline)
        {
            return;
        }

        TrySaveSchemaBestEffort(chartSchema, chartTable);
    }

    private static bool SyncChartOpeningBalancesFromLinkedPaymentAccounts(DataTable chartTable, DataTable paymentTable)
    {
        if (!chartTable.Columns.Contains("accountName") || !chartTable.Columns.Contains("openingBalance"))
        {
            return false;
        }

        var openingByChartAccount = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (DataRow paymentRow in paymentTable.Rows)
        {
            var linkedAccountName = PaymentAccountLookupService.ExtractChartAccountName(ReadRowText(paymentRow, "linkedAccount"));
            if (string.IsNullOrWhiteSpace(linkedAccountName))
            {
                continue;
            }

            openingByChartAccount[linkedAccountName] =
                openingByChartAccount.GetValueOrDefault(linkedAccountName) + ReadDecimal(paymentRow, "openingBalance", 0m);
        }

        var changed = false;
        foreach (DataRow chartRow in chartTable.Rows)
        {
            var accountName = ReadRowText(chartRow, "accountName");
            if (!openingByChartAccount.TryGetValue(accountName, out var linkedOpening))
            {
                continue;
            }

            var currentOpening = ReadDecimal(chartRow, "openingBalance", 0m);
            // Payment accounts created for purchases/sales often start with opening 0.
            // Never wipe an existing chart opening just because linked payment accounts
            // have no opening of their own.
            if (linkedOpening == 0m && currentOpening != 0m)
            {
                continue;
            }

            if (currentOpening == linkedOpening)
            {
                continue;
            }

            chartRow["openingBalance"] = linkedOpening.ToString("0.00", CultureInfo.InvariantCulture);
            changed = true;
        }

        return changed;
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
        values["voucherDate"] = TransactionDateTimeHelper.ToStorage(voucherDate);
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
        ResetRecordsGridLayout();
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

        if (IsProductModule(_selectedSchema.Id))
        {
            ConfigureProductsGridColumns();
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
            NormalizePurchaseDisplayFields();
            NormalizeDocumentPartyDisplay("supplier");
            ConfigurePurchasesGridColumns();
            return;
        }

        if (IsPurchaseOrderModule(_selectedSchema.Id))
        {
            NormalizeDocumentPartyDisplay("supplier");
            ConfigurePurchaseOrdersGridColumns();
            return;
        }

        if (IsPurchaseReturnModule(_selectedSchema.Id))
        {
            NormalizePurchaseReturnDisplayFields();
            NormalizeDocumentPartyDisplay("supplier");
            ConfigurePurchaseReturnsGridColumns();
            return;
        }

        if (IsSalesReturnModule(_selectedSchema.Id))
        {
            NormalizeSalesReturnDisplayFields();
            NormalizeDocumentPartyDisplay("customer");
            ConfigureSalesReturnsGridColumns();
            return;
        }

        if (IsLoadFormModule(_selectedSchema.Id))
        {
            ConfigureLoadFormsGridColumns();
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

        if (IsFiscalYearModule(_selectedSchema.Id))
        {
            ConfigureFiscalYearsGridColumns();
            return;
        }

        if (IsTaxScheduleModule(_selectedSchema.Id))
        {
            ConfigureTaxSchedulesGridColumns();
            return;
        }

        if (IsSettingsUsersModule(_selectedSchema.Id))
        {
            ConfigureUsersGridColumns();
            return;
        }

        if (IsSettingsRolesModule(_selectedSchema.Id))
        {
            ConfigureRolesGridColumns();
            return;
        }

        if (IsStockAdjustmentModule(_selectedSchema.Id))
        {
            ConfigureStockAdjustmentGridColumns();
            return;
        }

        var displayKeys = _selectedSchema.Fields.Select(field => field.Key).ToList();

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
                binding.Converter = CurrencyDisplayValueConverter;
            }

            var column = new DataGridTextColumn
            {
                Header = field.Label,
                Binding = binding,
                SortMemberPath = field.Key,
                Width = DataGridLength.Auto,
                IsReadOnly = true
            };

            if (field.Type.Equals("currency", StringComparison.OrdinalIgnoreCase))
            {
                column.ElementStyle = CreateRightAlignedTextStyle();
            }

            RecordsGrid.Columns.Add(column);
        }

        var actions = new DataGridTemplateColumn
        {
            Header = "Actions",
            CellTemplate = IsStockTransferModule(_selectedSchema.Id)
                ? BuildStockAdjustmentActionsTemplate()
                : BuildActionsTemplate(),
            Width = new DataGridLength(IsStockTransferModule(_selectedSchema.Id) ? 168 : 120),
            CanUserSort = false
        };
        RecordsGrid.Columns.Add(actions);
    }

    private void UpdateStockAdjustmentToolbar()
    {
        var show = _selectedSchema is not null && IsStockAdjustmentModule(_selectedSchema.Id);
        ExportListPdfButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ExportListExcelButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ExportListPdfButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSchema is null || _activeView is null || !IsStockAdjustmentModule(_selectedSchema.Id))
        {
            return;
        }

        var table = StockAdjustmentPrintService.BuildListTable(_selectedSchema, _activeView);
        StockAdjustmentPrintService.ExportPdf(this, table, "Stock-Adjustments.pdf");
    }

    private void ExportListExcelButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_selectedSchema is null || _activeView is null || !IsStockAdjustmentModule(_selectedSchema.Id))
        {
            return;
        }

        var table = StockAdjustmentPrintService.BuildListTable(_selectedSchema, _activeView);
        StockAdjustmentPrintService.ExportExcel(this, table, "Stock-Adjustments.csv");
    }

    private void ConfigureStockAdjustmentGridColumns()
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        foreach (var field in _selectedSchema.Fields)
        {
            if (!_selectedTable.Columns.Contains(field.Key))
            {
                continue;
            }

            var binding = new Binding($"[{field.Key}]");
            if (field.Type.Equals("currency", StringComparison.OrdinalIgnoreCase))
            {
                binding.Converter = CurrencyDisplayValueConverter;
            }

            var column = new DataGridTextColumn
            {
                Header = field.Label,
                Binding = binding,
                SortMemberPath = field.Key,
                Width = DataGridLength.Auto,
                IsReadOnly = true
            };

            if (field.Type.Equals("currency", StringComparison.OrdinalIgnoreCase))
            {
                column.ElementStyle = CreateRightAlignedTextStyle();
            }

            RecordsGrid.Columns.Add(column);
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Actions",
            CellTemplate = BuildStockAdjustmentActionsTemplate(),
            Width = new DataGridLength(168)
        });
    }

    private DataTemplate BuildStockAdjustmentActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        panel.AppendChild(GridActionButtonFactory.CreateViewButton(new RoutedEventHandler(RowViewButton_OnClick)));
        panel.AppendChild(GridActionButtonFactory.CreateEditButton(new RoutedEventHandler(RowEditButton_OnClick)));
        panel.AppendChild(GridActionButtonFactory.CreateDeleteButton(new RoutedEventHandler(RowDeleteButton_OnClick)));
        return new DataTemplate { VisualTree = panel };
    }

    private void ConfigureRolesGridColumns()
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        if (_selectedTable.Columns.Contains("roleName"))
        {
            RecordsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "Role Name",
                Binding = new Binding("[roleName]"),
                SortMemberPath = "roleName",
                Width = new DataGridLength(2, DataGridLengthUnitType.Star),
                IsReadOnly = true
            });
        }

        if (_selectedTable.Columns.Contains("paymentSupervision"))
        {
            RecordsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "Payment Supervision",
                Binding = new Binding("[paymentSupervision]")
                {
                    Converter = new PaymentSupervisionDisplayConverter()
                },
                SortMemberPath = "paymentSupervision",
                Width = DataGridLength.Auto,
                IsReadOnly = true
            });
        }

        if (_selectedTable.Columns.Contains("loadFormEnabled"))
        {
            RecordsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "Load Form",
                Binding = new Binding("[loadFormEnabled]")
                {
                    Converter = new PaymentSupervisionDisplayConverter()
                },
                SortMemberPath = "loadFormEnabled",
                Width = DataGridLength.Auto,
                IsReadOnly = true
            });
        }

        if (_selectedTable.Columns.Contains("status"))
        {
            RecordsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "Status",
                Binding = new Binding("[status]"),
                SortMemberPath = "status",
                Width = DataGridLength.Auto,
                IsReadOnly = true
            });
        }

        if (_selectedTable.Columns.Contains("description"))
        {
            RecordsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "Description",
                Binding = new Binding("[description]"),
                SortMemberPath = "description",
                Width = new DataGridLength(3, DataGridLengthUnitType.Star),
                IsReadOnly = true
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Actions",
            CellTemplate = BuildActionsTemplate(),
            Width = new DataGridLength(120)
        });
    }

    /// <summary>
    /// Clones the Users schema so the "role" field renders as a dropdown populated
    /// from the active roles defined in the Roles settings module.
    /// </summary>
    private ModuleSchema BuildUsersEditorSchema(ModuleSchema baseSchema)
    {
        _roleLookup.EnsureDefaultRoles();
        var roleNames = _roleLookup.GetActiveRoleNames();
        if (roleNames.Count == 0)
        {
            return baseSchema;
        }

        var fields = baseSchema.Fields
            .Select(field => field.Key.Equals("role", StringComparison.OrdinalIgnoreCase)
                ? new FieldSchema
                {
                    Key = field.Key,
                    Label = field.Label,
                    Type = "enum",
                    Required = field.Required,
                    DefaultValue = field.DefaultValue,
                    Options = roleNames.ToList()
                }
                : field)
            .ToList();

        return new ModuleSchema
        {
            Id = baseSchema.Id,
            Title = baseSchema.Title,
            Description = baseSchema.Description,
            StorageFile = baseSchema.StorageFile,
            Fields = fields,
            SearchFields = baseSchema.SearchFields,
            FilterFields = baseSchema.FilterFields,
            SummaryMetrics = baseSchema.SummaryMetrics
        };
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
                SortMemberPath = field.Key,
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
                MinWidth = 78,
                MaxWidth = 110,
                CellTemplate = BuildContactBadgeTemplate("contactType")
            });
        }

        if (_selectedTable.Columns.Contains("businessName"))
        {
            var businessField = _selectedTable.Columns.Contains("displayBusinessName")
                ? "displayBusinessName"
                : "businessName";
            var businessColumn = CreateContactTextColumn(
                businessField,
                "BUSINESS",
                ContactGridWidths.Business,
                TextAlignment.Left,
                FontWeights.Normal);
            businessColumn.MinWidth = 150;
            RecordsGrid.Columns.Add(businessColumn);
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

        if (_selectedTable.Columns.Contains("mobile"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "mobile",
                "MOBILE",
                ContactGridWidths.Mobile,
                TextAlignment.Left,
                FontWeights.Normal));
        }

        if (_selectedTable.Columns.Contains("opening") || _selectedTable.Columns.Contains("outstandingOpening"))
        {
            var openingField = _selectedTable.Columns.Contains("outstandingOpening")
                ? "outstandingOpening"
                : "opening";
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "OPENING",
                Width = ContactGridWidths.Amount,
                MinWidth = 92,
                CellTemplate = BuildContactAmountTemplate(openingField, new SolidColorBrush(Color.FromRgb(71, 85, 105)))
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
        RecordsGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
        RecordsGrid.ColumnHeaderHeight = 36;
        RecordsGrid.RowHeight = 40;
    }

    private static class ContactGridWidths
    {
        public static readonly DataGridLength Code = new(88);
        public static readonly DataGridLength Type = new(96);
        public static readonly DataGridLength Name = new(1.15, DataGridLengthUnitType.Star);
        public static readonly DataGridLength Business = new(1, DataGridLengthUnitType.Star);
        public static readonly DataGridLength Mobile = new(118);
        public static readonly DataGridLength Amount = new(98);
        public static readonly DataGridLength Filer = new(68);
        public static readonly DataGridLength Status = new(76);
        public static readonly DataGridLength Actions = new(164);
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

        var receivePayment = new FrameworkElementFactory(typeof(Button));
        receivePayment.SetValue(Button.ContentProperty, "\uE8C7");
        receivePayment.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        receivePayment.SetValue(Button.FontSizeProperty, 12.0);
        receivePayment.SetValue(Button.WidthProperty, 28.0);
        receivePayment.SetValue(Button.HeightProperty, 24.0);
        receivePayment.SetValue(Button.PaddingProperty, new Thickness(0));
        receivePayment.SetValue(Button.MarginProperty, new Thickness(4, 0, 0, 0));
        receivePayment.SetValue(Button.ForegroundProperty, Brushes.White);
        receivePayment.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(14, 116, 144)));
        receivePayment.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(8, 89, 110)));
        receivePayment.SetValue(Button.ToolTipProperty, "Receive Opening Balance Payment");
        receivePayment.SetBinding(
            UIElement.VisibilityProperty,
            new Binding("canReceiveOpeningPayment") { Converter = TrueStringVisibilityConverter });
        receivePayment.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowReceiveOpeningPaymentButton_OnClick));

        panel.AppendChild(view);
        panel.AppendChild(edit);
        panel.AppendChild(ledger);
        panel.AppendChild(receivePayment);
        return new DataTemplate { VisualTree = panel };
    }

    private void ConfigureProductsGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        ApplyProductsGridLayout();

        if (_selectedTable.Columns.Contains("sku"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "sku",
                "SKU",
                ProductGridWidths.Sku,
                TextAlignment.Left,
                FontWeights.SemiBold,
                new SolidColorBrush(Color.FromRgb(67, 56, 202))));
        }

        if (_selectedTable.Columns.Contains("name"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "name",
                "Product Name",
                ProductGridWidths.Name,
                TextAlignment.Left,
                FontWeights.SemiBold));
        }

        if (_selectedTable.Columns.Contains("category"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "category",
                "Category",
                ProductGridWidths.Category,
                TextAlignment.Left,
                FontWeights.Normal));
        }

        if (_selectedTable.Columns.Contains("unit"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "unit",
                "Unit of Measure",
                ProductGridWidths.Unit,
                TextAlignment.Left,
                FontWeights.Normal));
        }

        if (_selectedTable.Columns.Contains("brand"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "brand",
                "Brand",
                ProductGridWidths.Brand,
                TextAlignment.Left,
                FontWeights.Normal));
        }

        if (_selectedTable.Columns.Contains("costPrice"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "Cost Price",
                Width = ProductGridWidths.Amount,
                MinWidth = 96,
                CellTemplate = BuildCurrencyAmountTemplate("costPrice")
            });
        }

        if (_selectedTable.Columns.Contains("salePrice"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "Sales Price",
                Width = ProductGridWidths.Amount,
                MinWidth = 96,
                CellTemplate = BuildCurrencyAmountTemplate("salePrice")
            });
        }

        if (_selectedTable.Columns.Contains("stock"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "stock",
                "Stock (Live Total)",
                ProductGridWidths.Stock,
                TextAlignment.Right,
                FontWeights.SemiBold,
                new SolidColorBrush(Color.FromRgb(15, 23, 42))));
        }

        if (_selectedTable.Columns.Contains("status"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "Status",
                Width = ProductGridWidths.Status,
                MinWidth = 80,
                CellTemplate = BuildContactBadgeTemplate("status")
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Actions",
            Width = ProductGridWidths.Actions,
            MinWidth = 120,
            CellTemplate = BuildActionsTemplate()
        });
    }

    private void ApplyProductsGridLayout()
    {
        RecordsGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
        RecordsGrid.ColumnHeaderHeight = 36;
        RecordsGrid.RowHeight = 40;
    }

    private static class ProductGridWidths
    {
        public static readonly DataGridLength Sku = new(108);
        public static readonly DataGridLength Name = new(1.35, DataGridLengthUnitType.Star);
        public static readonly DataGridLength Category = new(120);
        public static readonly DataGridLength Unit = new(120);
        public static readonly DataGridLength Brand = new(100);
        public static readonly DataGridLength Amount = new(108);
        public static readonly DataGridLength Stock = new(132);
        public static readonly DataGridLength Status = new(88);
        public static readonly DataGridLength Actions = new(128);
    }

    private DataTemplate BuildCurrencyAmountTemplate(string fieldKey)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{fieldKey}]")
        {
            Converter = CurrencyDisplayValueConverter
        });
        text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(15, 23, 42)));
        return new DataTemplate { VisualTree = text };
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
                SortMemberPath = fieldKey,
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

    private void NormalizePurchaseDisplayFields()
    {
        if (_selectedTable is null)
        {
            return;
        }

        var changed = false;
        foreach (DataRow row in _selectedTable.Rows)
        {
            if (_selectedTable.Columns.Contains("postingStatus"))
            {
                var postingStatus = ReadRowText(row, "postingStatus");
                if (string.IsNullOrWhiteSpace(postingStatus))
                {
                    row["postingStatus"] = "Draft";
                    changed = true;
                    postingStatus = "Draft";
                }

                if (_selectedTable.Columns.Contains("status") &&
                    string.IsNullOrWhiteSpace(ReadRowText(row, "status")))
                {
                    row["status"] = postingStatus.Equals("Posted", StringComparison.OrdinalIgnoreCase)
                        ? "Received"
                        : "Draft";
                    changed = true;
                }
            }
            else if (_selectedTable.Columns.Contains("status") &&
                     string.IsNullOrWhiteSpace(ReadRowText(row, "status")))
            {
                row["status"] = "Draft";
                changed = true;
            }
        }

        if (changed && _selectedSchema is not null)
        {
            TrySaveSchemaBestEffort(_selectedSchema, _selectedTable);
        }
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

        Dictionary<string, (decimal Total, decimal Paid)> purchaseAmountsByNo;
        try
        {
            var purchasesSchema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
            var purchasesTable = _recordStore.Load(purchasesSchema);
            purchaseAmountsByNo = purchasesTable.Rows.Cast<DataRow>()
                .Where(row => !string.IsNullOrWhiteSpace(ReadRowText(row, "purchaseNo")))
                .GroupBy(row => ReadRowText(row, "purchaseNo"), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => (
                        Total: ReadDecimal(group.First(), "grandTotal", 0),
                        Paid: ReadDecimal(group.First(), "paymentAmount", 0)),
                    StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            purchaseAmountsByNo = new Dictionary<string, (decimal Total, decimal Paid)>(StringComparer.OrdinalIgnoreCase);
        }

        var changed = false;
        foreach (DataRow row in _selectedTable.Rows)
        {
            var returnAmount = ReadDecimal(row, "returnAmount", 0);
            var settledAmount = ReadDecimal(row, "settledAmount", 0);
            var purchaseNo = ReadRowText(row, "referenceBill");
            var amounts = purchaseAmountsByNo.GetValueOrDefault(purchaseNo);

            var settlementStatus = PurchaseReturnBalanceService.ResolveSettlementStatus(
                settledAmount,
                returnAmount,
                amounts.Total,
                amounts.Paid);

            if (_selectedTable.Columns.Contains("settlementStatus") &&
                !ReadRowText(row, "settlementStatus").Equals(settlementStatus, StringComparison.OrdinalIgnoreCase))
            {
                row["settlementStatus"] = settlementStatus;
                changed = true;
            }

            var displayStatus = settlementStatus.Equals("Completed", StringComparison.OrdinalIgnoreCase)
                ? "Completed"
                : "Pending";
            if (!ReadRowText(row, "status").Equals(displayStatus, StringComparison.OrdinalIgnoreCase))
            {
                row["status"] = displayStatus;
                changed = true;
            }
        }

        if (changed && _selectedSchema is not null)
        {
            TrySaveSchemaBestEffort(_selectedSchema, _selectedTable);
        }
    }

    private void NormalizeSalesReturnDisplayFields()
    {
        if (_selectedTable is null || !_selectedTable.Columns.Contains("refundProcessed"))
        {
            return;
        }

        Dictionary<string, decimal> invoicePaidByNo;
        try
        {
            var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
            var salesTable = _recordStore.Load(salesSchema);
            invoicePaidByNo = salesTable.Rows.Cast<DataRow>()
                .Where(row => !string.IsNullOrWhiteSpace(ReadRowText(row, "invoiceNo")))
                .GroupBy(row => ReadRowText(row, "invoiceNo"), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    group => group.Key,
                    group => ReadDecimal(group.First(), "paymentAmount", 0),
                    StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            invoicePaidByNo = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        }

        var changed = false;
        foreach (DataRow row in _selectedTable.Rows)
        {
            var returnAmount = ReadDecimal(row, "returnAmount", 0);
            var refundAmount = ReadDecimal(row, "refundAmount", 0);
            var invoiceNo = ReadRowText(row, "invoiceNo");
            invoicePaidByNo.TryGetValue(invoiceNo, out var paidAmount);

            var refundStatus = InvoiceReturnBalanceService.ResolveRefundStatus(
                refundAmount,
                returnAmount,
                paidAmount);

            if (!ReadRowText(row, "refundProcessed").Equals(refundStatus, StringComparison.OrdinalIgnoreCase))
            {
                row["refundProcessed"] = refundStatus;
                changed = true;
            }
        }

        if (changed && _selectedSchema is not null)
        {
            TrySaveSchemaBestEffort(_selectedSchema, _selectedTable);
        }
    }

    private void NormalizeDocumentPartyDisplay(string partyColumn)
    {
        if (_selectedTable is null || !_selectedTable.Columns.Contains(partyColumn))
        {
            return;
        }

        DataTable contactsTable;
        try
        {
            var contactsSchema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
            contactsTable = _recordStore.Load(contactsSchema);
        }
        catch
        {
            return;
        }

        foreach (DataRow row in _selectedTable.Rows)
        {
            var storedParty = ReadRowText(row, partyColumn);
            if (string.IsNullOrWhiteSpace(storedParty))
            {
                continue;
            }

            var businessName = ContactPartyMatcher.ResolveBusinessDisplayName(contactsTable, storedParty);
            if (!string.IsNullOrWhiteSpace(businessName) &&
                !businessName.Equals(storedParty, StringComparison.OrdinalIgnoreCase))
            {
                row[partyColumn] = businessName;
            }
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

    private void ConfigureSalesReturnsGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        RecordsGrid.LoadingRow -= SalesReturnsGrid_OnLoadingRow;
        RecordsGrid.LoadingRow += SalesReturnsGrid_OnLoadingRow;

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

        if (_selectedTable.Columns.Contains("invoiceNo"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "invoiceNo",
                "INVOICE NO",
                new DataGridLength(150),
                TextAlignment.Left,
                FontWeights.SemiBold,
                new SolidColorBrush(Color.FromRgb(37, 99, 235))));
        }

        if (_selectedTable.Columns.Contains("customer"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "customer",
                "CUSTOMER",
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

        if (_selectedTable.Columns.Contains("refundProcessed"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "STATUS",
                Width = new DataGridLength(110),
                CellTemplate = BuildSalesReturnStatusTemplate()
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(96),
            CellTemplate = BuildSalesReturnsActionsTemplate()
        });
    }

    private void ConfigureLoadFormsGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        RecordsGrid.LoadingRow -= LoadFormsGrid_OnLoadingRow;
        RecordsGrid.LoadingRow += LoadFormsGrid_OnLoadingRow;

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "#",
            Width = new DataGridLength(48),
            CellTemplate = BuildDataGridRowIndexTemplate()
        });

        if (_selectedTable.Columns.Contains("loadFormNo"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "LOAD FORM NO",
                Width = new DataGridLength(170),
                CellTemplate = BuildContactNameTemplate("loadFormNo")
            });
        }

        if (_selectedTable.Columns.Contains("customer"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "customer",
                "CUSTOMERS",
                new DataGridLength(1, DataGridLengthUnitType.Star),
                TextAlignment.Left,
                FontWeights.SemiBold));
        }

        if (_selectedTable.Columns.Contains("loadFormDate"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "DATE",
                Width = new DataGridLength(130),
                CellTemplate = BuildFormattedDateTemplate("loadFormDate")
            });
        }

        if (_selectedTable.Columns.Contains("deliveryman"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "deliveryman",
                "DELIVERYMAN",
                new DataGridLength(160),
                TextAlignment.Left,
                FontWeights.Normal));
        }

        if (_selectedTable.Columns.Contains("invoiceCount"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "invoiceCount",
                "INVOICES",
                new DataGridLength(90),
                TextAlignment.Center,
                FontWeights.SemiBold));
        }

        if (_selectedTable.Columns.Contains("totalAmount"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "AMOUNT",
                Width = new DataGridLength(110),
                CellTemplate = BuildContactAmountTemplate("totalAmount", new SolidColorBrush(Color.FromRgb(15, 23, 42)))
            });
        }

        if (_selectedTable.Columns.Contains("status"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "STATUS",
                Width = new DataGridLength(90),
                CellTemplate = BuildLoadFormStatusTemplate()
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(96),
            CellTemplate = BuildLoadFormsActionsTemplate()
        });
    }

    private void LoadFormsGrid_OnLoadingRow(object sender, DataGridRowEventArgs e)
    {
        if (_selectedSchema is null || !IsLoadFormModule(_selectedSchema.Id))
        {
            return;
        }

        e.Row.Header = (e.Row.GetIndex() + 1).ToString(CultureInfo.InvariantCulture);
    }

    private static DataTemplate BuildLoadFormStatusTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("[status]"));
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.FontSizeProperty, 12.0);

        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
        border.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.AppendChild(text);

        var borderStyle = new Style(typeof(Border));
        var textStyle = new Style(typeof(TextBlock));

        AddLoadFormStatusStyleTrigger(borderStyle, textStyle, "Open", "#DBEAFE", "#93C5FD", "#1D4ED8");
        AddLoadFormStatusStyleTrigger(borderStyle, textStyle, "Closed", "#DCFCE7", "#86EFAC", "#15803D");

        border.SetValue(Border.StyleProperty, borderStyle);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        return new DataTemplate { VisualTree = border };
    }

    private static void AddLoadFormStatusStyleTrigger(
        Style borderStyle,
        Style textStyle,
        string value,
        string backgroundHex,
        string borderHex,
        string foregroundHex)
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

    private DataTemplate BuildLoadFormsActionsTemplate()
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
        var closedTrigger = new DataTrigger
        {
            Binding = new Binding("[status]"),
            Value = "Closed"
        };
        closedTrigger.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
        editStyle.Triggers.Add(closedTrigger);
        edit.SetValue(Button.StyleProperty, editStyle);

        var delete = new FrameworkElementFactory(typeof(Button));
        delete.SetValue(Button.ContentProperty, "\uE74D");
        delete.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        delete.SetValue(Button.FontSizeProperty, 12.0);
        delete.SetValue(Button.WidthProperty, 28.0);
        delete.SetValue(Button.HeightProperty, 24.0);
        delete.SetValue(Button.PaddingProperty, new Thickness(0));
        delete.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        delete.SetValue(Button.ForegroundProperty, Brushes.White);
        delete.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(239, 68, 68)));
        delete.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(220, 38, 38)));
        delete.SetValue(Button.ToolTipProperty, "Delete");
        delete.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowDeleteButton_OnClick));

        panel.AppendChild(view);
        panel.AppendChild(edit);
        panel.AppendChild(delete);
        return new DataTemplate { VisualTree = panel };
    }

    private void SalesReturnsGrid_OnLoadingRow(object sender, DataGridRowEventArgs e)
    {
        if (_selectedSchema is null || !IsSalesReturnModule(_selectedSchema.Id))
        {
            return;
        }

        e.Row.Header = (e.Row.GetIndex() + 1).ToString(CultureInfo.InvariantCulture);
    }

    private static DataTemplate BuildSalesReturnStatusTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("[refundProcessed]")
        {
            Converter = new SalesReturnStatusDisplayConverter()
        });
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.FontSizeProperty, 12.0);

        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
        border.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.AppendChild(text);

        var borderStyle = new Style(typeof(Border));
        var textStyle = new Style(typeof(TextBlock));
        AddSalesReturnStatusStyleTriggers(borderStyle, textStyle);
        border.SetValue(Border.StyleProperty, borderStyle);
        text.SetValue(TextBlock.StyleProperty, textStyle);

        return new DataTemplate { VisualTree = border };
    }

    private static void AddSalesReturnStatusStyleTriggers(Style borderStyle, Style textStyle)
    {
        AddSalesReturnStatusTrigger(borderStyle, textStyle, SalesReturnRefundStatus.Adjusted, Color.FromRgb(219, 234, 254), Color.FromRgb(30, 64, 175));
        AddSalesReturnStatusTrigger(borderStyle, textStyle, SalesReturnRefundStatus.Processed, Color.FromRgb(220, 252, 231), Color.FromRgb(22, 101, 52));
        AddSalesReturnStatusTrigger(borderStyle, textStyle, "true", Color.FromRgb(220, 252, 231), Color.FromRgb(22, 101, 52));
        AddSalesReturnStatusTrigger(borderStyle, textStyle, "false", Color.FromRgb(254, 243, 199), Color.FromRgb(146, 64, 14));
        AddSalesReturnStatusTrigger(borderStyle, textStyle, SalesReturnRefundStatus.Pending, Color.FromRgb(254, 243, 199), Color.FromRgb(146, 64, 14));
    }

    private static void AddSalesReturnStatusTrigger(
        Style borderStyle,
        Style textStyle,
        string value,
        Color background,
        Color foreground)
    {
        var borderTrigger = new DataTrigger
        {
            Binding = new Binding("[refundProcessed]"),
            Value = value
        };
        borderTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(background)));

        var textTrigger = new DataTrigger
        {
            Binding = new Binding("[refundProcessed]"),
            Value = value
        };
        textTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(foreground)));

        borderStyle.Triggers.Add(borderTrigger);
        textStyle.Triggers.Add(textTrigger);
    }

    private DataTemplate BuildSalesReturnsActionsTemplate()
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
        AddSalesReturnFinalizedEditHideTrigger(editStyle, SalesReturnRefundStatus.Adjusted);
        AddSalesReturnFinalizedEditHideTrigger(editStyle, SalesReturnRefundStatus.Processed);
        AddSalesReturnFinalizedEditHideTrigger(editStyle, "true");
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
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "INVOICE",
                Width = new DataGridLength(180),
                CellTemplate = BuildSalesNumberTemplate()
            });
        }

        if (_selectedTable.Columns.Contains("customer"))
        {
            RecordsGrid.Columns.Add(CreateContactTextColumn(
                "customer",
                "CUSTOMER",
                new DataGridLength(1.2, DataGridLengthUnitType.Star),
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

        if (_selectedTable.Columns.Contains("onHoldSupervisionAmount"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "Under Superv.",
                Width = new DataGridLength(130),
                CellTemplate = BuildOnHoldSupervisionAmountTemplate()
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

        if (_selectedTable.Columns.Contains("postingStatus"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "POSTING",
                Width = new DataGridLength(100),
                CellTemplate = BuildPostingStatusTemplate()
            });
        }

        if (_isLoadFormFeatureEnabled && _selectedTable.Columns.Contains("deliveryStatus"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "DELIVERY",
                Width = new DataGridLength(110),
                CellTemplate = BuildDeliveryStatusTemplate()
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(200),
            CellTemplate = BuildSalesInvoiceActionsTemplate()
        });
    }

    private static void AppendDeliveryStatusButton(FrameworkElementFactory panel, RoutedEventHandler handler)
    {
        var delivery = new FrameworkElementFactory(typeof(Button));
        delivery.SetValue(Button.ContentProperty, "\uE806");
        delivery.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        delivery.SetValue(Button.FontSizeProperty, 12.0);
        delivery.SetValue(Button.WidthProperty, 28.0);
        delivery.SetValue(Button.HeightProperty, 24.0);
        delivery.SetValue(Button.PaddingProperty, new Thickness(0));
        delivery.SetValue(Button.MarginProperty, new Thickness(0, 0, 4, 0));
        delivery.SetValue(Button.ForegroundProperty, Brushes.White);
        delivery.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(124, 58, 237)));
        delivery.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(109, 40, 217)));
        delivery.SetValue(Button.ToolTipProperty, "Update Delivery Status");
        delivery.AddHandler(Button.ClickEvent, handler);
        panel.AppendChild(delivery);
    }

    private void RowUpdateDeliveryButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (!_isLoadFormFeatureEnabled)
        {
            return;
        }

        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        if (_selectedSchema is null ||
            (!IsSalesModule(_selectedSchema.Id) &&
             !IsSalesInvoiceModule(_selectedSchema.Id) &&
             !IsPosModule(_selectedSchema.Id)))
        {
            return;
        }

        var deliveryStatusLookup = new DeliveryStatusLookupService(_recordStore, _schemaCatalog);
        var window = new UpdateDeliveryStatusWindow(rowView.Row, deliveryStatusLookup) { Owner = this };
        if (ShowAsModelessDialog(window) != true || !window.StatusUpdated)
        {
            return;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault(_selectedSchema.Id, _selectedSchema.Title);
        var table = _recordStore.Load(schema);
        var invoiceNo = ReadRowText(rowView.Row, "invoiceNo");
        var updatedRow = table.Rows.Cast<DataRow>()
            .FirstOrDefault(row => ReadRowText(row, "invoiceNo").Equals(invoiceNo, StringComparison.OrdinalIgnoreCase));
        if (updatedRow is null)
        {
            return;
        }

        if (rowView.Row.Table.Columns.Contains("deliveryStatus") &&
            updatedRow.Table.Columns.Contains("deliveryStatus"))
        {
            rowView.Row["deliveryStatus"] = updatedRow["deliveryStatus"];
        }

        if (rowView.Row.Table.Columns.Contains("loadFormNo") &&
            updatedRow.Table.Columns.Contains("loadFormNo"))
        {
            rowView.Row["loadFormNo"] = updatedRow["loadFormNo"];
        }

        if (rowView.Row.Table.Columns.Contains("postingStatus") &&
            updatedRow.Table.Columns.Contains("postingStatus"))
        {
            rowView.Row["postingStatus"] = updatedRow["postingStatus"];
        }

        SyncPostedLockFlag(rowView.Row);
        RecordsGrid.Items.Refresh();
        StatusText.Text = $"Delivery status updated for invoice {invoiceNo}.";
    }

    private static DataTemplate BuildPostingStatusTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("[postingStatus]")
        {
            Converter = new BlankAsDraftConverter()
        });
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.FontSizeProperty, 12.0);

        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
        border.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.SetValue(Border.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(text);

        var borderStyle = new Style(typeof(Border));
        var textStyle = new Style(typeof(TextBlock));
        AddPostingStatusStyleTrigger(borderStyle, textStyle, "Draft", "#F1F5F9", "#CBD5E1", "#475569");
        AddPostingStatusStyleTrigger(borderStyle, textStyle, "Posted", "#DCFCE7", "#86EFAC", "#15803D");
        border.SetValue(Border.StyleProperty, borderStyle);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        return new DataTemplate { VisualTree = border };
    }

    private static void AddPostingStatusStyleTrigger(
        Style borderStyle,
        Style textStyle,
        string value,
        string backgroundHex,
        string borderHex,
        string foregroundHex)
    {
        var binding = new Binding("[postingStatus]")
        {
            Converter = new BlankAsDraftConverter()
        };
        var borderTrigger = new DataTrigger
        {
            Binding = binding,
            Value = value
        };
        borderTrigger.Setters.Add(new Setter(Border.BackgroundProperty, (Brush)new BrushConverter().ConvertFromString(backgroundHex)!));
        borderTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, (Brush)new BrushConverter().ConvertFromString(borderHex)!));

        var textTrigger = new DataTrigger
        {
            Binding = new Binding("[postingStatus]")
            {
                Converter = new BlankAsDraftConverter()
            },
            Value = value
        };
        textTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, (Brush)new BrushConverter().ConvertFromString(foregroundHex)!));

        borderStyle.Triggers.Add(borderTrigger);
        textStyle.Triggers.Add(textTrigger);
    }

    private static DataTemplate BuildDeliveryStatusTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("[deliveryStatus]")
        {
            FallbackValue = LoadFormDeliveryStatuses.Pending
        });
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.FontSizeProperty, 12.0);

        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
        border.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.AppendChild(text);

        var borderStyle = new Style(typeof(Border));
        var textStyle = new Style(typeof(TextBlock));
        AddDeliveryStatusStyleTrigger(borderStyle, textStyle, LoadFormDeliveryStatuses.Pending, "#FEF3C7", "#FCD34D", "#92400E");
        AddDeliveryStatusStyleTrigger(borderStyle, textStyle, LoadFormDeliveryStatuses.OnLoadForm, "#DBEAFE", "#93C5FD", "#1D4ED8");
        AddDeliveryStatusStyleTrigger(borderStyle, textStyle, LoadFormDeliveryStatuses.Delivered, "#DCFCE7", "#86EFAC", "#15803D");
        border.SetValue(Border.StyleProperty, borderStyle);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        return new DataTemplate { VisualTree = border };
    }

    private static void AddDeliveryStatusStyleTrigger(
        Style borderStyle,
        Style textStyle,
        string value,
        string backgroundHex,
        string borderHex,
        string foregroundHex)
    {
        var borderTrigger = new DataTrigger
        {
            Binding = new Binding("[deliveryStatus]") { FallbackValue = LoadFormDeliveryStatuses.Pending },
            Value = value
        };
        borderTrigger.Setters.Add(new Setter(Border.BackgroundProperty, (Brush)new BrushConverter().ConvertFromString(backgroundHex)!));
        borderTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, (Brush)new BrushConverter().ConvertFromString(borderHex)!));

        var textTrigger = new DataTrigger
        {
            Binding = new Binding("[deliveryStatus]") { FallbackValue = LoadFormDeliveryStatuses.Pending },
            Value = value
        };
        textTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, (Brush)new BrushConverter().ConvertFromString(foregroundHex)!));

        borderStyle.Triggers.Add(borderTrigger);
        textStyle.Triggers.Add(textTrigger);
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
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "BALANCE",
            Width = new DataGridLength(130),
            CellTemplate = BuildContactAmountTemplate("balance", new SolidColorBrush(Color.FromRgb(15, 23, 42)))
        });
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "status",
            "STATUS",
            new DataGridLength(100),
            TextAlignment.Left,
            FontWeights.SemiBold));
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(128),
            CellTemplate = BuildChartOfAccountsActionsTemplate()
        });
    }

    private DataTemplate BuildChartOfAccountsActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        panel.AppendChild(GridActionButtonFactory.CreateViewButton(new RoutedEventHandler(RowViewButton_OnClick)));
        panel.AppendChild(GridActionButtonFactory.CreateIconButton(
            glyph: "\uE9D2",
            tooltip: "View Ledger",
            backgroundR: 22,
            backgroundG: 163,
            backgroundB: 74,
            borderR: 21,
            borderG: 128,
            borderB: 61,
            handler: new RoutedEventHandler(RowChartLedgerButton_OnClick)));
        panel.AppendChild(GridActionButtonFactory.CreateEditButton(new RoutedEventHandler(RowEditButton_OnClick)));
        panel.AppendChild(GridActionButtonFactory.CreateDeleteButton(new RoutedEventHandler(RowDeleteButton_OnClick)));
        return new DataTemplate { VisualTree = panel };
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

    private void ConfigureFiscalYearsGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "yearName",
            "YEAR NAME",
            new DataGridLength(1.5, DataGridLengthUnitType.Star),
            TextAlignment.Left,
            FontWeights.SemiBold));
        RecordsGrid.Columns.Add(CreateFiscalYearDateColumn("startDate", "START DATE"));
        RecordsGrid.Columns.Add(CreateFiscalYearDateColumn("endDate", "END DATE"));
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "STATUS",
            Width = new DataGridLength(100),
            CellTemplate = BuildRecordStatusTemplate("status")
        });
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "IS ACTIVE",
            Width = new DataGridLength(100),
            CellTemplate = BuildRecordStatusTemplate("isActive")
        });
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "IS CLOSED",
            Width = new DataGridLength(100),
            CellTemplate = BuildFiscalYearClosedTemplate()
        });
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(130),
            CellTemplate = BuildFiscalYearActionsTemplate()
        });
    }

    private static DataGridTextColumn CreateFiscalYearDateColumn(string fieldKey, string header)
    {
        var binding = new Binding($"[{fieldKey}]")
        {
            Converter = new DateDisplayConverter()
        };

        return new DataGridTextColumn
        {
            Header = header,
            Binding = binding,
            SortMemberPath = fieldKey,
            Width = new DataGridLength(120),
            IsReadOnly = true
        };
    }

    private static DataTemplate BuildFiscalYearClosedTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        border.SetValue(Border.PaddingProperty, new Thickness(8, 2, 8, 2));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(219, 234, 254)));
        border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(147, 197, 253)));
        border.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("[isClosed]"));
        text.SetValue(TextBlock.FontSizeProperty, 11.0);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(29, 78, 216)));
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);

        var borderStyle = new Style(typeof(Border));
        var closedTrigger = new DataTrigger
        {
            Binding = new Binding("[isClosed]"),
            Value = FiscalYearService.ClosedValue
        };
        closedTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(241, 245, 249))));
        closedTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(203, 213, 225))));
        borderStyle.Triggers.Add(closedTrigger);

        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(29, 78, 216))));
        var closedTextTrigger = new DataTrigger
        {
            Binding = new Binding("[isClosed]"),
            Value = FiscalYearService.ClosedValue
        };
        closedTextTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(100, 116, 139))));
        textStyle.Triggers.Add(closedTextTrigger);

        border.SetValue(Border.StyleProperty, borderStyle);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        border.AppendChild(text);
        return new DataTemplate { VisualTree = border };
    }

    private DataTemplate BuildFiscalYearActionsTemplate()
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

        var activate = new FrameworkElementFactory(typeof(Button));
        activate.SetValue(Button.ContentProperty, "\uE73E");
        activate.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        activate.SetValue(Button.FontSizeProperty, 12.0);
        activate.SetValue(Button.WidthProperty, 28.0);
        activate.SetValue(Button.HeightProperty, 24.0);
        activate.SetValue(Button.PaddingProperty, new Thickness(0));
        activate.SetValue(Button.ForegroundProperty, Brushes.White);
        activate.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(34, 197, 94)));
        activate.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(22, 163, 74)));
        activate.SetValue(Button.ToolTipProperty, "Activate");
        activate.AddHandler(Button.ClickEvent, new RoutedEventHandler(RowActivateFiscalYearButton_OnClick));
        var activateStyle = new Style(typeof(Button));
        var hideWhenActive = new DataTrigger
        {
            Binding = new Binding("[isActive]"),
            Value = FiscalYearService.ActiveValue
        };
        hideWhenActive.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
        activateStyle.Triggers.Add(hideWhenActive);
        activate.SetValue(Button.StyleProperty, activateStyle);

        panel.AppendChild(view);
        panel.AppendChild(edit);
        panel.AppendChild(activate);
        return new DataTemplate { VisualTree = panel };
    }

    private void OpenFiscalYearWizard(DataRowView rowView, bool isViewMode = false)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);

        var wizard = new FiscalYearWizardWindow(
            isEditMode: !isViewMode,
            isViewMode: isViewMode,
            initialValues: initialValues) { Owner = this };

        if (isViewMode)
        {
            ShowAsModelessDialog(wizard);
            return;
        }

        if (ShowAsModelessDialog(wizard) != true)
        {
            return;
        }

        if (!FiscalYearService.TryValidateValues(wizard.Values, out var validationMessage))
        {
            MessageBox.Show(this, validationMessage, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        FiscalYearService.ApplyValuesToRow(rowView.Row, wizard.Values);
        FiscalYearService.ApplyActivationRules(_selectedTable, rowView.Row);
        ApplyCurrentFilter();
        PersistSelectedModule();
    }

    private void ConfigureTaxSchedulesGridColumns()
    {
        if (_selectedTable is null)
        {
            return;
        }

        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "scheduleCode",
            "CODE",
            new DataGridLength(90),
            TextAlignment.Left,
            FontWeights.SemiBold));
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "scheduleName",
            "NAME",
            new DataGridLength(1.6, DataGridLengthUnitType.Star),
            TextAlignment.Left,
            FontWeights.SemiBold));
        if (_selectedTable.Columns.Contains("gstRateFiler"))
        {
            RecordsGrid.Columns.Add(CreateTaxSchedulePercentColumn("gstRateFiler", "GST (FILER)"));
        }

        if (_selectedTable.Columns.Contains("gstRateNonFiler"))
        {
            RecordsGrid.Columns.Add(CreateTaxSchedulePercentColumn("gstRateNonFiler", "GST (NON-FILER)"));
        }

        if (_selectedTable.Columns.Contains("adtRateFiler"))
        {
            RecordsGrid.Columns.Add(CreateTaxSchedulePercentColumn("adtRateFiler", "ADT (FILER)"));
        }

        if (_selectedTable.Columns.Contains("adtRateNonFiler"))
        {
            RecordsGrid.Columns.Add(CreateTaxSchedulePercentColumn("adtRateNonFiler", "ADT (NON-FILER)"));
        }
        RecordsGrid.Columns.Add(CreateContactTextColumn(
            "isDefault",
            "DEFAULT",
            new DataGridLength(90),
            TextAlignment.Center,
            FontWeights.SemiBold));
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "STATUS",
            Width = new DataGridLength(100),
            CellTemplate = BuildRecordStatusTemplate("status")
        });
        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(118),
            CellTemplate = BuildTaxScheduleActionsTemplate()
        });
    }

    private static DataGridTemplateColumn CreateTaxSchedulePercentColumn(string fieldKey, string header)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{fieldKey}]")
        {
            Converter = Converters.TaxSchedulePercentDisplayConverter.Instance
        });
        text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);

        return new DataGridTemplateColumn
        {
            Header = header,
            Width = new DataGridLength(120),
            CellTemplate = new DataTemplate { VisualTree = text }
        };
    }

    private DataTemplate BuildTaxScheduleActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        panel.AppendChild(GridActionButtonFactory.CreateViewButton(new RoutedEventHandler(RowViewButton_OnClick)));
        panel.AppendChild(GridActionButtonFactory.CreateEditButton(new RoutedEventHandler(RowEditButton_OnClick)));
        return new DataTemplate { VisualTree = panel };
    }

    private void OpenTaxScheduleWizard(DataRowView rowView, bool isViewMode = false)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);

        var wizard = new TaxScheduleWizardWindow(
            isEditMode: !isViewMode,
            isViewMode: isViewMode,
            initialValues: initialValues) { Owner = this };

        if (isViewMode)
        {
            ShowAsModelessDialog(wizard);
            return;
        }

        if (ShowAsModelessDialog(wizard) != true)
        {
            return;
        }

        if (!TaxScheduleService.TryValidateValues(wizard.Values, out var validationMessage))
        {
            MessageBox.Show(this, validationMessage, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _taxScheduleService.ApplyValuesToRow(rowView.Row, wizard.Values);
        _taxScheduleService.ApplyDefaultRules(_selectedTable!, rowView.Row);
        _taxScheduleService.InvalidateCache();
        ApplyCurrentFilter();
        PersistSelectedModule();
    }

    private void RowActivateFiscalYearButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView || _selectedTable is null)
        {
            return;
        }

        if (ReadRowText(rowView.Row, "isClosed").Equals(FiscalYearService.ClosedValue, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Closed fiscal years cannot be activated.", "Activate Fiscal Year", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        FiscalYearService.ActivateRow(_selectedTable, rowView.Row);
        ApplyCurrentFilter();
        PersistSelectedModule();
        StatusText.Text = $"Fiscal year {ReadRowText(rowView.Row, "yearName")} is now the active year.";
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
            ShowAsModelessDialog(details);
            if (details.AccountUpdated)
            {
                foreach (var field in _selectedSchema.Fields)
                {
                    if (details.AccountValues.TryGetValue(field.Key, out var updated))
                    {
                        rowView.Row[field.Key] = updated;
                    }
                }
            }

            if (SyncPaymentAccountBalances(_selectedTable!))
            {
                PersistSelectedModule();
            }

            RecordsGrid.Items.Refresh();
            ApplyCurrentFilter();
            return;
        }

        var wizard = new PaymentAccountWizardWindow(
            isEditMode: true,
            isViewMode: false,
            initialValues: initialValues) { Owner = this };
        if (ShowAsModelessDialog(wizard) == true)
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
                SortMemberPath = "purchaseNo",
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
                CellTemplate = BuildContactAmountTemplate(
                    "grandTotal",
                    new SolidColorBrush(Color.FromRgb(15, 23, 42)))
            });
        }

        if (_selectedTable.Columns.Contains("onHoldSupervisionAmount"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "Under Superv.",
                Width = new DataGridLength(130),
                CellTemplate = BuildOnHoldSupervisionAmountTemplate()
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

        if (_selectedTable.Columns.Contains("postingStatus"))
        {
            RecordsGrid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "POSTING",
                Width = new DataGridLength(100),
                CellTemplate = BuildPostingStatusTemplate()
            });
        }

        RecordsGrid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "ACTION",
            Width = new DataGridLength(200),
            CellTemplate = BuildPurchaseActionsTemplate()
        });

        ApplyPurchaseGridLayout();
    }

    private void ResetRecordsGridLayout()
    {
        RecordsGrid.LoadingRow -= PurchaseReturnsGrid_OnLoadingRow;
        RecordsGrid.LoadingRow -= SalesReturnsGrid_OnLoadingRow;
        RecordsGrid.LoadingRow -= LoadFormsGrid_OnLoadingRow;
        RecordsGrid.RowStyle = null;
        RecordsGrid.CellStyle = null;
        RecordsGrid.RowHeight = double.NaN;
        RecordsGrid.ColumnHeaderHeight = double.NaN;
    }

    private void ApplyPurchaseGridLayout()
    {
        RecordsGrid.HorizontalAlignment = HorizontalAlignment.Stretch;
        RecordsGrid.ColumnHeaderHeight = 36;
        RecordsGrid.RowHeight = 44;

        var rowStyle = new Style(typeof(DataGridRow))
        {
            BasedOn = TryFindResource(typeof(DataGridRow)) as Style
        };
        rowStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        RecordsGrid.RowStyle = rowStyle;

        var cellStyle = new Style(typeof(DataGridCell))
        {
            BasedOn = TryFindResource(typeof(DataGridCell)) as Style
        };
        cellStyle.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
        cellStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Stretch));
        cellStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 4, 10, 4)));
        RecordsGrid.CellStyle = cellStyle;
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
        AddStatusTrigger("Returned", "#DBEAFE", "#93C5FD", "#1D4ED8");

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
        text.SetBinding(TextBlock.TextProperty, new Binding("[outstandingBalance]")
        {
            Converter = CurrencyDisplayValueConverter,
            FallbackValue = "0.00"
        });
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
        var returnedTrigger = new DataTrigger
        {
            Binding = new Binding("[paymentStatus]"),
            Value = "Returned"
        };
        returnedTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(29, 78, 216))));
        textStyle.Triggers.Add(returnedTrigger);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        return new DataTemplate { VisualTree = text };
    }

    private static DataTemplate BuildOnHoldSupervisionAmountTemplate(VerticalAlignment verticalAlignment = VerticalAlignment.Center)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("[onHoldSupervisionAmount]"));
        text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        text.SetValue(TextBlock.VerticalAlignmentProperty, verticalAlignment);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(180, 83, 9)));

        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(180, 83, 9))));
        var hasAmountTrigger = new DataTrigger
        {
            Binding = new Binding("[onHoldSupervisionAmount]"),
            Value = string.Empty
        };
        hasAmountTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brushes.Transparent));
        textStyle.Triggers.Add(hasAmountTrigger);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        return new DataTemplate { VisualTree = text };
    }

    private static DataTemplate BuildSalesBalanceTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding("[outstandingBalance]")
        {
            Converter = CurrencyDisplayValueConverter,
            FallbackValue = "0.00"
        });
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
        var returnedTrigger = new DataTrigger
        {
            Binding = new Binding("[paymentStatus]"),
            Value = "Returned"
        };
        returnedTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(29, 78, 216))));
        textStyle.Triggers.Add(returnedTrigger);
        text.SetValue(TextBlock.StyleProperty, textStyle);
        return new DataTemplate { VisualTree = text };
    }

    private static DataTemplate BuildPurchaseNumberTemplate()
    {
        var root = new FrameworkElementFactory(typeof(StackPanel));
        root.SetValue(StackPanel.OrientationProperty, Orientation.Vertical);
        root.SetValue(StackPanel.VerticalAlignmentProperty, VerticalAlignment.Center);

        var returnBadge = new FrameworkElementFactory(typeof(Border));
        returnBadge.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(254, 226, 226)));
        returnBadge.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(248, 113, 113)));
        returnBadge.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        returnBadge.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        returnBadge.SetValue(Border.PaddingProperty, new Thickness(3, 0, 3, 0));
        returnBadge.SetValue(Border.MarginProperty, new Thickness(0, 0, 0, 2));
        returnBadge.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        returnBadge.SetValue(Border.ToolTipProperty, "Purchase return recorded");
        returnBadge.SetBinding(
            Border.VisibilityProperty,
            new Binding(".")
            {
                Converter = PurchaseReturnBadgeVisibilityConverter
            });

        var returnBadgeText = new FrameworkElementFactory(typeof(TextBlock));
        returnBadgeText.SetValue(TextBlock.TextProperty, "R");
        returnBadgeText.SetValue(TextBlock.FontSizeProperty, 10.0);
        returnBadgeText.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        returnBadgeText.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(185, 28, 28)));
        returnBadgeText.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        returnBadge.AppendChild(returnBadgeText);

        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.SetValue(StackPanel.VerticalAlignmentProperty, VerticalAlignment.Center);

        var purchaseNoText = new FrameworkElementFactory(typeof(TextBlock));
        purchaseNoText.SetBinding(TextBlock.TextProperty, new Binding("[purchaseNo]"));
        purchaseNoText.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(67, 56, 202)));
        purchaseNoText.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        purchaseNoText.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);

        var poText = new FrameworkElementFactory(typeof(TextBlock));
        poText.SetBinding(TextBlock.TextProperty, new Binding("[purchaseOrderNo]"));
        poText.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(100, 116, 139)));
        poText.SetValue(TextBlock.FontSizeProperty, 11.0);
        poText.SetValue(TextBlock.MarginProperty, new Thickness(8, 0, 0, 0));
        poText.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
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

        row.AppendChild(purchaseNoText);
        row.AppendChild(poText);
        root.AppendChild(returnBadge);
        root.AppendChild(row);
        return new DataTemplate { VisualTree = root };
    }

    private static DataTemplate BuildSalesNumberTemplate()
    {
        var root = new FrameworkElementFactory(typeof(StackPanel));
        root.SetValue(StackPanel.OrientationProperty, Orientation.Vertical);
        root.SetValue(StackPanel.VerticalAlignmentProperty, VerticalAlignment.Center);

        var returnBadge = new FrameworkElementFactory(typeof(Border));
        returnBadge.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(254, 226, 226)));
        returnBadge.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(248, 113, 113)));
        returnBadge.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        returnBadge.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
        returnBadge.SetValue(Border.PaddingProperty, new Thickness(3, 0, 3, 0));
        returnBadge.SetValue(Border.MarginProperty, new Thickness(0, 0, 0, 2));
        returnBadge.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        returnBadge.SetValue(Border.ToolTipProperty, "Sales return recorded");
        returnBadge.SetBinding(
            Border.VisibilityProperty,
            new Binding(".")
            {
                Converter = SalesReturnBadgeVisibilityConverter
            });

        var returnBadgeText = new FrameworkElementFactory(typeof(TextBlock));
        returnBadgeText.SetValue(TextBlock.TextProperty, "R");
        returnBadgeText.SetValue(TextBlock.FontSizeProperty, 10.0);
        returnBadgeText.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
        returnBadgeText.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(185, 28, 28)));
        returnBadgeText.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        returnBadge.AppendChild(returnBadgeText);

        var invoiceNoText = new FrameworkElementFactory(typeof(TextBlock));
        invoiceNoText.SetBinding(TextBlock.TextProperty, new Binding("[invoiceNo]"));
        invoiceNoText.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(67, 56, 202)));
        invoiceNoText.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        invoiceNoText.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);

        root.AppendChild(returnBadge);
        root.AppendChild(invoiceNoText);
        return new DataTemplate { VisualTree = root };
    }

    private static Style CreateRightAlignedTextStyle()
    {
        var elementStyle = new Style(typeof(TextBlock));
        elementStyle.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
        elementStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
        elementStyle.Setters.Add(new Setter(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Stretch));
        return elementStyle;
    }

    private DataGridTextColumn CreateContactTextColumn(
        string fieldKey,
        string header,
        DataGridLength width,
        TextAlignment textAlignment,
        FontWeight fontWeight,
        Brush? foreground = null,
        VerticalAlignment verticalAlignment = VerticalAlignment.Center)
    {
        var elementStyle = new Style(typeof(TextBlock));
        elementStyle.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, verticalAlignment));
        elementStyle.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, textAlignment));
        elementStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, fontWeight));
        elementStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.None));
        if (foreground is not null)
        {
            elementStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, foreground));
        }

        AddSelectedCellWhiteForegroundTrigger(elementStyle);

        return new DataGridTextColumn
        {
            Header = header,
            Width = width,
            Binding = new Binding($"[{fieldKey}]"),
            SortMemberPath = fieldKey,
            IsReadOnly = true,
            ElementStyle = elementStyle
        };
    }

    private static DataTemplate BuildContactNameTemplate(string fieldKey)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{fieldKey}]"));
        text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.None);

        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(37, 99, 235))));
        style.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
        AddSelectedCellWhiteForegroundTrigger(style);
        text.SetValue(FrameworkElement.StyleProperty, style);

        return new DataTemplate { VisualTree = text };
    }

    private static DataTemplate BuildContactAmountTemplate(
        string fieldKey,
        Brush baseBrush,
        bool dynamicBalanceColor = false,
        VerticalAlignment verticalAlignment = VerticalAlignment.Center)
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding($"[{fieldKey}]"));
        text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
        text.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        text.SetValue(TextBlock.VerticalAlignmentProperty, verticalAlignment);
        text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.None);

        var style = new Style(typeof(TextBlock));
        if (dynamicBalanceColor)
        {
            style.Setters.Add(new Setter(
                TextBlock.ForegroundProperty,
                new Binding($"[{fieldKey}]") { Converter = ClosingBalanceBrushConverter }));
        }
        else
        {
            style.Setters.Add(new Setter(TextBlock.ForegroundProperty, baseBrush));
        }

        AddSelectedCellWhiteForegroundTrigger(style);
        text.SetValue(FrameworkElement.StyleProperty, style);

        return new DataTemplate { VisualTree = text };
    }

    private static void AddSelectedCellWhiteForegroundTrigger(Style textBlockStyle)
    {
        var selectedTrigger = new DataTrigger
        {
            Binding = new Binding
            {
                Path = new PropertyPath(DataGridCell.IsSelectedProperty),
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(DataGridCell), 1)
            },
            Value = true
        };
        selectedTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brushes.White));
        textBlockStyle.Triggers.Add(selectedTrigger);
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

        var edit = GridActionButtonFactory.CreateEditButton(new RoutedEventHandler(RowEditButton_OnClick));

        var deleteStyle = new Style(typeof(Button));
        deleteStyle.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible));
        var hideDeleteTrigger = new DataTrigger
        {
            Binding = new Binding(".") { Converter = new ProtectedSuperAdminConverter() },
            Value = true
        };
        hideDeleteTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        deleteStyle.Triggers.Add(hideDeleteTrigger);
        var delete = GridActionButtonFactory.CreateDeleteButton(new RoutedEventHandler(RowDeleteButton_OnClick), deleteStyle);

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
            panel.AppendChild(GridActionButtonFactory.CreateViewButton(new RoutedEventHandler(RowViewButton_OnClick)));
            panel.AppendChild(GridActionButtonFactory.CreateEditButton(new RoutedEventHandler(RowEditButton_OnClick)));
            return new DataTemplate { VisualTree = panel };
        }

        panel.AppendChild(GridActionButtonFactory.CreateEditButton(new RoutedEventHandler(RowEditButton_OnClick)));
        panel.AppendChild(GridActionButtonFactory.CreateDeleteButton(new RoutedEventHandler(RowDeleteButton_OnClick)));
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

        var postedHideStyle = new Style(typeof(Button));
        postedHideStyle.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Visible));
        AddPostedDocumentHideTrigger(postedHideStyle);

        panel.AppendChild(GridActionButtonFactory.CreateViewButton(new RoutedEventHandler(RowViewButton_OnClick)));
        panel.AppendChild(GridActionButtonFactory.CreateDeleteButton(
            new RoutedEventHandler(RowDeleteButton_OnClick),
            postedHideStyle));

        if (_isLoadFormFeatureEnabled)
        {
            AppendDeliveryStatusButton(panel, RowUpdateDeliveryButton_OnClick);
        }

        AppendPaymentActionButtons(panel, RowRecordPaymentButton_OnClick, RowApprovePaymentButton_OnClick, RowRejectPaymentButton_OnClick);
        return new DataTemplate { VisualTree = panel };

        static void AddPostedDocumentHideTrigger(Style style)
        {
            var trigger = new DataTrigger
            {
                Binding = new Binding("[postingStatus]"),
                Value = "Posted"
            };
            trigger.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
            style.Triggers.Add(trigger);
        }
    }

    private DataTemplate BuildPurchaseActionsTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        panel.SetValue(StackPanel.MarginProperty, new Thickness(2, 0, 2, 0));
        panel.SetValue(StackPanel.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        panel.SetValue(StackPanel.VerticalAlignmentProperty, VerticalAlignment.Center);

        var postedHideStyle = new Style(typeof(Button));
        postedHideStyle.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Visible));
        AddPostedDocumentHideTrigger(postedHideStyle);

        panel.AppendChild(GridActionButtonFactory.CreateViewButton(new RoutedEventHandler(RowViewButton_OnClick)));
        panel.AppendChild(GridActionButtonFactory.CreateEditButton(
            new RoutedEventHandler(RowEditButton_OnClick),
            postedHideStyle));
        panel.AppendChild(GridActionButtonFactory.CreateDeleteButton(
            new RoutedEventHandler(RowDeleteButton_OnClick),
            postedHideStyle));

        AppendPaymentActionButtons(panel, RowRecordPurchasePaymentButton_OnClick, RowApprovePaymentButton_OnClick, RowRejectPaymentButton_OnClick);
        return new DataTemplate { VisualTree = panel };

        static void AddPostedDocumentHideTrigger(Style style)
        {
            var trigger = new DataTrigger
            {
                Binding = new Binding("[postingStatus]"),
                Value = "Posted"
            };
            trigger.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
            style.Triggers.Add(trigger);
        }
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
        var returnedTrigger = new DataTrigger
        {
            Binding = new Binding("[paymentStatus]"),
            Value = "Returned"
        };
        returnedTrigger.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
        paymentStyle.Triggers.Add(returnedTrigger);
        payment.SetValue(Button.StyleProperty, paymentStyle);

        panel.AppendChild(approve);
        panel.AppendChild(reject);
        panel.AppendChild(payment);
    }

    private void RowViewPurchaseReturnsButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        var purchaseNo = ReadRowText(rowView.Row, "purchaseNo");
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            return;
        }

        var returnsSchema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        var returnsTable = _recordStore.Load(returnsSchema);
        var matching = returnsTable.Rows.Cast<DataRow>()
            .Where(row =>
                ReadRowText(row, "referenceBill").Equals(purchaseNo, StringComparison.OrdinalIgnoreCase) &&
                !ReadRowText(row, "status").Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            .Select(row => $"{ReadRowText(row, "returnNo")} · {ReadRowText(row, "returnAmount")} ({ReadRowText(row, "status")})")
            .ToList();

        if (matching.Count == 0)
        {
            MessageBox.Show(this, $"No purchase returns found for {purchaseNo}.", "Purchase Returns", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        MessageBox.Show(
            this,
            $"Purchase returns for {purchaseNo}:{Environment.NewLine}{Environment.NewLine}{string.Join(Environment.NewLine, matching)}",
            "Purchase Returns",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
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

        if (_selectedSchema is not null && IsFiscalYearModule(_selectedSchema.Id))
        {
            OpenFiscalYearWizard(rowView, isViewMode: true);
            return;
        }

        if (_selectedSchema is not null && IsTaxScheduleModule(_selectedSchema.Id))
        {
            OpenTaxScheduleWizard(rowView, isViewMode: true);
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

        if (_selectedSchema is not null && IsPurchaseOrderModule(_selectedSchema.Id))
        {
            ViewPurchaseOrderRow(rowView);
            return;
        }

        if (_selectedSchema is not null && IsSalesReturnModule(_selectedSchema.Id))
        {
            ViewSalesReturnRow(rowView);
            return;
        }

        if (_selectedSchema is not null && IsLoadFormModule(_selectedSchema.Id))
        {
            ViewLoadFormRow(rowView);
            return;
        }

        if (_selectedSchema is not null && IsStockAdjustmentModule(_selectedSchema.Id))
        {
            ViewStockAdjustmentRow(rowView);
            return;
        }

        if (_selectedSchema is not null && IsStockTransferModule(_selectedSchema.Id))
        {
            ViewStockTransferRow(rowView);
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

    private void RowChartLedgerButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        if (_selectedSchema is null || !IsChartOfAccountsModule(_selectedSchema.Id))
        {
            return;
        }

        OpenChartOfAccountLedger(rowView);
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
            ShowAsModelessDialog(window);

            if (_selectedTable is not null && SyncContactBalances(_selectedTable))
            {
                PersistSelectedModule();
            }

            RecordsGrid.Items.Refresh();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Contact Ledger", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenChartOfAccountLedger(DataRowView selectedRow)
    {
        var accountName = ReadRowText(selectedRow.Row, "accountName");
        if (string.IsNullOrWhiteSpace(accountName))
        {
            MessageBox.Show(this, "Account name is required to view ledger.", "Chart Ledger", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (ReadRowText(selectedRow.Row, "accountClass").Contains("Header", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(
                this,
                $"Header accounts such as '{accountName}' do not have a transaction ledger. Open a detail account instead.",
                "Chart Ledger",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var openingBalance = ReadDecimal(selectedRow.Row, "openingBalance", 0m);
        var ledger = _chartAccountLedgerService.Build(accountName, openingBalance);
        var rows = ledger.Lines.Select(line => new ReportTableRow
        {
            Col2 = line.DateDisplay,
            Col3 = line.Type,
            Col4 = line.Counterparty,
            Col5 = line.Description,
            Col6 = line.Debit.ToString("0.00", CultureInfo.InvariantCulture),
            Col7 = line.Credit.ToString("0.00", CultureInfo.InvariantCulture),
            Col8 = line.RunningBalance.ToString("0.00", CultureInfo.InvariantCulture)
        }).ToList();

        var ledgerRows = ReportDataHelper.Renumber(rows);
        var counterpartyHeader = ledger.UsesPaymentAccounts ? "Payment Account" : "Counter Account";
        var columns = new List<ReportColumnDefinition>
        {
            new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col2), Width = 140 },
            new() { Header = "Type", BindingPath = nameof(ReportTableRow.Col3), Width = 110 },
            new() { Header = counterpartyHeader, BindingPath = nameof(ReportTableRow.Col4), Width = 180 },
            new() { Header = "Description", BindingPath = nameof(ReportTableRow.Col5), IsStarWidth = true },
            new() { Header = "Debit", BindingPath = nameof(ReportTableRow.Col6), Width = 120 },
            new() { Header = "Credit", BindingPath = nameof(ReportTableRow.Col7), Width = 120 },
            new() { Header = "Balance", BindingPath = nameof(ReportTableRow.Col8), Width = 120 }
        };

        var window = new LedgerWindow("GL Account", accountName, ledgerRows, columns) { Owner = this };
        ShowAsModelessDialog(window);
    }

    private void RowReceiveOpeningPaymentButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not DataRowView rowView)
        {
            return;
        }

        if (_selectedSchema is null || !_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        TryReceiveContactOpeningPayment(rowView.Row);
    }

    private void TryReceiveContactOpeningPayment(DataRow contactRow)
    {
        var contactValues = _selectedSchema!.Fields.ToDictionary(
            field => field.Key,
            field => contactRow[field.Key]?.ToString() ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);

        var documentKey = ContactOpeningBalanceService.ResolveDocumentKey(contactRow);
        var contactType = ReadRowText(contactRow, "contactType");
        var isSupplier = ContactOpeningBalanceService.IsSupplierContact(contactType) &&
                         !ContactOpeningBalanceService.IsCustomerContact(contactType);
        var partyLabel = isSupplier ? "supplier" : "customer";

        if (!_contactOpeningBalanceService.CanRecordOpeningPayment(contactValues))
        {
            if (_contactOpeningBalanceService.GetLatestPending(documentKey) is not null)
            {
                MessageBox.Show(
                    this,
                    $"This {partyLabel} already has a pending opening balance payment awaiting approval in Payment Supervision.",
                    "Opening Balance Payment",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            MessageBox.Show(
                this,
                $"This {partyLabel} has no outstanding opening balance to settle right now.",
                "Opening Balance Payment",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var openingBalance = ContactOpeningBalanceService.GetReceivableOpening(contactValues);
        var alreadyPaid = _contactOpeningBalanceService.SumApprovedOpeningPayments(documentKey);
        var outstanding = Math.Max(openingBalance - alreadyPaid, 0);

        var paymentWindow = new RecordContactOpeningPaymentWindow(
            contactRow,
            openingBalance,
            alreadyPaid,
            outstanding,
            isSupplier)
        {
            Owner = this
        };

        if (ShowAsModelessDialog(paymentWindow) != true)
        {
            return;
        }

        try
        {
            var partyName = ReadRowText(contactRow, "contactName", ReadRowText(contactRow, "businessName"));
            var payment = _paymentRecordingService.RecordPendingContactOpeningPayment(
                documentKey,
                partyName,
                contactRow,
                paymentWindow.PaymentAmount,
                paymentWindow.PaymentDate,
                paymentWindow.PaymentMethod,
                paymentWindow.PaymentAccount,
                paymentWindow.ReferenceNo,
                paymentWindow.Notes,
                paymentWindow.IsChequePayment ? paymentWindow.ChequeNumber : null,
                paymentWindow.IsChequePayment ? paymentWindow.ChequeBankName : null,
                paymentWindow.IsChequePayment ? paymentWindow.ChequeExpectedCreditDate : null,
                isSupplier ? "Supplier" : "Customer");

            if (AppSession.BypassPaymentSupervision)
            {
                var approval = new PaymentApprovalResult
                {
                    Approved = true,
                    CreditDate = paymentWindow.PaymentDate,
                    ApprovalNotes = ResolveAutoApprovalNote(),
                    Wht = 0m,
                    AdvanceTax = 0m,
                    BankCharges = 0m,
                    OtherDeduction = 0m
                };

                var status = ApproveContactOpeningPayment(
                    contactRow,
                    payment,
                    approval,
                    _selectedSchema!);
                SyncContactOpeningPaymentFlags(_selectedTable!);
                PersistSelectedModule();
                RefreshPaymentAccountBalances();
                RefreshContactBalances();
                RecordsGrid.Items.Refresh();
                StatusText.Text = status;
                return;
            }

            PersistSelectedModule();
            RefreshContactBalances();
            RecordsGrid.Items.Refresh();
            StatusText.Text = $"Opening balance payment {payment.PaymentId} submitted for approval for {partyName}.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Receive Payment", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        ShowAsModelessDialog(viewWindow);
    }

    private void OpenStockMovementLedger(DataRowView selectedRow)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        try
        {
            var rowLocation = ReadRowText(selectedRow.Row, "location");
            var location = _locationLookup.CanonicalizeLocation(rowLocation);
            if (string.IsNullOrWhiteSpace(location))
            {
                location = "All Warehouses";
            }

            var request = new StockMovementLedgerRequest
            {
                Sku = ReadRowText(selectedRow.Row, "sku"),
                ProductName = ReadRowText(selectedRow.Row, "productName"),
                Location = location,
                FromDate = new DateTime(2020, 1, 1),
                ToDate = DateTime.Today
            };

            var ledger = _productStockMovementLedgerService.Build(request);
            var window = new ProductStockMovementLedgerWindow(
                ledger,
                _productStockMovementLedgerService,
                _locationLookup,
                request) { Owner = this };
            ShowAsModelessDialog(window);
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
        ShowAsModelessDialog(viewWindow);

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
        SyncContactBalances(_selectedTable);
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
        if (ShowAsModelessDialog(paymentWindow) != true)
        {
            return;
        }

        try
        {
            ApplyInvoicePayment(rowView.Row, paymentWindow);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message, "Record Payment", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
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

        if (ShowAsModelessDialog(paymentWindow) != true)
        {
            return;
        }

        try
        {
            ApplyPurchasePayment(rowView.Row, paymentWindow);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message, "Record Payment", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private static bool IsInvoiceFullyPaid(DataRow row)
    {
        var totalColumn = row.Table.Columns.Contains("purchaseNo") &&
                          !row.Table.Columns.Contains("invoiceNo")
            ? "grandTotal"
            : "invoiceTotal";
        return InvoiceReturnBalanceService.IsInvoicePaymentClosed(row, totalColumn);
    }

    private void TryApplyInlineDocumentPayment(ModuleSchema schema, DataRow row, IReadOnlyDictionary<string, string?> values)
    {
        if (!IsSalesModule(schema.Id) &&
            !IsSalesInvoiceModule(schema.Id) &&
            !IsPurchaseModule(schema.Id))
        {
            return;
        }

        var addPayment = ReadDocumentField(values, row, "addPayment")
            .Equals("true", StringComparison.OrdinalIgnoreCase);
        if (!addPayment)
        {
            return;
        }

        var paymentAmount = ParseDecimalValue(ReadDocumentField(values, row, "paymentAmount", "0"));
        if (paymentAmount <= 0m)
        {
            return;
        }

        var isPurchase = IsPurchaseModule(schema.Id);
        var documentType = isPurchase
            ? DocumentPaymentStore.PurchaseDocumentType
            : DocumentPaymentStore.SaleDocumentType;
        var documentNoColumn = isPurchase ? "purchaseNo" : "invoiceNo";
        var partyColumn = isPurchase ? "supplier" : "customer";
        var totalColumn = isPurchase ? "grandTotal" : "invoiceTotal";
        var documentNo = ReadRowText(row, documentNoColumn);
        if (string.IsNullOrWhiteSpace(documentNo))
        {
            return;
        }

        if (_documentPaymentStore.SumApprovedAmount(documentType, documentNo) > 0m ||
            _documentPaymentStore.GetLatestPending(documentType, documentNo) is not null)
        {
            return;
        }

        var paymentMethod = ReadDocumentField(values, row, "paymentMethod", "Cash");
        var paymentAccount = PaymentAccountLookupService.ExtractAccountName(
            ReadDocumentField(values, row, "paymentAccount"));
        if (PaymentAccountLookupService.IsPlaceholderAccount(paymentAccount))
        {
            paymentAccount = string.Empty;
        }

        var referenceNo = ReadDocumentField(values, row, "paymentReferenceNo", documentNo);
        var documentDateColumn = isPurchase ? "purchaseDate" : "invoiceDate";
        var paymentDate = TransactionDateTimeHelper.TryParseNullable(ReadDocumentField(values, row, "paymentDate"))
            ?? TransactionDateTimeHelper.TryParseNullable(ReadDocumentField(values, row, documentDateColumn))
            ?? DateTime.Today;
        var chequeNumber = DocumentPaymentStore.IsChequeMethod(paymentMethod) ? referenceNo : null;

        DocumentPaymentRecord payment;
        try
        {
            payment = _paymentRecordingService.RecordPendingPayment(
                documentType,
                row,
                documentNoColumn,
                partyColumn,
                totalColumn,
                paymentAmount,
                paymentDate,
                paymentMethod,
                paymentAccount,
                referenceNo,
                "Recorded with document creation",
                chequeNumber: chequeNumber,
                chequeBankName: null,
                chequeExpectedCreditDate: null);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message, "Payment", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        UpdatePendingPaymentFlags(row, payment);
    }

    /// <summary>
    /// Super Admin cash sales/purchases record a pending payment before auto-post, which defers
    /// stock posting. Finalize immediately: post the document (stock + party balance), then approve payment.
    /// </summary>
    private AutoPostResult TryAutoFinalizePendingPaymentAfterSave(
        ModuleSchema schema,
        DataTable table,
        DataRow row,
        AutoPostResult currentResult)
    {
        var isPurchase = IsPurchaseModule(schema.Id);

        // Purchase payments are applied immediately for every user (no supervision).
        // Sale payments auto-finalize for users who bypass supervision (super users or
        // users whose Payment Supervision option is disabled).
        if (!isPurchase && !AppSession.BypassPaymentSupervision)
        {
            return currentResult;
        }

        if (!IsSalesModule(schema.Id) &&
            !IsSalesInvoiceModule(schema.Id) &&
            !isPurchase)
        {
            return currentResult;
        }

        var (documentType, documentNo, totalColumn) = ResolvePaymentDocumentContext(row);
        if (string.IsNullOrWhiteSpace(documentNo))
        {
            return currentResult;
        }

        var pending = _documentPaymentStore.GetLatestPending(documentType, documentNo);
        if (pending is null)
        {
            return currentResult;
        }

        if (!TryPostDocumentOnPaymentApproval(
                schema,
                table,
                row,
                out var postSummary,
                out var postError))
        {
            return new AutoPostResult(
                Posted: false,
                Summary: string.Empty,
                ErrorMessage: postError ?? "Could not post document before approving payment.");
        }

        var approval = new PaymentApprovalResult
        {
            Approved = true,
            CreditDate = pending.PaymentDate,
            ApprovalNotes = isPurchase
                ? "Auto-approved at entry."
                : ResolveAutoApprovalNote(),
            Wht = 0m,
            AdvanceTax = 0m,
            BankCharges = 0m,
            OtherDeduction = 0m
        };

        if (documentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            ApproveSalePayment(row, pending, approval, totalColumn, schema);
        }
        else
        {
            ApprovePurchasePayment(row, pending, approval, totalColumn, schema);
            ErpWorkflowService.MarkPurchaseReceived(row);
            SyncPurchaseOrderFromPurchaseRow(row);
        }

        UpdatePendingPaymentFlags(row, null);
        EnsurePurchaseStockReceiptsRepaired();
        EnsureStockLevelsReconciled(force: true);
        RefreshLiveProductStockAfterInventoryChange();

        var summary = string.IsNullOrWhiteSpace(postSummary)
            ? "Posted and payment approved."
            : postSummary;
        return new AutoPostResult(Posted: true, Summary: summary, ErrorMessage: null);
    }

    private static string ResolveAutoApprovalNote() =>
        AppSession.IsSuperUser
            ? "Auto-approved at entry by Super Admin."
            : "Auto-approved at entry (payment supervision disabled for user).";

    private static string ReadDocumentField(
        IReadOnlyDictionary<string, string?> values,
        DataRow row,
        string key,
        string fallback = "")
    {
        if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
        {
            return value.Trim();
        }

        return ReadRowText(row, key, fallback);
    }

    private static decimal ParseDecimalValue(string? text)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }

    private void ApplyInvoicePayment(DataRow invoiceRow, RecordPaymentWindow paymentWindow)
    {
        var invoiceNo = ReadRowText(invoiceRow, "invoiceNo");
        using (SuspendDataChangeReload())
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

            invoiceRow = FindInvoiceRow(invoiceNo) ?? invoiceRow;

            if (AppSession.BypassPaymentSupervision)
            {
                var approval = new PaymentApprovalResult
                {
                    Approved = true,
                    CreditDate = paymentWindow.PaymentDate,
                    ApprovalNotes = ResolveAutoApprovalNote(),
                    Wht = 0m,
                    AdvanceTax = 0m,
                    BankCharges = 0m,
                    OtherDeduction = 0m
                };

                var invoiceSchema = _selectedSchema ?? _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
                if (!TryPostDocumentOnPaymentApproval(
                        invoiceSchema,
                        _selectedTable!,
                        invoiceRow,
                        out var postSummary,
                        out var postError))
                {
                    MessageBox.Show(
                        this,
                        $"Payment was recorded but the invoice could not be posted:{Environment.NewLine}{postError}",
                        "Payment",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    UpdatePendingPaymentFlags(invoiceRow, payment);
                    PersistSelectedModule();
                    return;
                }

                var status = ApproveSalePayment(invoiceRow, payment, approval, "invoiceTotal", invoiceSchema);
                UpdatePendingPaymentFlags(invoiceRow, null);
                PersistSelectedModule();
                RefreshPaymentAccountBalances();
                RefreshContactBalances();
                RefreshRecordsGridBindings();
                ApplyCurrentFilter();
                EnsureStockLevelsReconciled(force: true);
                RefreshLiveProductStockAfterInventoryChange();
                StatusText.Text = string.IsNullOrWhiteSpace(postSummary)
                    ? status
                    : $"{status} {postSummary}";
                return;
            }

            UpdatePendingPaymentFlags(invoiceRow, payment);
            PersistSelectedModule();
            RefreshPaymentAccountBalances();
            RefreshContactBalances();
            RefreshRecordsGridBindings();
            ApplyCurrentFilter();
            StatusText.Text = $"Payment {payment.PaymentId} submitted for approval against invoice {payment.DocumentNo}.";
        }
    }

    private void ApplyPurchasePayment(DataRow purchaseRow, RecordPaymentWindow paymentWindow)
    {
        var purchaseNo = ReadRowText(purchaseRow, "purchaseNo");
        using (SuspendDataChangeReload())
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

            purchaseRow = FindPurchaseRow(purchaseNo) ?? purchaseRow;

            // Purchase payments are applied immediately for every user (no supervision).
            var approval = new PaymentApprovalResult
            {
                Approved = true,
                CreditDate = paymentWindow.PaymentDate,
                ApprovalNotes = "Auto-approved at entry.",
                Wht = 0m,
                AdvanceTax = 0m,
                BankCharges = 0m,
                OtherDeduction = 0m
            };

            var purchaseSchema = _selectedSchema ?? _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
            if (!TryPostDocumentOnPaymentApproval(
                    purchaseSchema,
                    _selectedTable!,
                    purchaseRow,
                    out var postSummary,
                    out var postError))
            {
                MessageBox.Show(
                    this,
                    $"Payment was recorded but the purchase could not be posted:{Environment.NewLine}{postError}",
                    "Payment",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                UpdatePendingPaymentFlags(purchaseRow, payment);
                PersistSelectedModule();
                return;
            }

            var status = ApprovePurchasePayment(purchaseRow, payment, approval, "grandTotal", purchaseSchema);
            ErpWorkflowService.MarkPurchaseReceived(purchaseRow);
            SyncPurchaseOrderFromPurchaseRow(purchaseRow);
            purchaseRow = FindPurchaseRow(purchaseNo) ?? purchaseRow;
            UpdatePendingPaymentFlags(purchaseRow, null);
            PersistSelectedModule();
            RefreshPaymentAccountBalances();
            RefreshContactBalances();
            RefreshRecordsGridBindings();
            ApplyCurrentFilter();
            EnsurePurchaseStockReceiptsRepaired();
            EnsureStockLevelsReconciled(force: true);
            RefreshLiveProductStockAfterInventoryChange();
            StatusText.Text = string.IsNullOrWhiteSpace(postSummary)
                ? status
                : $"{status} {postSummary}";
        }
    }

    private DataRow? FindInvoiceRow(string invoiceNo)
    {
        if (_selectedTable is null || string.IsNullOrWhiteSpace(invoiceNo))
        {
            return null;
        }

        return _selectedTable.Rows.Cast<DataRow>()
            .FirstOrDefault(row =>
                row.Table.Columns.Contains("invoiceNo") &&
                ReadRowText(row, "invoiceNo").Equals(invoiceNo, StringComparison.OrdinalIgnoreCase));
    }

    private DataRow? FindPurchaseRow(string purchaseNo)
    {
        if (_selectedTable is null || string.IsNullOrWhiteSpace(purchaseNo))
        {
            return null;
        }

        return _selectedTable.Rows.Cast<DataRow>()
            .FirstOrDefault(row =>
                row.Table.Columns.Contains("purchaseNo") &&
                ReadRowText(row, "purchaseNo").Equals(purchaseNo, StringComparison.OrdinalIgnoreCase));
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
        if (ShowAsModelessDialog(approvalWindow) != true || approvalWindow.Result is null)
        {
            return;
        }

        if (!TryFinalizePaymentApproval(pending, approvalWindow.Result, out var statusMessage))
        {
            MessageBox.Show(this, statusMessage, "Approve Payment", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        StatusText.Text = statusMessage;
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

        if (!TryFinalizePaymentRejection(pending, out var statusMessage))
        {
            MessageBox.Show(this, statusMessage, "Reject Payment", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        StatusText.Text = statusMessage;
    }

    private void InitializePaymentSupervisionPanel()
    {
        PaymentSupervisionPanel.Initialize(_paymentSupervisionService);
        PaymentSupervisionPanel.ViewPaymentRequested += PaymentSupervisionPanel_OnViewPaymentRequested;
        PaymentSupervisionPanel.ApprovePaymentRequested += PaymentSupervisionPanel_OnApprovePaymentRequested;
        PaymentSupervisionPanel.RejectPaymentRequested += PaymentSupervisionPanel_OnRejectPaymentRequested;
    }

    private void PaymentSupervisionPanel_OnViewPaymentRequested(object? sender, PaymentQueueRow row) =>
        ShowPaymentSupervisionDetail(row.Payment);

    private void PaymentSupervisionPanel_OnApprovePaymentRequested(object? sender, PaymentQueueRow row) =>
        ProcessSupervisionApprove(row.Payment);

    private void PaymentSupervisionPanel_OnRejectPaymentRequested(object? sender, PaymentQueueRow row) =>
        ProcessSupervisionReject(row.Payment);

    private void ShowPaymentSupervisionDetail(DocumentPaymentRecord payment)
    {
        var context = _paymentSupervisionService.BuildDetailContext(payment);
        var detailWindow = new PaymentSupervisionDetailWindow(context) { Owner = this };
        detailWindow.ViewDocumentRequested += (_, _) => ViewDocumentForPayment(payment);
        if (ShowAsModelessDialog(detailWindow) == true)
        {
            if (detailWindow.ApproveRequested)
            {
                ProcessSupervisionApprove(payment);
            }
            else if (detailWindow.RejectRequested)
            {
                ProcessSupervisionReject(payment);
            }
        }
        else
        {
            PaymentSupervisionPanel.RefreshQueue();
        }
    }

    private void ProcessSupervisionApprove(DocumentPaymentRecord payment)
    {
        if (!payment.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Only pending payments can be approved.", "Approve Payment", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var approvalWindow = new ApprovePaymentWindow(payment) { Owner = this };
        if (ShowAsModelessDialog(approvalWindow) != true || approvalWindow.Result is null)
        {
            return;
        }

        if (!TryFinalizePaymentApproval(payment, approvalWindow.Result, out var statusMessage))
        {
            MessageBox.Show(this, statusMessage, "Approve Payment", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        PaymentSupervisionPanel.RefreshQueue();
        StatusText.Text = statusMessage;
    }

    private void ProcessSupervisionReject(DocumentPaymentRecord payment)
    {
        if (!payment.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var confirm = MessageBox.Show(
            $"Reject payment {payment.PaymentId} for Rs. {payment.Amount:0.00}?",
            "Reject Payment",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        if (!TryFinalizePaymentRejection(payment, out var statusMessage))
        {
            MessageBox.Show(this, statusMessage, "Reject Payment", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        PaymentSupervisionPanel.RefreshQueue();
        StatusText.Text = statusMessage;
    }

    private bool TryFinalizePaymentApproval(
        DocumentPaymentRecord pending,
        PaymentApprovalResult approval,
        out string statusMessage)
    {
        if (pending.DocumentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            return TryFinalizeContactOpeningPaymentApproval(pending, approval, out statusMessage);
        }

        var document = _paymentSupervisionService.ResolveDocument(pending);
        if (document?.Row is null)
        {
            statusMessage = $"Could not find document {pending.DocumentNo} for payment approval.";
            return false;
        }

        if (!TryPostDocumentOnPaymentApproval(
                document.Schema,
                document.Table,
                document.Row,
                out var postSummary,
                out var postError))
        {
            statusMessage = $"Could not post document before approving payment: {postError}";
            return false;
        }

        if (pending.DocumentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            statusMessage = ApproveSalePayment(document.Row, pending, approval, document.TotalColumn, document.Schema);
        }
        else
        {
            statusMessage = ApprovePurchasePayment(document.Row, pending, approval, document.TotalColumn, document.Schema);
            ErpWorkflowService.MarkPurchaseReceived(document.Row);
            SyncPurchaseOrderFromPurchaseRow(document.Row);
        }

        if (!string.IsNullOrWhiteSpace(postSummary))
        {
            statusMessage += $" {postSummary}";
        }

        UpdatePendingPaymentFlags(document.Row, null);
        SaveDocumentModule(document.Schema, document.Table);
        RefreshSelectedModuleAfterDocumentPaymentChange(document.Schema);
        RefreshPaymentAccountBalances();
        RefreshContactBalances();
        return true;
    }

    private bool TryPostDocumentOnPaymentApproval(
        ModuleSchema schema,
        DataTable table,
        DataRow row,
        out string? postSummary,
        out string? errorMessage)
    {
        postSummary = null;
        errorMessage = null;

        if (ReadRowText(row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (IsSalesModule(schema.Id) || IsSalesInvoiceModule(schema.Id))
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
                    errorMessage = stockError;
                    return false;
                }
            }
        }

        try
        {
            var result = _workflowService.Post(schema, table, row);
            postSummary = result.Summary;
            EnsurePurchaseStockReceiptsRepaired();
            EnsureStockLevelsReconciled(force: true);
            RefreshLiveProductStockAfterInventoryChange();
            _generalLedgerLink.LinkSystem(_workflowService);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    private bool TryFinalizeContactOpeningPaymentApproval(
        DocumentPaymentRecord pending,
        PaymentApprovalResult approval,
        out string statusMessage)
    {
        var document = _paymentSupervisionService.ResolveDocument(pending);
        if (document?.Row is null)
        {
            statusMessage = $"Could not find customer {pending.DocumentNo} for payment approval.";
            return false;
        }

        var contactValues = document.Schema.Fields.ToDictionary(
            field => field.Key,
            field => ReadRowText(document.Row, field.Key),
            StringComparer.OrdinalIgnoreCase);
        var openingBalance = ContactOpeningBalanceService.GetReceivableOpening(contactValues);
        var approvedPaid = _contactOpeningBalanceService.SumApprovedOpeningPayments(pending.DocumentNo);
        var outstanding = Math.Max(openingBalance - approvedPaid, 0);
        if (pending.Amount > outstanding)
        {
            statusMessage = $"Payment amount ({pending.Amount:0.00}) exceeds outstanding opening balance ({outstanding:0.00}).";
            return false;
        }

        statusMessage = ApproveContactOpeningPayment(document.Row, pending, approval, document.Schema);
        SyncContactOpeningPaymentFlags(document.Table);
        _recordStore.Save(document.Schema, document.Table);
        RefreshSelectedModuleAfterContactPaymentChange(document.Schema);
        RefreshPaymentAccountBalances();
        RefreshContactBalances();
        return true;
    }

    private string ApproveContactOpeningPayment(
        DataRow contactRow,
        DocumentPaymentRecord pending,
        PaymentApprovalResult approval,
        ModuleSchema schema)
    {
        var customerName = ReadRowText(contactRow, "contactName", ReadRowText(contactRow, "businessName"));
        var statusMessage = $"Opening balance payment {pending.PaymentId} approved for {customerName}.";

        var voucherNo = _paymentRecordingService.ApproveContactOpeningPayment(
            pending,
            approval,
            contactRow,
            payment =>
            {
                try
                {
                    return _workflowService.RecordContactOpeningPayment(
                        pending.DocumentNo,
                        customerName,
                        payment.Amount,
                        TransactionDateTimeHelper.ResolveDocumentPaymentLedgerDate(payment, payment.PaymentDate),
                        payment.PaymentMethod,
                        payment.PaymentAccount,
                        paymentDetails: payment);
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

        if (_contactLedgerService.SyncStoredBalances(schema, contactRow.Table))
        {
            statusMessage += " Contact balance updated.";
        }

        return statusMessage;
    }

    private bool TryFinalizePaymentRejection(DocumentPaymentRecord pending, out string statusMessage)
    {
        if (pending.DocumentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            var contactDocument = _paymentSupervisionService.ResolveDocument(pending);
            if (contactDocument?.Row is null)
            {
                statusMessage = $"Could not find customer {pending.DocumentNo} for payment rejection.";
                return false;
            }

            _paymentRecordingService.RejectContactOpeningPayment(pending, contactDocument.Row);
            _recordStore.Save(contactDocument.Schema, contactDocument.Table);
            RefreshSelectedModuleAfterContactPaymentChange(contactDocument.Schema);
            RefreshContactBalances();
            statusMessage = $"Opening balance payment {pending.PaymentId} rejected.";
            return true;
        }

        var document = _paymentSupervisionService.ResolveDocument(pending);
        if (document?.Row is null)
        {
            statusMessage = $"Could not find document {pending.DocumentNo} for payment rejection.";
            return false;
        }

        _paymentRecordingService.RejectPayment(pending, document.Row);
        UpdatePendingPaymentFlags(document.Row, null);
        SaveDocumentModule(document.Schema, document.Table);
        RefreshSelectedModuleAfterDocumentPaymentChange(document.Schema);
        RefreshPaymentAccountBalances();
        RefreshContactBalances();
        statusMessage = $"Payment {pending.PaymentId} rejected.";
        return true;
    }

    private void RefreshSelectedModuleAfterDocumentPaymentChange(ModuleSchema documentSchema)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        if (!string.Equals(_selectedSchema.StorageFile, documentSchema.StorageFile, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!IsSalesInvoiceModule(_selectedSchema.Id) && !IsPurchaseModule(_selectedSchema.Id))
        {
            return;
        }

        _selectedTable = _recordStore.Load(_selectedSchema);
        _activeView = _selectedTable.DefaultView;
        SyncDocumentPaymentColumns(_selectedTable, _selectedSchema.Id);
        RecordsGrid.ItemsSource = _activeView;
        ApplyCurrentFilter();
        RecordsGrid.Items.Refresh();
    }

    private void RefreshSelectedModuleAfterContactPaymentChange(ModuleSchema documentSchema)
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        if (!_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!string.Equals(_selectedSchema.StorageFile, documentSchema.StorageFile, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _selectedTable = _recordStore.Load(_selectedSchema);
        _activeView = _selectedTable.DefaultView;
        RecordsGrid.ItemsSource = _activeView;
        ApplyCurrentFilter();
        RecordsGrid.Items.Refresh();
    }

    private void SaveDocumentModule(ModuleSchema schema, DataTable table)
    {
        try
        {
            if (IsPurchaseModule(schema.Id))
            {
                _recordStore.Save(schema, table);
                return;
            }

            _recordStore.Save(schema, table);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ViewDocumentForPayment(DocumentPaymentRecord payment)
    {
        var document = _paymentSupervisionService.ResolveDocument(payment);
        if (document?.Row is null)
        {
            MessageBox.Show(this, "Linked document could not be found.", "View Document", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var rowView = document.Table.DefaultView.Cast<DataRowView>()
            .FirstOrDefault(view => ReferenceEquals(view.Row, document.Row));
        if (rowView is null)
        {
            return;
        }

        if (payment.DocumentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            ViewSalesInvoiceRow(rowView, document.Schema);
        }
        else if (payment.DocumentType.Equals(DocumentPaymentStore.ContactOpeningDocumentType, StringComparison.OrdinalIgnoreCase))
        {
            var contactValues = document.Schema.Fields.ToDictionary(
                field => field.Key,
                field => document.Row[field.Key]?.ToString() ?? string.Empty);
            var viewWindow = new ContactViewWindow(contactValues, _contactLedgerService) { Owner = this };
            ShowAsModelessDialog(viewWindow);
        }
        else
        {
            ViewPurchaseRow(rowView, document.Schema);
        }
    }

    private string ApproveSalePayment(
        DataRow invoiceRow,
        DocumentPaymentRecord pending,
        PaymentApprovalResult approval,
        string totalColumn,
        ModuleSchema schema)
    {
        var statusMessage = $"Payment {pending.PaymentId} approved for invoice {pending.DocumentNo}.";
        var voucherNo = _paymentRecordingService.ApprovePayment(
            pending,
            approval,
            invoiceRow,
            totalColumn,
            payment =>
            {
                try
                {
                    return _workflowService.RecordSalePayment(
                        invoiceRow,
                        schema,
                        payment.Amount,
                        TransactionDateTimeHelper.ResolveDocumentPaymentLedgerDate(
                            payment,
                            TransactionDateTimeHelper.TryParseNullable(ReadRowText(invoiceRow, "invoiceDate")) ?? DateTime.Now),
                        payment.PaymentMethod,
                        payment.PaymentAccount,
                        paymentDetails: payment);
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

        var customer = ReadRowText(invoiceRow, "customer");
        var balanceSummary = _workflowService.AdjustContactBalance(customer, "Customer", -pending.Amount);
        if (!string.IsNullOrWhiteSpace(balanceSummary))
        {
            statusMessage += $" Contact balance updated: {balanceSummary}.";
        }

        return statusMessage;
    }

    private string ApprovePurchasePayment(
        DataRow purchaseRow,
        DocumentPaymentRecord pending,
        PaymentApprovalResult approval,
        string totalColumn,
        ModuleSchema schema)
    {
        var statusMessage = $"Payment {pending.PaymentId} approved for purchase {pending.DocumentNo}.";
        var voucherNo = _paymentRecordingService.ApprovePayment(
            pending,
            approval,
            purchaseRow,
            totalColumn,
            payment =>
            {
                try
                {
                    return _workflowService.RecordPurchasePayment(
                        purchaseRow,
                        schema,
                        payment.Amount,
                        TransactionDateTimeHelper.ResolveDocumentPaymentLedgerDate(
                            payment,
                            TransactionDateTimeHelper.TryParseNullable(ReadRowText(purchaseRow, "purchaseDate")) ?? DateTime.Now),
                        payment.PaymentMethod,
                        payment.PaymentAccount,
                        paymentDetails: payment);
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

        var supplier = ReadRowText(purchaseRow, "supplier");
        var balanceSummary = _workflowService.AdjustContactBalance(supplier, "Supplier", -pending.Amount);
        if (!string.IsNullOrWhiteSpace(balanceSummary))
        {
            statusMessage += $" Contact balance updated: {balanceSummary}.";
        }

        return statusMessage;
    }

    private void ViewSalesInvoiceRow(DataRowView rowView) =>
        ViewSalesInvoiceRow(rowView, _selectedSchema);

    private void ViewSalesReturnRow(DataRowView rowView)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty);

        var returnNo = ReadRowText(rowView.Row, "returnNo");
        ShowModelessUnique(
            $"view:sales-return:{returnNo}",
            () => new SalesReturnWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _workflowService,
                initialValues,
                isViewOnly: true) { Owner = this });
    }

    private void ViewLoadFormRow(DataRowView rowView)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty);

        var loadFormNo = ReadRowText(rowView.Row, "loadFormNo");
        ShowModelessUnique(
            $"view:load-form:{loadFormNo}",
            () => new LoadFormWizardWindow(
                isEditMode: true,
                _documentLineStore,
                initialValues,
                isViewOnly: true) { Owner = this });
    }

    private void ViewSalesInvoiceRow(DataRowView rowView, ModuleSchema? schema)
    {
        if (schema is null)
        {
            return;
        }

        var invoiceNo = ReadRowText(rowView.Row, "invoiceNo");
        var chequePayment = ResolveChequePaymentForView(DocumentPaymentStore.SaleDocumentType, invoiceNo);
        var initialValues = schema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty);

        ShowModelessUnique(
            $"view:sales:{invoiceNo}",
            () => new SalesWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _documentCalculationService,
                initialValues,
                isViewOnly: true,
                chequePayment: chequePayment) { Owner = this });
    }

    private void ViewPurchaseRow(DataRowView rowView) =>
        ViewPurchaseRow(rowView, _selectedSchema);

    private void ViewPurchaseOrderRow(DataRowView rowView)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty);
        var purchaseRecord = new PurchaseRecordService(_recordStore, _documentLineStore, _schemaCatalog);
        var purchaseAutoPost = new PurchaseAutoPostService(
            _recordStore,
            _schemaCatalog,
            _workflowService,
            _purchaseStockReceiptRepair,
            _documentPaymentStore,
            _paymentRecordingService,
            _stockLevelReconciliationService,
            _documentLineStore,
            _stockMovementLineStore);
        var detailsWindow = new PurchaseOrderDetailsWindow(
            initialValues,
            _documentLineStore,
            _documentCalculationService,
            _purchaseOrderFulfillment,
            purchaseRecord,
            _schemaCatalog,
            purchaseAutoPost,
            _paymentRecordingService,
            _documentPaymentStore) { Owner = this };

        ShowAsModelessDialog(detailsWindow);
        if (!detailsWindow.DataChanged)
        {
            return;
        }

        if (detailsWindow.PurchaseOrderDeleted)
        {
            if (_selectedTable is not null && rowView.Row.RowState != DataRowState.Deleted)
            {
                rowView.Row.Delete();
                _recordStore.Save(_selectedSchema, _selectedTable);
            }
        }
        else
        {
            RefreshPurchaseOrderRowFromStore(rowView, ReadRowText(rowView.Row, "poNo"));
        }

        MarkStockLevelsReconcileDirty();
        EnsureStockLevelsReconciled(force: true);
        ApplyCurrentFilter();
        RecordsGrid.Items.Refresh();
    }

    private void ViewPurchaseRow(DataRowView rowView, ModuleSchema? schema)
    {
        if (schema is null)
        {
            return;
        }

        var purchaseNo = ReadRowText(rowView.Row, "purchaseNo");
        var chequePayment = ResolveChequePaymentForView(DocumentPaymentStore.PurchaseDocumentType, purchaseNo);
        var initialValues = schema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty);

        ShowModelessUnique(
            $"view:purchase:{purchaseNo}",
            () => new PurchaseWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _documentCalculationService,
                initialValues,
                isViewOnly: true,
                chequePayment: chequePayment) { Owner = this });
    }

    private void ViewStockAdjustmentRow(DataRowView rowView)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        var adjustmentNo = ReadRowText(rowView.Row, "adjustmentNo");
        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);

        ShowModelessUnique(
            $"view:stock-adjustment:{adjustmentNo}",
            () => new StockAdjustmentWizardWindow(
                isEditMode: true,
                _stockMovementLineStore,
                _workflowService,
                initialValues,
                isViewOnly: true) { Owner = this });
    }

    private void ViewStockTransferRow(DataRowView rowView)
    {
        if (_selectedSchema is null)
        {
            return;
        }

        var transferNo = ReadRowText(rowView.Row, "transferNo");
        var initialValues = _selectedSchema.Fields.ToDictionary(
            field => field.Key,
            field => rowView.Row[field.Key]?.ToString() ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);

        ShowModelessUnique(
            $"view:stock-transfer:{transferNo}",
            () => new StockTransferWizardWindow(
                isEditMode: true,
                _stockMovementLineStore,
                _workflowService,
                initialValues,
                isViewOnly: true) { Owner = this });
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

        EnsureOnHoldSupervisionAmountColumn(row.Table);
        EnsureOutstandingBalanceColumn(row.Table);

        var (documentType, documentNo, totalColumn) = ResolvePaymentDocumentContext(row);

        if (pending is not null)
        {
            row["pendingPaymentFlag"] = "Yes";
            row["pendingPaymentId"] = pending.PaymentId;
            row["onHoldSupervisionAmount"] = FormatOnHoldSupervisionAmount(pending);
            _paymentRecordingService.ApplyApprovedTotals(row, documentType, documentNo, totalColumn);
            SyncOutstandingBalance(row, totalColumn);
            return;
        }

        var latestPending = _documentPaymentStore.GetLatestPending(documentType, documentNo);
        row["pendingPaymentFlag"] = latestPending is null ? string.Empty : "Yes";
        row["pendingPaymentId"] = latestPending?.PaymentId ?? string.Empty;
        row["onHoldSupervisionAmount"] = FormatOnHoldSupervisionAmount(latestPending);
        _paymentRecordingService.ApplyApprovedTotals(row, documentType, documentNo, totalColumn);
        SyncOutstandingBalance(row, totalColumn);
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

        EnsureOnHoldSupervisionAmountColumn(table);
        EnsureOutstandingBalanceColumn(table);

        var documentType = IsSalesInvoiceModule(moduleId)
            ? DocumentPaymentStore.SaleDocumentType
            : DocumentPaymentStore.PurchaseDocumentType;
        var documentNoColumn = IsSalesInvoiceModule(moduleId) ? "invoiceNo" : "purchaseNo";
        var totalColumn = IsSalesInvoiceModule(moduleId) ? "invoiceTotal" : "grandTotal";

        var paymentsByDocument = _documentPaymentStore.LoadAll()
            .Where(payment => payment.DocumentType.Equals(documentType, StringComparison.OrdinalIgnoreCase))
            .GroupBy(payment => payment.DocumentNo, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<DocumentPaymentRecord>)group
                    .OrderByDescending(payment => payment.RecordedAt)
                    .ToList(),
                StringComparer.OrdinalIgnoreCase);

        var returnBalanceService = IsSalesInvoiceModule(moduleId)
            ? new InvoiceReturnBalanceService(_recordStore, _schemaCatalog)
            : null;
        var purchaseReturnBalanceService = IsPurchaseModule(moduleId)
            ? new PurchaseReturnBalanceService(_recordStore, _schemaCatalog)
            : null;
        IReadOnlyDictionary<string, decimal>? returnedAmountsByInvoice = returnBalanceService is null
            ? null
            : returnBalanceService.BuildReturnedAmountsByInvoice();
        IReadOnlyDictionary<string, decimal>? returnedAmountsByPurchase = purchaseReturnBalanceService is null
            ? null
            : purchaseReturnBalanceService.BuildReturnedAmountsByPurchase();

        if (purchaseReturnBalanceService is not null)
        {
            PurchaseReturnBalanceService.EnsureHasReturnFlagColumn(table);
        }

        if (returnBalanceService is not null)
        {
            InvoiceReturnBalanceService.EnsureHasReturnFlagColumn(table);
        }

        foreach (DataRow row in table.Rows)
        {
            var documentNo = ReadRowText(row, documentNoColumn);
            if (string.IsNullOrWhiteSpace(documentNo))
            {
                continue;
            }

            if (!paymentsByDocument.TryGetValue(documentNo, out var documentPayments))
            {
                documentPayments = [];
            }

            var pending = documentPayments
                .FirstOrDefault(payment => payment.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase));
            row["pendingPaymentFlag"] = pending is null ? string.Empty : "Yes";
            row["pendingPaymentId"] = pending?.PaymentId ?? string.Empty;
            row["onHoldSupervisionAmount"] = FormatOnHoldSupervisionAmount(pending);
            _paymentRecordingService.ApplyApprovedTotals(row, documentType, documentNo, totalColumn, documentPayments);
            if (returnBalanceService is not null)
            {
                returnBalanceService.ReconcileRow(
                    row,
                    totalColumn,
                    returnedAmountsByInvoice ?? returnBalanceService.BuildReturnedAmountsByInvoice());
            }

            if (purchaseReturnBalanceService is not null)
            {
                purchaseReturnBalanceService.ReconcileRow(
                    row,
                    returnedAmountsByPurchase ?? purchaseReturnBalanceService.BuildReturnedAmountsByPurchase());
            }

            SyncOutstandingBalance(row, totalColumn);
        }
    }

    private static void EnsureOnHoldSupervisionAmountColumn(DataTable table)
    {
        if (!table.Columns.Contains("onHoldSupervisionAmount"))
        {
            table.Columns.Add("onHoldSupervisionAmount", typeof(string));
        }
    }

    private static void EnsureOutstandingBalanceColumn(DataTable table)
    {
        if (!table.Columns.Contains("outstandingBalance"))
        {
            table.Columns.Add("outstandingBalance", typeof(string));
        }
    }

    private static void SyncOutstandingBalance(DataRow row, string totalColumn)
    {
        EnsureOutstandingBalanceColumn(row.Table);

        var total = ReadDecimal(row, totalColumn, 0);
        var paid = row.Table.Columns.Contains("paymentAmount")
            ? ReadDecimal(row, "paymentAmount", 0)
            : 0m;
        var returned = row.Table.Columns.Contains(InvoiceReturnBalanceService.ReturnedAmountColumn)
            ? ReadDecimal(row, InvoiceReturnBalanceService.ReturnedAmountColumn, 0)
            : 0m;
        var outstanding = InvoiceReturnBalanceService.ResolveOutstanding(total, paid, returned);
        row["outstandingBalance"] = outstanding.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private static string FormatOnHoldSupervisionAmount(DocumentPaymentRecord? pendingPayment)
    {
        if (pendingPayment is null ||
            !pendingPayment.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return pendingPayment.Amount.ToString("0.00", CultureInfo.InvariantCulture);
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
            ["salesOrderNo"] = orderNo,
            ["socPoNo"] = ReadRowText(salesOrderRow.Row, "customerPo"),
            ["invoiceDate"] = TransactionDateTimeHelper.ToStorageNow(),
            ["warehouse"] = location,
            ["termDays"] = "0",
            ["status"] = "Draft",
            ["salesRep"] = ReadRowText(salesOrderRow.Row, "salesPerson"),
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

        if (ShowAsModelessDialog(wizard) != true)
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
        TryApplyInlineDocumentPayment(salesSchema, invoiceRow, values);
        var conversionAutoPostResult = TryAutoPostOnSave(salesSchema, salesTable, invoiceRow);
        conversionAutoPostResult = TryAutoFinalizePendingPaymentAfterSave(
            salesSchema,
            salesTable,
            invoiceRow,
            conversionAutoPostResult);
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

    private static bool IsPostedDocumentRow(DataRow row) =>
        row.Table.Columns.Contains("postingStatus") &&
        ReadRowText(row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase);

    private static void EnsurePostedLockColumn(DataTable table)
    {
        if (!table.Columns.Contains("isPostedLocked"))
        {
            table.Columns.Add("isPostedLocked", typeof(string));
        }
    }

    private static void SyncPostedLockFlag(DataRow row)
    {
        EnsurePostedLockColumn(row.Table);
        row["isPostedLocked"] = IsPostedDocumentRow(row) ? "Yes" : string.Empty;
    }

    private bool TryOpenPostedDocumentAsViewOnly(DataRowView rowView)
    {
        if (_selectedSchema is null || !IsPostedDocumentRow(rowView.Row))
        {
            return false;
        }

        if (IsSalesModule(_selectedSchema.Id) ||
            IsSalesInvoiceModule(_selectedSchema.Id) ||
            IsPosModule(_selectedSchema.Id))
        {
            MessageBox.Show(
                this,
                "This invoice is posted and cannot be edited. Opening read-only view.",
                "Posted Document",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            ViewSalesInvoiceRow(rowView);
            return true;
        }

        if (IsPurchaseModule(_selectedSchema.Id))
        {
            MessageBox.Show(
                this,
                "This purchase is posted and cannot be edited. Opening read-only view.",
                "Posted Document",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            ViewPurchaseRow(rowView);
            return true;
        }

        return false;
    }

    private bool TryOpenProcessedSalesReturnAsViewOnly(DataRowView rowView)
    {
        if (_selectedSchema is null || !IsSalesReturnModule(_selectedSchema.Id))
        {
            return false;
        }

        if (!IsSalesReturnRefundProcessed(rowView.Row))
        {
            return false;
        }

        ViewSalesReturnRow(rowView);
        return true;
    }

    private static void AddSalesReturnFinalizedEditHideTrigger(Style editStyle, string value)
    {
        var processedTrigger = new DataTrigger
        {
            Binding = new Binding("[refundProcessed]"),
            Value = value
        };
        processedTrigger.Setters.Add(new Setter(Button.VisibilityProperty, Visibility.Collapsed));
        editStyle.Triggers.Add(processedTrigger);
    }

    private static bool IsSalesReturnRefundProcessed(DataRow row)
    {
        if (!row.Table.Columns.Contains("refundProcessed"))
        {
            return false;
        }

        return SalesReturnRefundStatus.IsFinalized(row["refundProcessed"]?.ToString());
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

        if (TryOpenPostedDocumentAsViewOnly(selectedRow))
        {
            return;
        }

        if (TryOpenProcessedSalesReturnAsViewOnly(selectedRow))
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
        ProductWizardWindow? productWizard = null;
        var previousProductSku = IsProductModule(_selectedSchema.Id)
            ? ReadRowText(selectedRow.Row, "sku")
            : string.Empty;
        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            var contactCode = ReadRowText(selectedRow.Row, "contactCode");
            var editKey = $"edit:contacts:{contactCode}";
            if (TryActivateManagedWindow(editKey))
            {
                return;
            }

            var wizard = new ContactWizardWindow(isEditMode: true, initialValues) { Owner = this };
            RegisterManagedWorkflowWindow(editKey, wizard);
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPurchaseModule(_selectedSchema.Id))
        {
            var purchaseNo = ReadRowText(selectedRow.Row, "purchaseNo");
            var editKey = $"edit:purchase:{purchaseNo}";
            if (TryActivateManagedWindow(editKey))
            {
                return;
            }

            var wizard = new PurchaseWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _documentCalculationService,
                initialValues) { Owner = this };
            RegisterManagedWorkflowWindow(editKey, wizard);

            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPurchaseOrderModule(_selectedSchema.Id))
        {
            var poNo = ReadRowText(selectedRow.Row, "poNo");
            var editKey = $"edit:purchase-order:{poNo}";
            if (TryActivateManagedWindow(editKey))
            {
                return;
            }

            var isReadOnlyPo = IsReadOnlyPurchaseOrderStatus(ReadRowText(selectedRow.Row, "poStatus"));
            var wizard = new PurchaseOrderWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _documentCalculationService,
                initialValues,
                isReadOnlyPo) { Owner = this };
            RegisterManagedWorkflowWindow(editKey, wizard);

            ShowAsModelessDialog(wizard);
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
            var orderNo = ReadRowText(selectedRow.Row, "orderNo");
            var editKey = $"edit:sales-order:{orderNo}";
            if (TryActivateManagedWindow(editKey))
            {
                return;
            }

            var wizard = new SalesOrderWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _documentCalculationService,
                initialValues) { Owner = this };
            RegisterManagedWorkflowWindow(editKey, wizard);

            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSalesReturnModule(_selectedSchema.Id))
        {
            var returnNo = ReadRowText(selectedRow.Row, "returnNo");
            var editKey = $"edit:sales-return:{returnNo}";
            if (TryActivateManagedWindow(editKey))
            {
                return;
            }

            var wizard = new SalesReturnWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _workflowService,
                initialValues) { Owner = this };
            RegisterManagedWorkflowWindow(editKey, wizard);
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsLoadFormModule(_selectedSchema.Id))
        {
            if (ReadRowText(selectedRow.Row, "status").Equals("Closed", StringComparison.OrdinalIgnoreCase))
            {
                ViewLoadFormRow(selectedRow);
                return;
            }

            var loadFormNo = ReadRowText(selectedRow.Row, "loadFormNo");
            var editKey = $"edit:load-form:{loadFormNo}";
            if (TryActivateManagedWindow(editKey))
            {
                return;
            }

            var wizard = new LoadFormWizardWindow(
                isEditMode: true,
                _documentLineStore,
                initialValues) { Owner = this };
            RegisterManagedWorkflowWindow(editKey, wizard);
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPurchaseReturnModule(_selectedSchema.Id))
        {
            var returnNo = ReadRowText(selectedRow.Row, "returnNo");
            var editKey = $"edit:purchase-return:{returnNo}";
            if (TryActivateManagedWindow(editKey))
            {
                return;
            }

            var wizard = new PurchaseReturnWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _workflowService,
                initialValues) { Owner = this };
            RegisterManagedWorkflowWindow(editKey, wizard);
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSalesModule(_selectedSchema.Id) || IsPosModule(_selectedSchema.Id))
        {
            var invoiceNo = ReadRowText(selectedRow.Row, "invoiceNo");
            var editKey = $"edit:sales:{invoiceNo}";
            if (TryActivateManagedWindow(editKey))
            {
                return;
            }

            var wizard = new SalesWizardWindow(
                isEditMode: true,
                _documentLineStore,
                _documentCalculationService,
                initialValues) { Owner = this };
            RegisterManagedWorkflowWindow(editKey, wizard);

            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsStockAdjustmentModule(_selectedSchema.Id))
        {
            var adjustmentNo = ReadRowText(selectedRow.Row, "adjustmentNo");
            var editKey = $"edit:stock-adjustment:{adjustmentNo}";
            if (TryActivateManagedWindow(editKey))
            {
                return;
            }

            var wizard = new StockAdjustmentWizardWindow(
                isEditMode: true,
                _stockMovementLineStore,
                _workflowService,
                initialValues) { Owner = this };
            RegisterManagedWorkflowWindow(editKey, wizard);

            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsStockTransferModule(_selectedSchema.Id))
        {
            var transferNo = ReadRowText(selectedRow.Row, "transferNo");
            var editKey = $"edit:stock-transfer:{transferNo}";
            if (TryActivateManagedWindow(editKey))
            {
                return;
            }

            var wizard = new StockTransferWizardWindow(
                isEditMode: true,
                _stockMovementLineStore,
                _workflowService,
                initialValues) { Owner = this };
            RegisterManagedWorkflowWindow(editKey, wizard);

            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductCategoryModule(_selectedSchema.Id))
        {
            var wizard = new ProductCategoryWizardWindow(isEditMode: true, initialValues) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductBrandModule(_selectedSchema.Id))
        {
            var wizard = new ProductBrandWizardWindow(isEditMode: true, initialValues) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductUnitModule(_selectedSchema.Id))
        {
            var wizard = new ProductUnitWizardWindow(isEditMode: true, initialValues) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSettingsSalesPersonModule(_selectedSchema.Id))
        {
            var wizard = new SalesPersonWizardWindow(isEditMode: true, initialValues) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsSettingsDeliveryStatusModule(_selectedSchema.Id))
        {
            var wizard = new DeliveryStatusWizardWindow(isEditMode: true, initialValues) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsProductModule(_selectedSchema.Id))
        {
            var sku = ReadRowText(selectedRow.Row, "sku");
            var editKey = $"edit:product:{sku}";
            if (TryActivateManagedWindow(editKey))
            {
                return;
            }

            productWizard = new ProductWizardWindow(isEditMode: true, initialValues) { Owner = this };
            RegisterManagedWorkflowWindow(editKey, productWizard);
            if (ShowAsModelessDialog(productWizard) != true)
            {
                return;
            }

            values = productWizard.Values;
        }
        else if (IsChartOfAccountsModule(_selectedSchema.Id))
        {
            var wizard = new ChartOfAccountWizardWindow(
                isEditMode: true,
                accountsTable: _selectedTable,
                initialValues: initialValues,
                currentAccountName: previousChartAccountName) { Owner = this };

            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsPaymentAccountsModule(_selectedSchema.Id))
        {
            var wizard = new PaymentAccountWizardWindow(isEditMode: true, initialValues: initialValues) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsFiscalYearModule(_selectedSchema.Id))
        {
            var wizard = new FiscalYearWizardWindow(isEditMode: true, initialValues: initialValues) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else if (IsTaxScheduleModule(_selectedSchema.Id))
        {
            var wizard = new TaxScheduleWizardWindow(isEditMode: true, initialValues: initialValues) { Owner = this };
            if (ShowAsModelessDialog(wizard) != true)
            {
                return;
            }

            values = wizard.Values;
        }
        else
        {
            var editorSchema = IsSettingsUsersModule(_selectedSchema.Id)
                ? BuildUsersEditorSchema(_selectedSchema)
                : _selectedSchema;
            var editor = new RecordEditorWindow(
                editorSchema,
                initialValues,
                GetRecordEditorReadOnlyFieldKeys(selectedRow.Row)) { Owner = this };
            if (ShowAsModelessDialog(editor) != true)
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
        else if (IsFiscalYearModule(_selectedSchema.Id))
        {
            if (!FiscalYearService.TryValidateValues(values, out var fiscalValidationMessage))
            {
                MessageBox.Show(this, fiscalValidationMessage, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            FiscalYearService.ApplyValuesToRow(selectedRow.Row, values);
            FiscalYearService.ApplyActivationRules(_selectedTable!, selectedRow.Row);
        }
        else if (IsTaxScheduleModule(_selectedSchema.Id))
        {
            if (!TaxScheduleService.TryValidateValues(values, out var taxScheduleValidationMessage))
            {
                MessageBox.Show(this, taxScheduleValidationMessage, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _taxScheduleService.ApplyValuesToRow(selectedRow.Row, values);
            _taxScheduleService.ApplyDefaultRules(_selectedTable!, selectedRow.Row);
            _taxScheduleService.InvalidateCache();
        }

        var editAutoPostResult = TryAutoPostOnSave(selectedRow.Row);
        ApplyCurrentFilter();
        PersistSelectedModule();
        RefreshPaymentAccountBalances();
        RefreshContactBalances();
        SyncPurchaseOrderFromPurchaseValues(values);
        SyncProductLocationInventory(values);
        SyncProductVariantData(productWizard, values, previousProductSku);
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

        if (_selectedSchema is not null &&
            IsPostedDocumentRow(selectedRow.Row) &&
            (IsSalesInvoiceModule(_selectedSchema.Id) || IsPurchaseModule(_selectedSchema.Id)))
        {
            MessageBox.Show(
                this,
                "Posted sales and purchases cannot be deleted. They are locked after posting.",
                "Delete",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        if (TryBlockProtectedSuperAdminDelete(selectedRow.Row))
        {
            return;
        }

        var confirmMessage = _selectedSchema is not null && IsLoadFormModule(_selectedSchema.Id)
            ? $"Delete load form {ReadRowText(selectedRow.Row, "loadFormNo")}? Linked invoices will be released back to Pending delivery status."
            : "Delete selected record?";

        var confirm = MessageBox.Show(
            this,
            confirmMessage,
            "Delete",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        if (_selectedSchema is not null && IsLoadFormModule(_selectedSchema.Id))
        {
            var loadFormNo = ReadRowText(selectedRow.Row, "loadFormNo");
            if (!string.IsNullOrWhiteSpace(loadFormNo))
            {
                new LoadFormService(_recordStore, _documentLineStore, _loadFormInvoiceStore, _schemaCatalog)
                    .ResetInvoicesForDeletedLoadForm(loadFormNo);
                _loadFormInvoiceStore.DeleteForLoadForm(loadFormNo);
            }
        }

        if (_selectedSchema is not null && IsProductModule(_selectedSchema.Id))
        {
            var deletedSku = ReadRowText(selectedRow.Row, "sku");
            if (!string.IsNullOrWhiteSpace(deletedSku))
            {
                _productVariantService.DeleteVariantsForParent(deletedSku);
            }
        }

        if (_selectedSchema is not null && IsStockTransferModule(_selectedSchema.Id))
        {
            TryReverseDeletedStockTransfer(selectedRow.Row);
        }

        _selectedTable.Rows.Remove(selectedRow.Row);
        ApplyCurrentFilter();
        PersistSelectedModule();
        if (_selectedSchema is not null && IsStockTransferModule(_selectedSchema.Id))
        {
            MarkStockLevelsReconcileDirty();
            EnsureStockLevelsReconciled(force: true);
        }

        StatusText.Text = _selectedSchema is not null && IsLoadFormModule(_selectedSchema.Id)
            ? "Load form deleted. Linked invoices were released to Pending."
            : "Record deleted and saved automatically.";
    }

    private void TryReverseDeletedStockTransfer(DataRow row)
    {
        var transferNo = ReadRowText(row, "transferNo");
        if (string.IsNullOrWhiteSpace(transferNo))
        {
            return;
        }

        var fromLocation = ReadRowText(row, "fromLocation");
        var toLocation = ReadRowText(row, "toLocation");
        var lines = _stockMovementLineStore.LoadTransferLines(transferNo);
        var isPosted = ReadRowText(row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase) ||
                       ReadRowText(row, "status").Equals("Completed", StringComparison.OrdinalIgnoreCase);

        try
        {
            if (isPosted && lines.Count > 0)
            {
                _workflowService.ReverseStockTransfer(fromLocation, toLocation, lines);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Transfer was deleted but stock could not be fully reversed:\n{ex.Message}",
                "Stock Transfer",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        finally
        {
            try
            {
                _stockMovementLineStore.DeleteTransferLines(transferNo);
            }
            catch
            {
                // Best-effort cleanup of orphan transfer lines.
            }
        }
    }

    private void EnsurePurchaseStockReceiptsRepaired()
    {
        if (_purchaseStockRepairApplied)
        {
            return;
        }

        try
        {
            var purchaseAutoPost = new PurchaseAutoPostService(
                _recordStore,
                _schemaCatalog,
                _workflowService,
                _purchaseStockReceiptRepair,
                _documentPaymentStore,
                _paymentRecordingService,
                _stockLevelReconciliationService,
                _documentLineStore,
                _stockMovementLineStore);
            var postedDrafts = purchaseAutoPost.TryAutoPostAllDrafts();
            var repaired = _purchaseStockReceiptRepair.ApplyMissingReceipts();
            var postedSales = TryPostDraftSalesMissingStockMovements();
            _purchaseStockRepairApplied = true;
            if (postedDrafts > 0 || repaired > 0 || postedSales > 0)
            {
                _productLocationInventory.RefreshProductsFromStockLevels();
                EnsureStockLevelsReconciled(force: true);
            }
        }
        catch
        {
            // Repair is best-effort on startup/module load.
        }
    }

    /// <summary>
    /// Posts draft sales that already have approved payments (or paid amount with no pending payment).
    /// Fixes cash sales where payment was approved without posting stock.
    /// </summary>
    private int TryPostDraftSalesMissingStockMovements()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var table = _recordStore.Load(schema);
        var posted = 0;

        foreach (DataRow row in table.Rows.Cast<DataRow>().ToList())
        {
            if (ReadRowText(row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var invoiceNo = ReadRowText(row, "invoiceNo");
            if (string.IsNullOrWhiteSpace(invoiceNo))
            {
                continue;
            }

            if (_documentPaymentStore.GetLatestPending(DocumentPaymentStore.SaleDocumentType, invoiceNo) is not null)
            {
                continue;
            }

            var approvedPaid = _documentPaymentStore.SumApprovedAmount(
                DocumentPaymentStore.SaleDocumentType,
                invoiceNo);
            var paymentAmount = ReadDecimal(row, "paymentAmount", 0);
            var isCreditSale = !ReadRowText(row, "addPayment").Equals("true", StringComparison.OrdinalIgnoreCase) &&
                               paymentAmount <= 0m &&
                               approvedPaid <= 0m;

            // Credit drafts and paid drafts without pending payment should be posted for stock.
            if (!isCreditSale && approvedPaid <= 0m && paymentAmount <= 0m)
            {
                continue;
            }

            if (!TryPostDocumentOnPaymentApproval(schema, table, row, out _, out _))
            {
                continue;
            }

            posted++;
        }

        if (posted > 0)
        {
            _recordStore.Save(schema, table);
        }

        return posted;
    }

    private void EnsureStockLevelsReconciled(bool force = false)
    {
        if (!force && _stockLevelsReconciledThisSession && !_stockLevelsReconcileDirty)
        {
            return;
        }

        try
        {
            var isStockLevelsView = _selectedSchema is not null &&
                IsStockLevelsModule(_selectedSchema.Id) &&
                _selectedTable is not null;
            var isProductsView = _selectedSchema is not null &&
                IsProductModule(_selectedSchema.Id);

            if (!force && !isStockLevelsView && !isProductsView && !_stockLevelsReconcileDirty)
            {
                return;
            }

            // Persist from a freshly loaded table so a stale in-memory Stock Levels
            // grid cannot overwrite a correct post with an older quantity.
            _lastStockLevelsReconciledCount = _stockLevelReconciliationService.ReconcileStockLevels();
            if (_lastStockLevelsReconciledCount > 0)
            {
                _productLocationInventory.RefreshProductsFromStockLevels();
            }

            if (isStockLevelsView && _selectedSchema is not null)
            {
                _selectedTable = _recordStore.Load(_selectedSchema);
                _activeView = _selectedTable.DefaultView;
                RecordsGrid.ItemsSource = _activeView;
                ConfigureFilterControls();
                ApplyCurrentFilter();
                RecordsGrid.Items.Refresh();
            }

            _stockLevelsReconciledThisSession = true;
            _stockLevelsReconcileDirty = false;
        }
        catch
        {
            _lastStockLevelsReconciledCount = 0;
        }
    }

    private void RefreshLiveProductStockAfterInventoryChange()
    {
        try
        {
            var refreshed = _productLocationInventory.RefreshProductsFromStockLevels();
            _productVariantService.RefreshAllParentStockAggregates();
            if (_selectedSchema is not null &&
                IsProductModule(_selectedSchema.Id) &&
                refreshed > 0 &&
                _selectedTable is not null)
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

        if (ProductVariantService.IsVariantProductType(
                values.TryGetValue("productType", out var productType) ? productType : null))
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

    private void SyncProductVariantData(
        ProductWizardWindow? productWizard,
        Dictionary<string, string?> values,
        string? previousParentSku = null)
    {
        if (_selectedSchema is null || !IsProductModule(_selectedSchema.Id))
        {
            return;
        }

        try
        {
            _productVariantService.ClearVariantsIfNotVariantProduct(values);

            if (!string.IsNullOrWhiteSpace(previousParentSku) &&
                values.TryGetValue("sku", out var currentSku) &&
                !previousParentSku.Equals(currentSku, StringComparison.OrdinalIgnoreCase))
            {
                _productVariantService.DeleteVariantsForParent(previousParentSku);
            }

            if (!ProductVariantService.IsVariantProductType(
                    values.TryGetValue("productType", out var productType) ? productType : null) ||
                productWizard is null)
            {
                return;
            }

            var parentSku = values.TryGetValue("sku", out var sku) ? sku ?? string.Empty : string.Empty;
            if (string.IsNullOrWhiteSpace(parentSku))
            {
                return;
            }

            _productVariantService.SaveAndSync(parentSku, values, productWizard.ProductVariants);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Product saved, but variations could not be synced: {ex.Message}",
                "Product Variations",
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

            if (IsSalesInvoiceModule(_selectedSchema.Id))
            {
                PersistSalesMergedWithStore();
                return;
            }

            _recordStore.Save(_selectedSchema, _selectedTable);
            if (IsTaxScheduleModule(_selectedSchema.Id))
            {
                _taxScheduleService.InvalidateCache();
            }

            if (IsSettingsRolesModule(_selectedSchema.Id))
            {
                RefreshLoadFormFeatureFromRole();
            }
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
        if (IsSalesInvoiceModule(_selectedSchema.Id) || IsPurchaseModule(_selectedSchema.Id))
        {
            SyncDocumentPaymentColumns(_selectedTable, _selectedSchema.Id);
        }

        if (IsPurchaseModule(_selectedSchema.Id) ||
            IsPurchaseOrderModule(_selectedSchema.Id) ||
            IsPurchaseReturnModule(_selectedSchema.Id))
        {
            if (IsPurchaseReturnModule(_selectedSchema.Id))
            {
                NormalizePurchaseReturnDisplayFields();
            }

            NormalizeDocumentPartyDisplay("supplier");
        }

        if (IsSalesReturnModule(_selectedSchema.Id))
        {
            NormalizeSalesReturnDisplayFields();
            NormalizeDocumentPartyDisplay("customer");
        }

        if (IsChartOfAccountsModule(_selectedSchema.Id))
        {
            NormalizeChartOfAccountRows(_selectedTable);
            RefreshChartOfAccountOpeningBalances();
        }

        if (IsStockLevelsModule(_selectedSchema.Id))
        {
            EnsurePurchaseStockReceiptsRepaired();
            EnsureStockLevelsReconciled(force: true);
        }

        if (_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            NormalizeContactRows(_selectedTable);
        }

        RecordsGrid.ItemsSource = _activeView;
        ConfigureFilterControls();
        ApplyCurrentFilter();
    }

    private bool TryPersistContactsWithReloadAfterConcurrency()
    {
        if (_selectedSchema is null || _selectedTable is null || !_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var changes = _selectedTable.GetChanges();
        if (changes is null)
        {
            ReloadSelectedTableFromStore();
            return true;
        }

        var latest = _recordStore.Load(_selectedSchema);
        if (!TryApplyContactChanges(changes, latest))
        {
            return false;
        }

        NormalizeContactRows(latest);
        _recordStore.Save(_selectedSchema, latest);
        _selectedTable = latest;
        _activeView = _selectedTable.DefaultView;
        RecordsGrid.ItemsSource = _activeView;
        ConfigureFilterControls();
        ApplyCurrentFilter();
        RecordsGrid.Items.Refresh();
        return true;
    }

    private void EnsureSalesInvoiceVisibleAfterSave(string invoiceNo)
    {
        if (_selectedSchema is null || _selectedTable is null || !IsSalesInvoiceModule(_selectedSchema.Id))
        {
            return;
        }

        SearchTextBox.Text = string.Empty;
        FilterValueOneCombo.SelectedIndex = -1;
        FilterValueTwoCombo.SelectedIndex = -1;
        FilterValueThreeCombo.SelectedIndex = -1;
        FilterValueFourCombo.SelectedIndex = -1;
        ApplyCurrentFilter();

        if (string.IsNullOrWhiteSpace(invoiceNo) || _activeView is null)
        {
            return;
        }

        for (var index = 0; index < _activeView.Count; index++)
        {
            if (_activeView[index] is not DataRowView rowView)
            {
                continue;
            }

            if (!ReadRowText(rowView.Row, "invoiceNo").Equals(invoiceNo, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            RecordsGrid.SelectedItem = rowView;
            RecordsGrid.ScrollIntoView(rowView);
            break;
        }
    }

    private void EnsureContactVisibleAfterSave(IReadOnlyDictionary<string, string?>? contactValues)
    {
        if (_selectedSchema is null || _selectedTable is null || !_selectedSchema.Id.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        ReloadSelectedTableFromStore();
        var contactCode = contactValues is null
            ? string.Empty
            : ReadDictionaryText(contactValues, "contactCode");
        if (string.IsNullOrWhiteSpace(contactCode))
        {
            return;
        }

        if (FindContactRowByCode(_selectedTable, contactCode) is not null)
        {
            return;
        }

        var latest = _recordStore.Load(_selectedSchema);
        if (FindContactRowByCode(latest, contactCode) is null && contactValues is not null)
        {
            var newRow = latest.NewRow();
            foreach (var field in _selectedSchema.Fields)
            {
                newRow[field.Key] = ReadDictionaryText(contactValues, field.Key);
            }

            latest.Rows.Add(newRow);
            NormalizeContactRows(latest);
            _recordStore.Save(_selectedSchema, latest);
        }

        _selectedTable = latest;
        _activeView = _selectedTable.DefaultView;
        RecordsGrid.ItemsSource = _activeView;
        ConfigureFilterControls();
        ApplyCurrentFilter();
        RecordsGrid.Items.Refresh();
    }

    private static bool TryApplyContactChanges(DataTable changes, DataTable target)
    {
        foreach (DataRow change in changes.Rows)
        {
            var state = change.RowState;
            if (state == DataRowState.Unchanged || state == DataRowState.Detached)
            {
                continue;
            }

            if (state == DataRowState.Deleted)
            {
                var originalCode = ReadRowVersionText(change, "contactCode", DataRowVersion.Original);
                if (string.IsNullOrWhiteSpace(originalCode))
                {
                    continue;
                }

                var existing = FindContactRowByCode(target, originalCode);
                existing?.Delete();
                continue;
            }

            var currentCode = ReadRowVersionText(change, "contactCode", DataRowVersion.Current);
            var originalKey = state == DataRowState.Modified
                ? ReadRowVersionText(change, "contactCode", DataRowVersion.Original)
                : currentCode;

            var destination = FindContactRowByCode(target, originalKey);
            if (destination is null && !string.IsNullOrWhiteSpace(currentCode))
            {
                destination = FindContactRowByCode(target, currentCode);
            }
            if (destination is null)
            {
                destination = target.NewRow();
                target.Rows.Add(destination);
            }

            foreach (DataColumn column in target.Columns)
            {
                var columnName = column.ColumnName;
                if (!changes.Columns.Contains(columnName))
                {
                    continue;
                }

                destination[columnName] = ReadRowVersionText(change, columnName, DataRowVersion.Current);
            }
        }

        return true;
    }

    private static DataRow? FindContactRowByCode(DataTable table, string code)
    {
        if (string.IsNullOrWhiteSpace(code) || !table.Columns.Contains("contactCode"))
        {
            return null;
        }

        return table.Rows
            .Cast<DataRow>()
            .FirstOrDefault(row =>
                row.RowState != DataRowState.Deleted &&
                string.Equals(
                    row["contactCode"]?.ToString()?.Trim(),
                    code.Trim(),
                    StringComparison.OrdinalIgnoreCase));
    }

    private static string ReadRowVersionText(DataRow row, string columnName, DataRowVersion version)
    {
        if (!row.Table.Columns.Contains(columnName) || !row.HasVersion(version))
        {
            return string.Empty;
        }

        return row[columnName, version]?.ToString()?.Trim() ?? string.Empty;
    }

    private static string ReadDictionaryText(IReadOnlyDictionary<string, string?> values, string key) =>
        values.TryGetValue(key, out var value) ? value?.Trim() ?? string.Empty : string.Empty;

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

    private void SyncPurchaseOrderFromPurchaseRow(DataRow row)
    {
        var poNo = ReadRowText(row, "purchaseOrderNo");
        if (string.IsNullOrWhiteSpace(poNo))
        {
            return;
        }

        var purchaseNo = ReadRowText(row, "purchaseNo");
        _purchaseOrderFulfillment.SyncPurchaseOrderStatus(poNo, purchaseNo);
    }

    private void PersistSalesMergedWithStore()
    {
        if (_selectedSchema is null || _selectedTable is null)
        {
            return;
        }

        var canonicalSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var storeTable = _recordStore.Load(canonicalSchema);
        foreach (DataRow memoryRow in _selectedTable.Rows)
        {
            var invoiceNo = ReadRowText(memoryRow, "invoiceNo");
            if (string.IsNullOrWhiteSpace(invoiceNo))
            {
                continue;
            }

            var storeRow = storeTable.Rows.Cast<DataRow>()
                .FirstOrDefault(row =>
                    row.Table.Columns.Contains("invoiceNo") &&
                    string.Equals(ReadRowText(row, "invoiceNo"), invoiceNo, StringComparison.OrdinalIgnoreCase));

            if (storeRow is null)
            {
                storeRow = storeTable.NewRow();
                storeTable.Rows.Add(storeRow);
            }

            foreach (var field in _selectedSchema.Fields)
            {
                if (!memoryRow.Table.Columns.Contains(field.Key) || !storeRow.Table.Columns.Contains(field.Key))
                {
                    continue;
                }

                storeRow[field.Key] = memoryRow[field.Key]?.ToString() ?? string.Empty;
            }
        }

        SyncDocumentPaymentColumns(storeTable, canonicalSchema.Id);
        _recordStore.Save(canonicalSchema, storeTable);
        _selectedTable = storeTable;
        _activeView = _selectedTable.DefaultView;
        RecordsGrid.ItemsSource = _activeView;
        ApplyCurrentFilter();
        RecordsGrid.Items.Refresh();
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

        SyncDocumentPaymentColumns(storeTable, _selectedSchema.Id);
        _recordStore.Save(_selectedSchema, storeTable);
        _selectedTable = storeTable;
        _activeView = _selectedTable.DefaultView;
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

        if (_selectedSchema is not null &&
            _selectedTable is not null &&
            (IsSalesInvoiceModule(_selectedSchema.Id) || IsPurchaseModule(_selectedSchema.Id)))
        {
            SyncDocumentPaymentColumns(_selectedTable, _selectedSchema.Id);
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

        if (LocationLookupService.IsLocationFilterField(field) &&
            _activeView?.Table.Columns.Contains(field) == true)
        {
            var matchingValues = _activeView.Table.Rows.Cast<DataRow>()
                .Select(row => row[field]?.ToString()?.Trim() ?? string.Empty)
                .Where(location => !string.IsNullOrWhiteSpace(location) &&
                    location.Equals(value, StringComparison.OrdinalIgnoreCase))
                .Distinct()
                .ToList();

            if (matchingValues.Count == 0)
            {
                var canonical = _locationLookup.CanonicalizeLocation(value);
                matchingValues.Add(canonical);
                if (!canonical.Equals(value.Trim(), StringComparison.Ordinal))
                {
                    matchingValues.Add(value.Trim());
                }
            }

            var locationCondition = string.Join(
                " OR ",
                matchingValues.Select(location =>
                    $"Convert([{field}], 'System.String') = '{EscapeFilterValue(location)}'"));
            conditions.Add($"({locationCondition})");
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

    private static IReadOnlyList<string> GetRecordEditorReadOnlyFieldKeys(DataRow row, string? moduleId = null)
    {
        var keys = new List<string>(GetProtectedUserReadOnlyFieldKeys(row));
        if (moduleId is not null &&
            IsStockLocationsModule(moduleId) &&
            !keys.Contains("locationCode", StringComparer.OrdinalIgnoreCase))
        {
            keys.Add("locationCode");
        }

        return keys;
    }

    private IReadOnlyList<string> GetRecordEditorReadOnlyFieldKeys(DataRow row) =>
        GetRecordEditorReadOnlyFieldKeys(row, _selectedSchema?.Id);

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
