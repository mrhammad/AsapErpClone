using System.Globalization;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AsapErpClone.Wpf.Behaviors;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PurchaseWizardWindow : Window
{
    private const string DefaultCreateStatus = "Received";
    private readonly bool _isEditMode;
    private readonly bool _isViewOnly;
    private readonly DocumentLineStore _lineStore;
    private readonly DocumentCalculationService _calculationService;
    private readonly JsonRecordStore _recordStore;
    private readonly LocationLookupService _locationLookup;
    private readonly PaymentAccountLookupService _paymentAccountLookup;
    private readonly PurchaseOrderFulfillmentService _purchaseOrderFulfillment;
    private readonly PurchaseRecordService _purchaseRecordService;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private List<DocumentLine> _lines = [];
    private readonly Dictionary<string, ProductCatalogItem> _productLookup = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _productOptions = [];
    private string _linkedPoNo = string.Empty;
    private bool _linesLoadedFromOrder;
    private bool _suppressPurchaseOrderSelection;
    private List<PendingPurchaseOrderOption> _pendingPurchaseOrderOptions = [];
    private bool _isPaymentInitializing;
    private bool _isPaymentAmountManuallyEdited;
    private bool _suppressPaymentAmountTracking;
    private bool _isPaymentLocked;
    private Dictionary<string, string?>? _lockedPaymentSnapshot;

    public PurchaseWizardWindow(
        bool isEditMode,
        DocumentLineStore lineStore,
        DocumentCalculationService calculationService,
        IDictionary<string, string>? initialValues = null,
        IReadOnlyList<DocumentLine>? initialLines = null,
        bool isViewOnly = false,
        DocumentPaymentRecord? chequePayment = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _isViewOnly = isViewOnly;
        _lineStore = lineStore;
        _calculationService = calculationService;
        _recordStore = new JsonRecordStore("AsapErpClone");
        _schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        _locationLookup = new LocationLookupService(_recordStore);
        _paymentAccountLookup = new PaymentAccountLookupService(_recordStore, _schemaCatalog);
        _purchaseOrderFulfillment = new PurchaseOrderFulfillmentService(_recordStore, _lineStore, _schemaCatalog);
        _purchaseRecordService = new PurchaseRecordService(_recordStore, _schemaCatalog);

        HeaderTitleText.Text = isViewOnly
            ? "View Purchase"
            : isEditMode
                ? "Purchases Edit"
                : "Purchases Create";
        LoadSupplierOptions();
        LoadProductOptions();
        LoadLocationOptions();
        _paymentAccountLookup.BindPaymentAccountComboBox(PaymentAccountComboBox);
        if (_isEditMode)
        {
            ApplyDefaults();
            if (initialValues is not null)
            {
                LoadValues(initialValues);
            }

            LoadLinesForCurrentDocument();
            ConfigurePurchaseOrderComboForCurrentMode();
        }
        else if (initialLines is not null && initialLines.Count > 0)
        {
            ApplyDefaults();
            if (initialValues is not null)
            {
                LoadValues(initialValues);
            }

            var purchaseNo = PurchaseNoTextBox.Text.Trim();
            _lines = initialLines
                .Select((line, index) => CloneLineForPurchase(line, purchaseNo, index + 1))
                .ToList();
            _linesLoadedFromOrder = !string.IsNullOrWhiteSpace(_linkedPoNo);
            ConfigurePurchaseOrderComboForCurrentMode();
        }
        else
        {
            ResetCreateForm(initialValues);
        }

        RefreshPurchaseItemsGrid();
        UpdateLineSummary();
        RecalculateTotals();

        if (chequePayment is not null)
        {
            ChequeDetailsPanel.BindPayment(chequePayment);
        }

        if (_isViewOnly)
        {
            ApplyViewOnlyMode();
        }
    }

    private void ApplyViewOnlyMode()
    {
        SaveButton.Content = "Close";
        SaveButton.Click -= SaveButton_OnClick;
        SaveButton.Click += (_, _) =>
        {
            this.CloseWithResult(false);
        };

        foreach (var child in EnumerateInputControls(this))
        {
            if (ReferenceEquals(child, SaveButton) ||
                ReferenceEquals(child, CancelButton) ||
                ReferenceEquals(child, PrintDocumentButton) ||
                ReferenceEquals(child, SavePdfButton))
            {
                continue;
            }

            child.IsEnabled = false;
        }
    }

    private static IEnumerable<Control> EnumerateInputControls(DependencyObject parent)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is Control control)
            {
                yield return control;
            }

            foreach (var nested in EnumerateInputControls(child))
            {
                yield return nested;
            }
        }
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<string> ProductOptions => _productOptions;

    private void ResetCreateForm(IDictionary<string, string>? initialValues)
    {
        SupplierComboBox.Text = string.Empty;
        ReferenceInvoiceTextBox.Text = string.Empty;
        _linkedPoNo = string.Empty;
        _linesLoadedFromOrder = false;
        NotesTextBox.Text = string.Empty;
        _lines = [];

        ApplyDefaults();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }

        ConfigurePurchaseOrderComboForCurrentMode();
    }

    private void ApplyDefaults()
    {
        PurchaseDatePicker.SelectedDate = DateTime.Today;
        SelectComboByText(StatusCombo, DefaultCreateStatus);
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation();
        TermDaysTextBox.Text = "0";
        _isPaymentInitializing = true;
        AddPaymentCheckBox.IsChecked = true;
        PaymentMethodComboBox.SelectedIndex = 0;
        _paymentAccountLookup.BindPaymentAccountComboBox(PaymentAccountComboBox);
        PaymentReferenceNoTextBox.Text = string.Empty;
        PaymentDatePicker.SelectedDate = DateTime.Today;
        SetPaymentAmount(0m, false);
        _isPaymentInitializing = false;
        UpdatePaymentInputState();

        DiscountTextBox.Text = "0";
        ShippingChargesTextBox.Text = "0";
        CustomDutyTextBox.Text = "0";
        AdditionalCustomDutyTextBox.Text = "0";
        RegulatoryDutyTextBox.Text = "0";
        SalesTaxTextBox.Text = "0";
        AdditionalSalesTaxTextBox.Text = "0";
        IncomeTaxTextBox.Text = "0";
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        PurchaseNoTextBox.Text = GetValue(values, "purchaseNo");
        SupplierComboBox.Text = GetValue(values, "supplier");
        ReferenceInvoiceTextBox.Text = GetValue(values, "referenceInvoiceNo");
        PurchaseDatePicker.SelectedDate = ParseDate(GetValue(values, "purchaseDate")) ?? DateTime.Today;
        TermDaysTextBox.Text = GetValue(values, "termDays", "0");
        LocationComboBox.Text = ResolveStoredLocationText(GetValue(values, "warehouse"));
        _linkedPoNo = GetValue(values, "purchaseOrderNo");
        SelectComboByText(StatusCombo, GetValue(values, "status", DefaultCreateStatus));

        _isPaymentInitializing = true;
        var addPayment = GetValue(values, "addPayment", "false").Equals("true", StringComparison.OrdinalIgnoreCase);
        AddPaymentCheckBox.IsChecked = addPayment;
        SetPaymentAmount(ParseDecimal(GetValue(values, "paymentAmount", "0")), markManualEdit: addPayment);
        var paymentMethod = GetValue(values, "paymentMethod", "Cash");
        SelectComboByText(PaymentMethodComboBox, paymentMethod);
        if (string.IsNullOrWhiteSpace(PaymentMethodComboBox.Text))
        {
            PaymentMethodComboBox.Text = paymentMethod;
        }

        _paymentAccountLookup.BindPaymentAccountComboBox(
            PaymentAccountComboBox,
            GetValue(values, "paymentAccount"));
        PaymentReferenceNoTextBox.Text = GetValue(values, "paymentReferenceNo", GetValue(values, "purchaseNo"));
        PaymentDatePicker.SelectedDate = ParseDate(GetValue(values, "paymentDate")) ??
                                         ParseDate(GetValue(values, "purchaseDate")) ??
                                         DateTime.Today;
        _isPaymentInitializing = false;
        UpdatePaymentInputState();
        ApplyPaymentLockFromValues(values);

        DiscountTextBox.Text = GetValue(values, "discount", "0");
        ShippingChargesTextBox.Text = GetValue(values, "shippingCharges", "0");
        CustomDutyTextBox.Text = GetValue(values, "customDuty", "0");
        AdditionalCustomDutyTextBox.Text = GetValue(values, "additionalCustomDuty", "0");
        RegulatoryDutyTextBox.Text = GetValue(values, "regulatoryDuty", "0");
        SalesTaxTextBox.Text = GetValue(values, "salesTax", "0");
        AdditionalSalesTaxTextBox.Text = GetValue(values, "additionalSalesTax", "0");
        IncomeTaxTextBox.Text = GetValue(values, "incomeTax", "0");

        NotesTextBox.Text = GetValue(values, "notes");
    }

    private void ApplyPaymentLockFromValues(IDictionary<string, string> values)
    {
        if (!_isEditMode && !_isViewOnly)
        {
            SetPaymentLocked(false);
            return;
        }

        var paymentStatus = GetValue(values, "paymentStatus");
        if (paymentStatus.Equals("Paid", StringComparison.OrdinalIgnoreCase) ||
            paymentStatus.Equals("Returned", StringComparison.OrdinalIgnoreCase))
        {
            SetPaymentLocked(true, values);
            return;
        }

        var purchaseTotal = ParseDecimal(GetValue(values, "grandTotal", "0"));
        var paidAmount = ParseDecimal(GetValue(values, "paymentAmount", "0"));
        var returnedAmount = ParseDecimal(GetValue(values, PurchaseReturnBalanceService.ReturnedAmountColumn, "0"));
        if (purchaseTotal > 0 &&
            InvoiceReturnBalanceService.ResolveOutstanding(purchaseTotal, paidAmount, returnedAmount) <= 0.01m)
        {
            SetPaymentLocked(true, values);
            return;
        }

        SetPaymentLocked(false);
    }

    private void SetPaymentLocked(bool locked, IDictionary<string, string>? values = null)
    {
        _isPaymentLocked = locked;
        PaymentLockedHintText.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        if (locked && values is not null)
        {
            var paymentStatus = GetValue(values, "paymentStatus", "Paid");
            _lockedPaymentSnapshot = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["addPayment"] = GetValue(values, "addPayment", AddPaymentCheckBox.IsChecked == true ? "true" : "false"),
                ["paymentAmount"] = GetValue(values, "paymentAmount", PaymentAmountTextBox.Text),
                ["paymentMethod"] = GetValue(values, "paymentMethod", PaymentMethodComboBox.Text),
                ["paymentAccount"] = GetValue(values, "paymentAccount"),
                ["paymentReferenceNo"] = GetValue(values, "paymentReferenceNo", PaymentReferenceNoTextBox.Text),
                ["paymentDate"] = GetValue(values, "paymentDate"),
                ["paymentStatus"] = paymentStatus
            };
            PaymentLockedHintText.Text = paymentStatus.Equals("Returned", StringComparison.OrdinalIgnoreCase)
                ? "Payment is locked because this purchase was settled by return."
                : "Payment is locked because this purchase is fully paid.";
        }
        else
        {
            _lockedPaymentSnapshot = null;
        }

        UpdatePaymentInputState();
    }

    private void LoadLocationOptions() =>
        _locationLookup.BindLocationComboBox(LocationComboBox, LocationComboBox.Text);

    private void LoadSupplierOptions()
    {
        try
        {
            var contactsSchema = new ModuleSchema
            {
                Id = "contacts",
                Title = "Contacts",
                StorageFile = "contacts.json",
                Fields =
                [
                    new FieldSchema { Key = "contactType", Label = "Type" },
                    new FieldSchema { Key = "contactName", Label = "Name" },
                    new FieldSchema { Key = "businessName", Label = "Business Name" },
                    new FieldSchema { Key = "firstName", Label = "First Name" },
                    new FieldSchema { Key = "lastName", Label = "Last Name" }
                ]
            };

            var contacts = _recordStore.Load(contactsSchema);
            var suppliers = contacts.Rows
                .Cast<DataRow>()
                .Where(IsSupplierContact)
                .Select(ContactPartyMatcher.ResolveBusinessDisplayName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            SupplierComboBox.ItemsSource = suppliers;
        }
        catch
        {
            SupplierComboBox.ItemsSource = null;
        }
    }

    private void LoadProductOptions()
    {
        try
        {
            var catalogResolver = new ProductCatalogResolver(_recordStore, _schemaCatalog);
            _productLookup.Clear();
            _productOptions = catalogResolver.LoadActiveSellableProducts()
                .Select(item =>
                {
                    var catalogItem = new ProductCatalogItem
                    {
                        Name = item.DisplayName,
                        Sku = item.Sku,
                        HsCode = item.HsCode,
                        Unit = item.Unit,
                        CostPrice = item.CostPrice
                    };
                    _productLookup[item.DisplayName] = catalogItem;
                    return item.DisplayName;
                })
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            _productLookup.Clear();
            _productOptions = [];
        }
    }

    private void SupplierComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isViewOnly)
        {
            return;
        }

        RefreshPendingPurchaseOrders();
    }

    private void SupplierComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isViewOnly)
        {
            return;
        }

        RefreshPendingPurchaseOrders();
    }

    private void RefreshPendingPurchaseOrders()
    {
        if (_isEditMode || _isViewOnly)
        {
            ConfigurePurchaseOrderComboForCurrentMode();
            return;
        }

        var supplier = SupplierComboBox.Text.Trim();
        var options = new List<PendingPurchaseOrderOption> { PendingPurchaseOrderOption.DirectPurchase };

        if (!string.IsNullOrWhiteSpace(supplier))
        {
            var pendingOrders = _purchaseOrderFulfillment.LoadPendingPurchaseOrders(supplier);
            options.AddRange(pendingOrders.Select(PendingPurchaseOrderOption.FromOrder));
            PurchaseOrderComboBox.IsEnabled = true;
        }
        else
        {
            PurchaseOrderComboBox.IsEnabled = false;
        }

        _pendingPurchaseOrderOptions = options;
        _suppressPurchaseOrderSelection = true;
        PurchaseOrderComboBox.ItemsSource = _pendingPurchaseOrderOptions;

        if (!string.IsNullOrWhiteSpace(_linkedPoNo))
        {
            var match = _pendingPurchaseOrderOptions.FirstOrDefault(option =>
                option.PoNo.Equals(_linkedPoNo, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                PurchaseOrderComboBox.SelectedItem = match;
            }
            else
            {
                ClearLinkedPurchaseOrder();
                PurchaseOrderComboBox.SelectedItem = PendingPurchaseOrderOption.DirectPurchase;
            }
        }
        else
        {
            PurchaseOrderComboBox.SelectedItem = PendingPurchaseOrderOption.DirectPurchase;
        }

        _suppressPurchaseOrderSelection = false;
    }

    private void ClearLinkedPurchaseOrder()
    {
        if (_linesLoadedFromOrder)
        {
            _lines.Clear();
            RefreshPurchaseItemsGrid();
            UpdateLineSummary();
            RecalculateTotals();
        }

        _linkedPoNo = string.Empty;
        _linesLoadedFromOrder = false;
    }

    private void ConfigurePurchaseOrderComboForCurrentMode()
    {
        if (_isEditMode || _isViewOnly)
        {
            PurchaseOrderComboBox.IsEnabled = false;
            if (string.IsNullOrWhiteSpace(_linkedPoNo))
            {
                PurchaseOrderComboBox.ItemsSource = new[] { PendingPurchaseOrderOption.DirectPurchase };
                PurchaseOrderComboBox.SelectedItem = PendingPurchaseOrderOption.DirectPurchase;
                return;
            }

            PurchaseOrderComboBox.ItemsSource = new[]
            {
                new PendingPurchaseOrderOption
                {
                    PoNo = _linkedPoNo,
                    DisplayText = _linkedPoNo
                }
            };
            PurchaseOrderComboBox.SelectedIndex = 0;
            return;
        }

        PurchaseOrderComboBox.IsEnabled = true;
        RefreshPendingPurchaseOrders();
    }

    private void PurchaseOrderComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_suppressPurchaseOrderSelection || _isViewOnly || _isEditMode)
        {
            return;
        }

        if (PurchaseOrderComboBox.SelectedItem is not PendingPurchaseOrderOption selected)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(selected.PoNo))
        {
            ClearLinkedPurchaseOrder();
            return;
        }

        if (selected.Details is null)
        {
            return;
        }

        ApplyPurchaseOrderSelection(selected.Details);
    }

    private void ApplyPurchaseOrderSelection(PendingPurchaseOrderItem order)
    {
        var purchaseNo = PurchaseNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            purchaseNo = _purchaseRecordService.GenerateNextPurchaseNo();
            PurchaseNoTextBox.Text = purchaseNo;
        }

        var remainingLines = _purchaseOrderFulfillment.GetRemainingLinesForConversion(order.PoNo, purchaseNo);
        if (remainingLines.Count == 0)
        {
            MessageBox.Show(
                this,
                $"Purchase Order {order.PoNo} has no remaining quantity to receive.",
                "Purchase Order",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            _suppressPurchaseOrderSelection = true;
            PurchaseOrderComboBox.SelectedItem = PendingPurchaseOrderOption.DirectPurchase;
            _suppressPurchaseOrderSelection = false;
            return;
        }

        _lines = remainingLines
            .Select((line, index) => CloneLineForPurchase(line, purchaseNo, index + 1))
            .ToList();
        _linesLoadedFromOrder = true;
        _linkedPoNo = order.PoNo;
        SupplierComboBox.Text = order.Supplier;

        ReferenceInvoiceTextBox.Text = string.IsNullOrWhiteSpace(order.ReferenceNo) ? order.PoNo : order.ReferenceNo;
        TermDaysTextBox.Text = string.IsNullOrWhiteSpace(order.TermsDays) ? "0" : order.TermsDays;
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation(
            string.IsNullOrWhiteSpace(order.Location) ? null : order.Location);
        DiscountTextBox.Text = order.Discount.ToString("0.00", CultureInfo.InvariantCulture);
        ShippingChargesTextBox.Text = order.Shipping.ToString("0.00", CultureInfo.InvariantCulture);
        NotesTextBox.Text = order.Notes;

        if (order.PoDate.HasValue)
        {
            PurchaseDatePicker.SelectedDate = order.PoDate.Value;
        }

        _isPaymentInitializing = true;
        AddPaymentCheckBox.IsChecked = true;
        _isPaymentInitializing = false;
        _isPaymentAmountManuallyEdited = false;
        PaymentReferenceNoTextBox.Text = order.PoNo;
        PaymentDatePicker.SelectedDate = PurchaseDatePicker.SelectedDate ?? DateTime.Today;
        UpdatePaymentInputState();

        RefreshPurchaseItemsGrid();
        UpdateLineSummary();
        RecalculateTotals();
    }

    private static DocumentLine CloneLineForPurchase(DocumentLine source, string purchaseNo, int lineNo)
    {
        return new DocumentLine
        {
            DocumentNo = purchaseNo,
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
            Warehouse = source.Warehouse
        };
    }

    private void SyncLinkedPurchaseOrderStatus(string purchaseNo)
    {
        if (string.IsNullOrWhiteSpace(_linkedPoNo))
        {
            return;
        }

        _purchaseOrderFulfillment.SyncPurchaseOrderStatus(_linkedPoNo, purchaseNo);
    }

    private static bool IsSupplierContact(DataRow row)
    {
        var contactType = row.Table.Columns.Contains("contactType")
            ? row["contactType"]?.ToString() ?? string.Empty
            : string.Empty;

        return contactType.Contains("supplier", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveContactName(DataRow row) => ContactPartyMatcher.ResolveBusinessDisplayName(row);

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "")
        => values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

    private static string GetStoredValue(IDictionary<string, string?> values, string key, string fallback = "")
        => values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

    private static DateTime? ParseDate(string text)
    {
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
            ? date
            : null;
    }

    private static void SelectComboByText(System.Windows.Controls.ComboBox combo, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        foreach (var item in combo.Items.OfType<System.Windows.Controls.ComboBoxItem>())
        {
            if (string.Equals(item.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private void PurchaseNoTextBox_OnTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_isPaymentInitializing || AddPaymentCheckBox.IsChecked != true)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(PaymentReferenceNoTextBox.Text))
        {
            PaymentReferenceNoTextBox.Text = PurchaseNoTextBox.Text.Trim();
        }
    }

    private void PurchaseDatePicker_OnSelectedDateChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isPaymentInitializing || AddPaymentCheckBox.IsChecked != true)
        {
            return;
        }

        if (!PaymentDatePicker.SelectedDate.HasValue)
        {
            PaymentDatePicker.SelectedDate = PurchaseDatePicker.SelectedDate ?? DateTime.Today;
        }
    }

    private void PaymentToggle_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isPaymentInitializing || _isPaymentLocked || _isViewOnly)
        {
            return;
        }

        UpdatePaymentInputState();
        if (AddPaymentCheckBox.IsChecked == true)
        {
            if (string.IsNullOrWhiteSpace(PaymentReferenceNoTextBox.Text))
            {
                PaymentReferenceNoTextBox.Text = PurchaseNoTextBox.Text.Trim();
            }

            if (!PaymentDatePicker.SelectedDate.HasValue)
            {
                PaymentDatePicker.SelectedDate = PurchaseDatePicker.SelectedDate ?? DateTime.Today;
            }

            if (!_isPaymentAmountManuallyEdited || ParseDecimal(PaymentAmountTextBox.Text) <= 0m)
            {
                SyncPaymentAmountToCurrentTotal();
            }
        }
        else
        {
            SetPaymentAmount(0m, false);
        }
    }

    private void PaymentAmountTextBox_OnTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_isPaymentInitializing || _suppressPaymentAmountTracking)
        {
            return;
        }

        _isPaymentAmountManuallyEdited = true;
    }

    private void UpdatePaymentInputState()
    {
        if (_isPaymentLocked || _isViewOnly)
        {
            AddPaymentCheckBox.IsEnabled = false;
            PaymentAmountTextBox.IsEnabled = false;
            PaymentMethodComboBox.IsEnabled = false;
            PaymentAccountComboBox.IsEnabled = false;
            PaymentReferenceNoTextBox.IsEnabled = false;
            PaymentDatePicker.IsEnabled = false;
            return;
        }

        var enabled = AddPaymentCheckBox.IsChecked == true;
        AddPaymentCheckBox.IsEnabled = true;
        PaymentAmountTextBox.IsEnabled = enabled;
        PaymentMethodComboBox.IsEnabled = enabled;
        PaymentAccountComboBox.IsEnabled = enabled;
        PaymentReferenceNoTextBox.IsEnabled = enabled;
        PaymentDatePicker.IsEnabled = enabled;
    }

    private void SetPaymentAmount(decimal amount, bool markManualEdit)
    {
        _suppressPaymentAmountTracking = true;
        PaymentAmountTextBox.Text = amount.ToString("0.00", CultureInfo.InvariantCulture);
        _suppressPaymentAmountTracking = false;
        _isPaymentAmountManuallyEdited = markManualEdit;
    }

    private void AddItemButton_OnClick(object sender, RoutedEventArgs e)
    {
        var purchaseNo = PurchaseNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            MessageBox.Show(this, "Enter Purchase No before adding items.", "Line Items", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _lines.Add(new DocumentLine
        {
            DocumentNo = purchaseNo,
            LineNo = _lines.Count + 1,
            Quantity = 1,
            UnitPrice = 0,
            UnitCost = 0,
            UnitName = "Pcs",
            Warehouse = LocationComboBox.Text.Trim()
        });
        _linesLoadedFromOrder = false;
        RefreshPurchaseItemsGrid();
        UpdateLineSummary();
        RecalculateTotals();
    }

    private void LoadLinesForCurrentDocument()
    {
        var purchaseNo = PurchaseNoTextBox.Text.Trim();
        _lines = string.IsNullOrWhiteSpace(purchaseNo)
            ? []
            : _lineStore.Load("purchase-lines.json", purchaseNo);
        RefreshPurchaseItemsGrid();
    }

    private void UpdateLineSummary()
    {
        if (_lines.Count == 0)
        {
            LineSummaryText.Text = "No items added.";
            return;
        }

        var totals = _calculationService.Calculate(_lines, 0, 0);
        LineSummaryText.Text = $"{_lines.Count} item(s), Qty {totals.TotalQuantity:0.##}, Subtotal {totals.Subtotal:0.00}";
    }

    private void RecalculateTotals()
    {
        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var lineTax = _lines.Sum(line => line.Quantity * line.UnitPrice * (line.GstRate / 100m));
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var customDuty = ParseDecimal(CustomDutyTextBox.Text);
        var additionalCustomDuty = ParseDecimal(AdditionalCustomDutyTextBox.Text);
        var regulatoryDuty = ParseDecimal(RegulatoryDutyTextBox.Text);
        var salesTax = ParseDecimal(SalesTaxTextBox.Text);
        var additionalSalesTax = ParseDecimal(AdditionalSalesTaxTextBox.Text);
        var incomeTax = ParseDecimal(IncomeTaxTextBox.Text);

        var total = subtotal - discount + shipping + customDuty + additionalCustomDuty + regulatoryDuty + salesTax + additionalSalesTax + incomeTax;
        if (total < 0)
        {
            total = 0;
        }

        if (SubtotalAmountText is not null)
        {
            SubtotalAmountText.Text = subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (TaxAmountText is not null)
        {
            TaxAmountText.Text = lineTax.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (TotalAmountText is not null)
        {
            TotalAmountText.Text = $"Total Amount: {total:0.00}";
        }

        if (!_isPaymentLocked &&
            !_isViewOnly &&
            AddPaymentCheckBox.IsChecked == true &&
            (!_isPaymentAmountManuallyEdited || ParseDecimal(PaymentAmountTextBox.Text) <= 0m))
        {
            SetPaymentAmount(total, false);
        }
    }

    private void RefreshPurchaseItemsGrid() =>
        DataGridRefreshHelper.BindAndRefresh(PurchaseItemsGrid, _lines);

    private void SchedulePurchaseItemsGridRefresh() =>
        DataGridRefreshHelper.ScheduleRefresh(PurchaseItemsGrid, _lines, Dispatcher);

    private void PurchaseItemsGrid_OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is DataGridCell cell && !cell.IsEditing && !cell.IsReadOnly)
        {
            PurchaseItemsGrid.BeginEdit(e);
        }
    }

    private void PurchaseItemsGrid_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (VisualTreeUtilities.FindAncestor<DataGridColumnHeader>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        // Let delete / action buttons receive the click.
        if (VisualTreeUtilities.FindAncestor<System.Windows.Controls.Button>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        if (VisualTreeUtilities.FindAncestor<System.Windows.Controls.ComboBox>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        var cell = VisualTreeUtilities.FindAncestor<DataGridCell>(e.OriginalSource as DependencyObject);
        if (cell != null && !cell.IsEditing && !cell.IsReadOnly)
        {
            PurchaseItemsGrid.CurrentCell = new DataGridCellInfo(cell.DataContext, cell.Column);
            PurchaseItemsGrid.BeginEdit(e);
            e.Handled = true;
        }
    }

    private void PurchaseItemsGrid_OnCellEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Cancel)
        {
            return;
        }

        if (e.EditingElement is System.Windows.Controls.ComboBox combo &&
            e.Row.Item is DocumentLine line &&
            string.Equals(e.Column.Header?.ToString(), "Product", StringComparison.OrdinalIgnoreCase))
        {
            combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
            ApplyProductText(line, combo.Text);
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            NormalizeLineNumbers();
            UpdateLineSummary();
            RecalculateTotals();
            DataGridRefreshHelper.CommitEditAndRefresh(PurchaseItemsGrid, _lines);
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void ProductComboBox_OnDropDownClosed(object sender, EventArgs e)
    {
        ApplySelectedProduct(sender, endEdit: true);
    }

    private void ProductComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || !combo.IsDropDownOpen)
        {
            return;
        }

        // Populate line data while dropdown is open; commit/refresh after it closes.
        ApplySelectedProduct(combo, endEdit: false);
    }

    private void ProductComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (combo.IsDropDownOpen || combo.IsKeyboardFocusWithin)
            {
                return;
            }

            ApplySelectedProduct(combo, endEdit: true);
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void ExpiryDatePicker_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.DatePicker picker ||
            picker.DataContext is not DocumentLine line)
        {
            return;
        }

        picker.SelectedDate = ParseDate(line.ExpiryDate ?? string.Empty);
    }

    private void ExpiryDatePicker_OnSelectedDateChanged(object? sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.DatePicker picker ||
            picker.DataContext is not DocumentLine line)
        {
            return;
        }

        line.ExpiryDate = picker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        UpdateLineSummary();
        RecalculateTotals();
        SchedulePurchaseItemsGridRefresh();
    }

    private void ApplySelectedProduct(object sender, bool endEdit)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not DocumentLine line)
        {
            return;
        }

        if (combo.SelectedItem is null && string.IsNullOrWhiteSpace(combo.Text))
        {
            return;
        }

        combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
        ApplyProductText(line, combo.Text);
        NormalizeLineNumbers();
        UpdateLineSummary();
        RecalculateTotals();

        if (!endEdit)
        {
            return;
        }

        // Exit product cell edit and refresh so HS Code / Unit / Rate show immediately.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            DataGridRefreshHelper.CommitEditAndRefresh(PurchaseItemsGrid, _lines);
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void ApplyProductText(DocumentLine line, string? text)
    {
        var selectedName = text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(selectedName))
        {
            return;
        }

        line.ProductName = selectedName;
        if (!_productLookup.TryGetValue(selectedName, out var product))
        {
            return;
        }

        line.ProductName = product.Name;
        line.Sku = product.Sku;
        line.HsCode = product.HsCode;
        if (!string.IsNullOrWhiteSpace(product.Unit))
        {
            line.UnitName = product.Unit;
        }

        if (line.UnitPrice <= 0 && product.CostPrice > 0)
        {
            line.UnitPrice = product.CostPrice;
        }

        if (line.UnitCost <= 0 && product.CostPrice > 0)
        {
            line.UnitCost = product.CostPrice;
        }
    }

    private void RemovePurchaseItemButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || button.DataContext is not DocumentLine line)
        {
            return;
        }

        // Purchase lines are a List (not ObservableCollection). Must end edit + refresh
        // or the grid stays stuck on the deleted/stale row.
        DataGridRefreshHelper.EndEditTransaction(PurchaseItemsGrid, _lines);
        _lines.Remove(line);
        NormalizeLineNumbers();
        DataGridRefreshHelper.CommitEditAndRefresh(PurchaseItemsGrid, _lines);
        UpdateLineSummary();
        RecalculateTotals();
    }

    private void NormalizeLineSkus(string defaultWarehouse)
    {
        foreach (var line in _lines)
        {
            if (string.IsNullOrWhiteSpace(line.Sku) && !string.IsNullOrWhiteSpace(line.ProductName))
            {
                if (_productLookup.TryGetValue(line.ProductName, out var product))
                {
                    line.Sku = product.Sku;
                }
            }

            if (string.IsNullOrWhiteSpace(line.Warehouse))
            {
                line.Warehouse = defaultWarehouse;
            }
        }
    }

    private string ResolveStoredLocationText(string? preferred)
    {
        var explicitLocation = preferred?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(explicitLocation))
        {
            return explicitLocation;
        }

        return _locationLookup.ResolveDefaultLocation();
    }

    private void NormalizeLineNumbers()
    {
        var purchaseNo = PurchaseNoTextBox.Text.Trim();
        for (var index = 0; index < _lines.Count; index++)
        {
            _lines[index].LineNo = index + 1;
            if (!string.IsNullOrWhiteSpace(purchaseNo))
            {
                _lines[index].DocumentNo = purchaseNo;
            }
        }
    }

    private void ChargeInputs_OnTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        RecalculateTotals();
    }

    private static decimal ParseDecimal(string? text)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }

    private void SyncPaymentAmountToCurrentTotal()
    {
        if (_isPaymentLocked || _isViewOnly)
        {
            return;
        }

        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var customDuty = ParseDecimal(CustomDutyTextBox.Text);
        var additionalCustomDuty = ParseDecimal(AdditionalCustomDutyTextBox.Text);
        var regulatoryDuty = ParseDecimal(RegulatoryDutyTextBox.Text);
        var salesTax = ParseDecimal(SalesTaxTextBox.Text);
        var additionalSalesTax = ParseDecimal(AdditionalSalesTaxTextBox.Text);
        var incomeTax = ParseDecimal(IncomeTaxTextBox.Text);

        var total = subtotal - discount + shipping + customDuty + additionalCustomDuty + regulatoryDuty + salesTax + additionalSalesTax + incomeTax;
        if (total < 0)
        {
            total = 0;
        }

        SetPaymentAmount(total, false);
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var supplier = SupplierComboBox.Text.Trim();
        var location = LocationComboBox.Text.Trim();
        var purchaseNo = _isEditMode
            ? PurchaseNoTextBox.Text.Trim()
            : _purchaseRecordService.EnsureNewPurchaseNo(PurchaseNoTextBox.Text.Trim());
        if (!_isEditMode)
        {
            PurchaseNoTextBox.Text = purchaseNo;
            foreach (var line in _lines)
            {
                line.DocumentNo = purchaseNo;
            }
        }

        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            MessageBox.Show(this, "Purchase No is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(supplier))
        {
            MessageBox.Show(this, "Supplier is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(location))
        {
            MessageBox.Show(this, "Location is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_isEditMode && _lines.Count == 0)
        {
            _lines = _lineStore.Load("purchase-lines.json", purchaseNo);
        }

        if (!string.IsNullOrWhiteSpace(_linkedPoNo))
        {
            var excludePurchaseNo = _isEditMode ? purchaseNo : null;
            var validationError = _purchaseOrderFulfillment.ValidateReceiptQuantities(_linkedPoNo, _lines, excludePurchaseNo);
            if (!string.IsNullOrWhiteSpace(validationError))
            {
                MessageBox.Show(this, validationError, "Purchase Order Limit", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        NormalizeLineNumbers();
        NormalizeLineSkus(location);
        var missingSkuLine = _lines.FirstOrDefault(line =>
            line.Quantity > 0 && string.IsNullOrWhiteSpace(line.Sku));
        if (missingSkuLine is not null)
        {
            MessageBox.Show(
                this,
                $"Line {missingSkuLine.LineNo} ({missingSkuLine.ProductName}) has no SKU. Select the product from the catalog list.",
                "Validation",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var customDuty = ParseDecimal(CustomDutyTextBox.Text);
        var additionalCustomDuty = ParseDecimal(AdditionalCustomDutyTextBox.Text);
        var regulatoryDuty = ParseDecimal(RegulatoryDutyTextBox.Text);
        var salesTax = ParseDecimal(SalesTaxTextBox.Text);
        var additionalSalesTax = ParseDecimal(AdditionalSalesTaxTextBox.Text);
        var incomeTax = ParseDecimal(IncomeTaxTextBox.Text);

        var total = subtotal - discount + shipping + customDuty + additionalCustomDuty + regulatoryDuty + salesTax + additionalSalesTax + incomeTax;
        if (total < 0)
        {
            total = 0;
        }

        var qty = _lines.Sum(line => line.Quantity);
        var first = _lines.FirstOrDefault();

        Values["purchaseNo"] = purchaseNo;
        Values["supplier"] = supplier;
        Values["referenceInvoiceNo"] = ReferenceInvoiceTextBox.Text.Trim();
        Values["purchaseDate"] = TransactionDateTimeHelper.ToStorageFromDatePicker(
            PurchaseDatePicker.SelectedDate,
            TransactionDateTimeHelper.TryParseNullable(GetStoredValue(Values, "purchaseDate")));
        Values["termDays"] = TermDaysTextBox.Text.Trim();
        Values["warehouse"] = location;
        Values["purchaseOrderNo"] = _linkedPoNo.Trim();
        Values["status"] = (StatusCombo.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString() ?? DefaultCreateStatus;

        Values["discount"] = discount.ToString("0.00", CultureInfo.InvariantCulture);
        Values["shippingCharges"] = shipping.ToString("0.00", CultureInfo.InvariantCulture);
        Values["customDuty"] = customDuty.ToString("0.00", CultureInfo.InvariantCulture);
        Values["additionalCustomDuty"] = additionalCustomDuty.ToString("0.00", CultureInfo.InvariantCulture);
        Values["regulatoryDuty"] = regulatoryDuty.ToString("0.00", CultureInfo.InvariantCulture);
        Values["salesTax"] = salesTax.ToString("0.00", CultureInfo.InvariantCulture);
        Values["additionalSalesTax"] = additionalSalesTax.ToString("0.00", CultureInfo.InvariantCulture);
        Values["incomeTax"] = incomeTax.ToString("0.00", CultureInfo.InvariantCulture);

        var addPayment = AddPaymentCheckBox.IsChecked == true;
        var paymentAmount = addPayment ? ParseDecimal(PaymentAmountTextBox.Text) : 0m;
        if (!_isPaymentLocked)
        {
            if (addPayment && paymentAmount <= 0m && total > 0m)
            {
                paymentAmount = total;
                SetPaymentAmount(paymentAmount, false);
            }

            if (total > 0m && paymentAmount > total)
            {
                paymentAmount = total;
                SetPaymentAmount(paymentAmount, true);
            }
        }

        var paymentMethod = addPayment
            ? string.IsNullOrWhiteSpace(PaymentMethodComboBox.Text) ? "Cash" : PaymentMethodComboBox.Text.Trim()
            : string.Empty;
        var paymentAccount = addPayment
            ? PaymentAccountComboBox.SelectedItem?.ToString()?.Trim() ?? string.Empty
            : string.Empty;
        if (addPayment && PaymentAccountLookupService.IsPlaceholderAccount(paymentAccount))
        {
            paymentAccount = string.Empty;
        }
        var paymentReferenceNo = addPayment
            ? string.IsNullOrWhiteSpace(PaymentReferenceNoTextBox.Text) ? purchaseNo : PaymentReferenceNoTextBox.Text.Trim()
            : string.Empty;
        var paymentDate = addPayment
            ? TransactionDateTimeHelper.ToStorageFromDatePicker(
                PaymentDatePicker.SelectedDate ?? PurchaseDatePicker.SelectedDate,
                TransactionDateTimeHelper.TryParseNullable(GetStoredValue(Values, "paymentDate")))
            : string.Empty;

        Values["addPayment"] = addPayment ? "true" : "false";
        Values["paymentAmount"] = paymentAmount.ToString("0.00", CultureInfo.InvariantCulture);
        Values["paymentMethod"] = paymentMethod;
        Values["paymentAccount"] = addPayment
            ? PaymentAccountLookupService.ExtractAccountName(
                PaymentAccountComboBox.SelectedItem?.ToString() ?? PaymentAccountComboBox.Text.Trim())
            : string.Empty;
        Values["paymentReferenceNo"] = paymentReferenceNo;
        Values["paymentDate"] = paymentDate;
        Values["advancePaymentId"] = string.Empty;
        Values["notes"] = NotesTextBox.Text.Trim();

        Values["subtotal"] = subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        Values["taxAmount"] = (salesTax + additionalSalesTax).ToString("0.00", CultureInfo.InvariantCulture);
        Values["taxPercent"] = "0";
        Values["grandTotal"] = total.ToString("0.00", CultureInfo.InvariantCulture);
        Values["quantity"] = qty.ToString("0.##", CultureInfo.InvariantCulture);
        Values["lineItemsCount"] = _lines.Count.ToString(CultureInfo.InvariantCulture);
        Values["paymentStatus"] = paymentAmount >= total && total > 0
            ? "Paid"
            : paymentAmount > 0
                ? "Partial"
                : "Unpaid";

        if (_isPaymentLocked && _lockedPaymentSnapshot is not null)
        {
            foreach (var pair in _lockedPaymentSnapshot)
            {
                Values[pair.Key] = pair.Value;
            }
        }
        var existingPostingStatus = GetStoredValue(Values, "postingStatus", "Draft");
        Values["postingStatus"] = existingPostingStatus.Equals("Posted", StringComparison.OrdinalIgnoreCase)
            ? "Posted"
            : "Draft";

        if (first is not null)
        {
            Values["sku"] = first.Sku;
            Values["productName"] = first.ProductName;
            Values["unitCost"] = first.UnitCost.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (_isEditMode)
        {
            Values["updatedOn"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        _lineStore.Save("purchase-lines.json", purchaseNo, _lines);
        SyncLinkedPurchaseOrderStatus(purchaseNo);

        var successMessage = _isEditMode
            ? $"Purchase {purchaseNo} updated successfully. It is available in All Purchases list."
            : string.IsNullOrWhiteSpace(_linkedPoNo)
                ? $"Purchase {purchaseNo} created successfully. It is now available in All Purchases list."
                : $"Purchase {purchaseNo} created successfully from PO {_linkedPoNo}. It is now available in All Purchases list.";
        WizardUiTestContext.ShowInformationIfAllowed(this, successMessage, "Purchase Saved");

        this.CloseWithResult(true);
    }

    private sealed class ProductCatalogItem
    {
        public string Name { get; init; } = string.Empty;
        public string Sku { get; init; } = string.Empty;
        public string HsCode { get; init; } = string.Empty;
        public string Unit { get; init; } = string.Empty;
        public decimal CostPrice { get; init; }
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }

    private void PrintDocumentButton_OnClick(object sender, RoutedEventArgs e) =>
        ErpDocumentPrintService.Print(this, BuildPrintModel());

    private void SavePdfButton_OnClick(object sender, RoutedEventArgs e) =>
        ErpDocumentPrintService.ExportPdf(this, BuildPrintModel());

    private ErpDocumentPrintModel BuildPrintModel()
    {
        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var customDuty = ParseDecimal(CustomDutyTextBox.Text);
        var additionalCustomDuty = ParseDecimal(AdditionalCustomDutyTextBox.Text);
        var regulatoryDuty = ParseDecimal(RegulatoryDutyTextBox.Text);
        var salesTax = ParseDecimal(SalesTaxTextBox.Text);
        var additionalSalesTax = ParseDecimal(AdditionalSalesTaxTextBox.Text);
        var incomeTax = ParseDecimal(IncomeTaxTextBox.Text);
        var total = subtotal - discount + shipping + customDuty + additionalCustomDuty + regulatoryDuty + salesTax + additionalSalesTax + incomeTax;
        if (total < 0)
        {
            total = 0;
        }

        var amountLines = new List<ErpDocumentPrintAmountLine>();
        if (discount > 0)
        {
            amountLines.Add(new ErpDocumentPrintAmountLine { Label = "Discount", Value = discount.ToString("0.00", CultureInfo.InvariantCulture) });
        }

        if (shipping > 0)
        {
            amountLines.Add(new ErpDocumentPrintAmountLine { Label = "Shipping", Value = shipping.ToString("0.00", CultureInfo.InvariantCulture) });
        }

        if (customDuty > 0)
        {
            amountLines.Add(new ErpDocumentPrintAmountLine { Label = "Custom Duty", Value = customDuty.ToString("0.00", CultureInfo.InvariantCulture) });
        }

        if (additionalCustomDuty > 0)
        {
            amountLines.Add(new ErpDocumentPrintAmountLine { Label = "Add. Custom Duty", Value = additionalCustomDuty.ToString("0.00", CultureInfo.InvariantCulture) });
        }

        if (regulatoryDuty > 0)
        {
            amountLines.Add(new ErpDocumentPrintAmountLine { Label = "Regulatory Duty", Value = regulatoryDuty.ToString("0.00", CultureInfo.InvariantCulture) });
        }

        if (salesTax > 0)
        {
            amountLines.Add(new ErpDocumentPrintAmountLine { Label = "Sales Tax", Value = salesTax.ToString("0.00", CultureInfo.InvariantCulture) });
        }

        if (additionalSalesTax > 0)
        {
            amountLines.Add(new ErpDocumentPrintAmountLine { Label = "Add. Sales Tax", Value = additionalSalesTax.ToString("0.00", CultureInfo.InvariantCulture) });
        }

        if (incomeTax > 0)
        {
            amountLines.Add(new ErpDocumentPrintAmountLine { Label = "Income Tax", Value = incomeTax.ToString("0.00", CultureInfo.InvariantCulture) });
        }

        amountLines.Add(new ErpDocumentPrintAmountLine
        {
            Label = "Grand Total",
            Value = total.ToString("0.00", CultureInfo.InvariantCulture),
            IsGrandTotal = true
        });

        var company = new CompanyProfileService(_recordStore, _schemaCatalog).Load();
        var termDays = ParseDecimal(TermDaysTextBox.Text);
        var purchaseDate = PurchaseDatePicker.SelectedDate ?? DateTime.Today;
        var dueDate = purchaseDate.AddDays((double)termDays);
        var paidAmount = ParseDecimal(PaymentAmountTextBox.Text);
        if (paidAmount > total)
        {
            paidAmount = total;
        }

        var balanceDue = Math.Max(0, total - paidAmount);
        var paymentStatus = paidAmount >= total && total > 0
            ? "Paid"
            : paidAmount > 0
                ? "Partial"
                : "Unpaid";
        var supplierName = SupplierComboBox.Text.Trim();
        var currencyCode = string.IsNullOrWhiteSpace(company.CurrencyCode) ? "PKR" : company.CurrencyCode;
        var taxTotal = customDuty + additionalCustomDuty + regulatoryDuty + salesTax + additionalSalesTax + incomeTax;

        return new ErpDocumentPrintModel
        {
            Layout = ErpDocumentPrintLayouts.PurchaseInvoice,
            DocumentTitle = "Purchase Invoice",
            DocumentNumber = PurchaseNoTextBox.Text.Trim(),
            PartyLabel = "Supplier",
            PartyName = supplierName,
            PartyAccount = ResolveSupplierAccount(supplierName),
            ReferenceNumber = ReferenceInvoiceTextBox.Text.Trim(),
            CompanyName = company.CompanyName,
            CompanyAddress = company.Address,
            CurrencyCode = currencyCode,
            InvoiceDateDisplay = FormatInvoicePrintDate(purchaseDate),
            DueDateDisplay = FormatInvoicePrintDate(dueDate),
            PaymentTermsDisplay = $"{termDays:0} Days",
            PaymentStatus = paymentStatus,
            SubtotalAmount = subtotal,
            TaxAmount = taxTotal,
            DiscountAmount = discount,
            ShippingAmount = shipping,
            GrandTotalAmount = total,
            PaidAmount = paidAmount,
            BalanceDueAmount = balanceDue,
            AmountInWords = AmountInWordsFormatter.Format(total, currencyCode),
            Lines = _lines.ToList(),
            AmountLines = amountLines,
            Notes = NotesTextBox.Text.Trim()
        };
    }

    private string ResolveSupplierAccount(string supplierName)
    {
        if (string.IsNullOrWhiteSpace(supplierName))
        {
            return string.Empty;
        }

        try
        {
            var contactsSchema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
            var contactsTable = _recordStore.Load(contactsSchema);
            var row = contactsTable.Rows.Cast<DataRow>()
                .FirstOrDefault(contact =>
                    string.Equals(ReadRowText(contact, "contactName"), supplierName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ReadRowText(contact, "businessName"), supplierName, StringComparison.OrdinalIgnoreCase));
            return row is null ? string.Empty : ReadRowText(row, "contactCode");
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string ReadRowText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }

    private static string FormatInvoicePrintDate(DateTime date) =>
        date.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture);
}
