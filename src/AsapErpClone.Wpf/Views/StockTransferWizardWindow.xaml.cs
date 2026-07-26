using System.Data;
using System.Globalization;
using System.Windows;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class StockTransferWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly bool _isViewOnly;
    private readonly StockMovementLineStore _lineStore;
    private readonly ErpWorkflowService _workflowService;
    private readonly JsonRecordStore _recordStore;
    private readonly LocationLookupService _locationLookup;

    private readonly Dictionary<string, ProductCatalogItem> _productLookup = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _productOptions = [];
    private List<StockTransferLine> _lines = [];
    private string _postingStatus = "Draft";

    public StockTransferWizardWindow(
        bool isEditMode,
        StockMovementLineStore lineStore,
        ErpWorkflowService workflowService,
        IDictionary<string, string>? initialValues = null,
        bool isViewOnly = false)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _isViewOnly = isViewOnly;
        _lineStore = lineStore;
        _workflowService = workflowService;
        _recordStore = new JsonRecordStore("AsapErpClone");
        _locationLookup = new LocationLookupService(_recordStore);

        HeaderTitleText.Text = isViewOnly
            ? "View Stock Transfer"
            : isEditMode
                ? "Edit Stock Transfer"
                : "Create Stock Transfer";
        Title = HeaderTitleText.Text;
        SaveButton.Content = isViewOnly
            ? "Close"
            : isEditMode
                ? "Update Transfer"
                : "Save Transfer";

        LoadLocationOptions();
        LoadProductOptions();
        ApplyDefaults();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }

        if (_isEditMode || _isViewOnly)
        {
            LoadLinesForCurrentDocument();
        }

        RefreshGrid();
        UpdateLineSummary();

        if (_isViewOnly)
        {
            ApplyViewOnlyMode();
        }
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> ProductOptions => _productOptions;

    private void ApplyDefaults()
    {
        if (string.IsNullOrWhiteSpace(TransferNoTextBox.Text))
        {
            TransferNoTextBox.Text = $"TRF-{DateTime.Today:yyyy}-{DateTime.Now:HHmmss}";
        }

        TransferDatePicker.SelectedDate ??= DateTime.Today;
        ShippingChargesTextBox.Text = string.IsNullOrWhiteSpace(ShippingChargesTextBox.Text) ? "0" : ShippingChargesTextBox.Text;
        FromLocationComboBox.Text = ResolveStoredLocationText(FromLocationComboBox.Text);
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        TransferNoTextBox.Text = GetValue(values, "transferNo");
        FromLocationComboBox.Text = ResolveStoredLocationText(GetValue(values, "fromLocation"));
        ToLocationComboBox.Text = ResolveStoredLocationText(GetValue(values, "toLocation"));
        TransferDatePicker.SelectedDate = ParseDate(GetValue(values, "transferDate")) ?? DateTime.Today;
        ExpectedDatePicker.SelectedDate = ParseDate(GetValue(values, "expectedDate"));
        ShippingChargesTextBox.Text = GetValue(values, "shippingCharges", "0");
        NotesTextBox.Text = GetValue(values, "notes");
        _postingStatus = GetValue(values, "postingStatus", "Draft");
    }

    private void LoadLinesForCurrentDocument()
    {
        var transferNo = TransferNoTextBox.Text.Trim();
        _lines = string.IsNullOrWhiteSpace(transferNo)
            ? []
            : _lineStore.LoadTransferLines(transferNo);
        NormalizeLineNumbers();
        UpdateAvailableQuantities();
    }

    private void LoadLocationOptions()
    {
        var locations = _locationLookup.LoadActiveLocationNames();
        FromLocationComboBox.ItemsSource = locations;
        ToLocationComboBox.ItemsSource = locations;
    }

    private void LoadProductOptions()
    {
        try
        {
            var schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
            var catalogResolver = new ProductCatalogResolver(_recordStore, schemaCatalog);
            _productLookup.Clear();
            _productOptions = catalogResolver.LoadActiveSellableProducts()
                .Select(item =>
                {
                    var catalogItem = new ProductCatalogItem
                    {
                        Name = item.DisplayName,
                        Sku = item.Sku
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

    private void AddItemButton_OnClick(object sender, RoutedEventArgs e)
    {
        var transferNo = TransferNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(transferNo))
        {
            MessageBox.Show(this, "Transfer No is required before adding items.", "Stock Transfer", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _lines.Add(new StockTransferLine
        {
            DocumentNo = transferNo,
            LineNo = _lines.Count + 1,
            TransferQuantity = 0
        });

        RefreshGrid();
        UpdateLineSummary();
    }

    private void RemoveLineButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || button.DataContext is not StockTransferLine line)
        {
            return;
        }

        _lines.Remove(line);
        NormalizeLineNumbers();
        RefreshGrid();
        UpdateLineSummary();
    }

    private void FromLocationComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        UpdateAvailableQuantities();
    }

    private void FromLocationComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        UpdateAvailableQuantities();
    }

    private void TransferItemsGrid_OnCellEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
    {
        if (e.EditingElement is System.Windows.Controls.ComboBox combo && e.Row.Item is StockTransferLine line)
        {
            combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
            ApplyProductText(line, combo.Text);
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            NormalizeLineNumbers();
            UpdateLineSummary();
            ScheduleGridRefresh();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void ProductComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        ApplySelectedProduct(sender);
    }

    private void ProductComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        ApplySelectedProduct(sender);
    }

    private void ApplySelectedProduct(object sender)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not StockTransferLine line)
        {
            return;
        }

        combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
        ApplyProductText(line, combo.Text);
        UpdateLineSummary();
        ScheduleGridRefresh();
    }

    private void ApplyProductText(StockTransferLine line, string? text)
    {
        var selectedName = text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(selectedName))
        {
            return;
        }

        line.ProductName = selectedName;
        if (_productLookup.TryGetValue(selectedName, out var product))
        {
            line.Sku = product.Sku;
        }

        line.AvailableQuantity = ResolveAvailableQuantity(line.Sku, line.ProductName, FromLocationComboBox.Text.Trim());
    }

    private void UpdateAvailableQuantities()
    {
        var fromLocation = FromLocationComboBox.Text.Trim();
        foreach (var line in _lines)
        {
            line.AvailableQuantity = ResolveAvailableQuantity(line.Sku, line.ProductName, fromLocation);
        }

        RefreshGrid();
        UpdateLineSummary();
    }

    private decimal ResolveAvailableQuantity(string sku, string productName, string location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return 0m;
        }

        try
        {
            var stockTable = _recordStore.Load(BuildStockSchema());
            foreach (DataRow row in stockTable.Rows)
            {
                var rowLocation = row.Table.Columns.Contains("location") ? row["location"]?.ToString()?.Trim() ?? string.Empty : string.Empty;
                if (!rowLocation.Equals(location, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var rowSku = row.Table.Columns.Contains("sku") ? row["sku"]?.ToString()?.Trim() ?? string.Empty : string.Empty;
                var rowProduct = row.Table.Columns.Contains("productName") ? row["productName"]?.ToString()?.Trim() ?? string.Empty : string.Empty;

                var matchesSku = !string.IsNullOrWhiteSpace(sku) && rowSku.Equals(sku, StringComparison.OrdinalIgnoreCase);
                var matchesName = string.IsNullOrWhiteSpace(sku) &&
                                  !string.IsNullOrWhiteSpace(productName) &&
                                  rowProduct.Equals(productName, StringComparison.OrdinalIgnoreCase);
                if (!matchesSku && !matchesName)
                {
                    continue;
                }

                return ParseDecimal(row.Table.Columns.Contains("quantity") ? row["quantity"]?.ToString() : "0");
            }
        }
        catch
        {
            return 0m;
        }

        return 0m;
    }

    private void NormalizeLineNumbers()
    {
        var transferNo = TransferNoTextBox.Text.Trim();
        for (var index = 0; index < _lines.Count; index++)
        {
            _lines[index].LineNo = index + 1;
            if (!string.IsNullOrWhiteSpace(transferNo))
            {
                _lines[index].DocumentNo = transferNo;
            }
        }
    }

    private void RefreshGrid() =>
        DataGridRefreshHelper.BindAndRefresh(TransferItemsGrid, _lines);

    private void ScheduleGridRefresh() =>
        DataGridRefreshHelper.ScheduleRefresh(TransferItemsGrid, _lines, Dispatcher);

    private void UpdateLineSummary()
    {
        if (_lines.Count == 0)
        {
            LineSummaryText.Text = "No items added.";
            return;
        }

        var totalQty = _lines.Sum(line => line.TransferQuantity);
        LineSummaryText.Text = $"{_lines.Count} item(s), Transfer Qty {totalQty:0.##}";
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isViewOnly)
        {
            this.CloseWithResult(false);
            return;
        }

        var transferNo = TransferNoTextBox.Text.Trim();
        var fromLocation = _locationLookup.CanonicalizeLocation(FromLocationComboBox.Text.Trim());
        var toLocation = _locationLookup.CanonicalizeLocation(ToLocationComboBox.Text.Trim());
        var shippingCharges = ParseDecimal(ShippingChargesTextBox.Text);

        if (string.IsNullOrWhiteSpace(transferNo))
        {
            MessageBox.Show(this, "Transfer No is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(fromLocation))
        {
            MessageBox.Show(this, "From Location is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(toLocation))
        {
            MessageBox.Show(this, "To Location is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (fromLocation.Equals(toLocation, StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "From and To location cannot be the same.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_lines.Count == 0)
        {
            MessageBox.Show(this, "Add at least one transfer item.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_isEditMode && _postingStatus.Equals("Posted", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Posted stock transfers cannot be edited.", "Stock Transfer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        NormalizeLineNumbers();
        foreach (var line in _lines)
        {
            if (string.IsNullOrWhiteSpace(line.ProductName))
            {
                MessageBox.Show(this, "Each row must have a product.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (line.TransferQuantity <= 0)
            {
                MessageBox.Show(this, "Transfer quantity must be greater than zero.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        try
        {
            _workflowService.ApplyStockTransfer(
                transferNo,
                fromLocation,
                toLocation,
                _lines,
                TransferDatePicker.SelectedDate ?? DateTime.Today);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Stock Transfer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _lineStore.SaveTransferLines(transferNo, _lines);

        var first = _lines[0];
        Values["transferNo"] = transferNo;
        Values["transferDate"] = (TransferDatePicker.SelectedDate ?? DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Values["expectedDate"] = ExpectedDatePicker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        Values["fromLocation"] = fromLocation;
        Values["toLocation"] = toLocation;
        Values["shippingCharges"] = shippingCharges.ToString("0.00", CultureInfo.InvariantCulture);
        Values["sku"] = first.Sku;
        Values["productName"] = first.ProductName;
        Values["availableQty"] = first.AvailableQuantity.ToString("0.##", CultureInfo.InvariantCulture);
        Values["transferQty"] = _lines.Sum(line => line.TransferQuantity).ToString("0.##", CultureInfo.InvariantCulture);
        Values["lineItemsCount"] = _lines.Count.ToString(CultureInfo.InvariantCulture);
        Values["postingStatus"] = "Posted";
        Values["status"] = "Completed";
        Values["notes"] = NotesTextBox.Text.Trim();

        this.CloseWithResult(true);
    }

    private void ApplyViewOnlyMode()
    {
        SaveButton.Click -= SaveButton_OnClick;
        SaveButton.Click += (_, _) => this.CloseWithResult(false);
        CancelButton.Visibility = Visibility.Collapsed;

        foreach (var child in EnumerateInputControls(this))
        {
            if (ReferenceEquals(child, SaveButton))
            {
                continue;
            }

            child.IsEnabled = false;
        }
    }

    private static IEnumerable<System.Windows.Controls.Control> EnumerateInputControls(DependencyObject parent)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is System.Windows.Controls.Control control)
            {
                yield return control;
            }

            foreach (var nested in EnumerateInputControls(child))
            {
                yield return nested;
            }
        }
    }

    private static ModuleSchema BuildProductsSchema() => new()
    {
        Id = "products-list",
        Title = "Products",
        StorageFile = "products.json",
        Fields =
        [
            new FieldSchema { Key = "name", Label = "Name" },
            new FieldSchema { Key = "sku", Label = "SKU" }
        ]
    };

    private static ModuleSchema BuildStockSchema() => new()
    {
        Id = "stock-levels",
        Title = "Stock Levels",
        StorageFile = "stock-levels.json",
        Fields =
        [
            new FieldSchema { Key = "sku", Label = "SKU" },
            new FieldSchema { Key = "productName", Label = "Product" },
            new FieldSchema { Key = "location", Label = "Location" },
            new FieldSchema { Key = "quantity", Label = "Quantity" }
        ]
    };

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "") =>
        values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

    private static DateTime? ParseDate(string text)
    {
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed)
            ? parsed
            : null;
    }

    private static decimal ParseDecimal(string? text)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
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

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }

    private sealed class ProductCatalogItem
    {
        public string Name { get; init; } = string.Empty;
        public string Sku { get; init; } = string.Empty;
    }
}
