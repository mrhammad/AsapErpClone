using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class StockAdjustmentWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly bool _isViewOnly;
    private readonly StockMovementLineStore _lineStore;
    private readonly ErpWorkflowService _workflowService;
    private readonly JsonRecordStore _recordStore;

    private readonly Dictionary<string, ProductCatalogItem> _productLookup = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _productOptions = [];
    private List<StockAdjustmentLine> _lines = [];
    private string _postingStatus = "Draft";
    private string _status = "Completed";

    public StockAdjustmentWizardWindow(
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

        HeaderTitleText.Text = isViewOnly
            ? "View Stock Adjustment"
            : isEditMode
                ? "Edit Stock Adjustment"
                : "Create Stock Adjustment";
        SaveButton.Content = isViewOnly
            ? "Close"
            : isEditMode
                ? "Update Adjustment"
                : "Save Adjustment";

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
        if (string.IsNullOrWhiteSpace(AdjustmentNoTextBox.Text))
        {
            AdjustmentNoTextBox.Text = $"ADJ-{DateTime.Today:yyyy}-{DateTime.Now:HHmmss}";
        }

        if (AdjustmentDatePicker.SelectedDate is null)
        {
            AdjustmentDatePicker.SelectedDate = DateTime.Today;
        }

        LocationComboBox.Text = new LocationLookupService(_recordStore)
            .ResolveDefaultLocation(LocationComboBox.Text);

        if (AdjustmentTypeComboBox.SelectedItem is null && AdjustmentTypeComboBox.Items.Count > 0)
        {
            AdjustmentTypeComboBox.SelectedIndex = 0;
        }
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        AdjustmentNoTextBox.Text = GetValue(values, "adjustmentNo");
        LocationComboBox.Text = new LocationLookupService(_recordStore)
            .ResolveDefaultLocation(GetValue(values, "location"));
        SelectComboByText(AdjustmentTypeComboBox, GetValue(values, "adjustmentType", "Increase"));
        AdjustmentDatePicker.SelectedDate = ParseDate(GetValue(values, "adjustmentDate")) ?? DateTime.Today;
        ReferenceNoTextBox.Text = GetValue(values, "referenceNo");
        ReasonTextBox.Text = GetValue(values, "reason");
        _postingStatus = GetValue(values, "postingStatus", "Draft");
        _status = GetValue(values, "status", "Completed");

        foreach (var pair in values)
        {
            Values[pair.Key] = pair.Value;
        }
    }

    private void LoadLinesForCurrentDocument()
    {
        var adjustmentNo = AdjustmentNoTextBox.Text.Trim();
        _lines = string.IsNullOrWhiteSpace(adjustmentNo)
            ? []
            : _lineStore.LoadAdjustmentLines(adjustmentNo);
        NormalizeLineNumbers();
        UpdateCurrentQuantities();
    }

    private void LoadLocationOptions()
    {
        var lookup = new LocationLookupService(_recordStore);
        lookup.BindLocationComboBox(LocationComboBox, LocationComboBox.Text);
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
        var adjustmentNo = AdjustmentNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(adjustmentNo))
        {
            MessageBox.Show(this, "Adjustment No is required before adding items.", "Stock Adjustment", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _lines.Add(new StockAdjustmentLine
        {
            DocumentNo = adjustmentNo,
            LineNo = _lines.Count + 1,
            AdjustedQuantity = 0
        });

        RefreshGrid();
        UpdateLineSummary();
    }

    private void RemoveLineButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || button.DataContext is not StockAdjustmentLine line)
        {
            return;
        }

        _lines.Remove(line);
        NormalizeLineNumbers();
        RefreshGrid();
        UpdateLineSummary();
    }

    private void LocationComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        UpdateCurrentQuantities();
    }

    private void LocationComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        UpdateCurrentQuantities();
    }

    private void AdjustmentItemsGrid_OnCellEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
    {
        if (e.EditingElement is System.Windows.Controls.ComboBox combo && e.Row.Item is StockAdjustmentLine line)
        {
            combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
            ApplyProductText(line, combo.Text);
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            RecalculateDifferences();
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
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not StockAdjustmentLine line)
        {
            return;
        }

        combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
        ApplyProductText(line, combo.Text);
        RecalculateDifferences();
        UpdateLineSummary();
        ScheduleGridRefresh();
    }

    private void ApplyProductText(StockAdjustmentLine line, string? text)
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

        line.CurrentQuantity = ResolveCurrentQuantity(line.Sku, line.ProductName, LocationComboBox.Text.Trim());
        if (line.AdjustedQuantity == 0)
        {
            line.AdjustedQuantity = line.CurrentQuantity;
        }
    }

    private void UpdateCurrentQuantities()
    {
        var location = LocationComboBox.Text.Trim();
        foreach (var line in _lines)
        {
            line.CurrentQuantity = ResolveCurrentQuantity(line.Sku, line.ProductName, location);
            if (line.AdjustedQuantity == 0)
            {
                line.AdjustedQuantity = line.CurrentQuantity;
            }
        }

        RecalculateDifferences();
        RefreshGrid();
        UpdateLineSummary();
    }

    private decimal ResolveCurrentQuantity(string sku, string productName, string location)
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

    private void RecalculateDifferences()
    {
        foreach (var line in _lines)
        {
            line.Difference = line.AdjustedQuantity - line.CurrentQuantity;
        }
    }

    private void NormalizeLineNumbers()
    {
        var adjustmentNo = AdjustmentNoTextBox.Text.Trim();
        for (var index = 0; index < _lines.Count; index++)
        {
            _lines[index].LineNo = index + 1;
            if (!string.IsNullOrWhiteSpace(adjustmentNo))
            {
                _lines[index].DocumentNo = adjustmentNo;
            }
        }
    }

    private void RefreshGrid() =>
        DataGridRefreshHelper.BindAndRefresh(AdjustmentItemsGrid, _lines);

    private void ScheduleGridRefresh() =>
        DataGridRefreshHelper.ScheduleRefresh(AdjustmentItemsGrid, _lines, Dispatcher);

    private void UpdateLineSummary()
    {
        if (_lines.Count == 0)
        {
            LineSummaryText.Text = "No items added.";
            return;
        }

        var totalCurrent = _lines.Sum(line => line.CurrentQuantity);
        var totalAdjusted = _lines.Sum(line => line.AdjustedQuantity);
        var totalDifference = _lines.Sum(line => line.Difference);
        LineSummaryText.Text =
            $"{_lines.Count} item(s), Current {totalCurrent:0.##}, Adjusted {totalAdjusted:0.##}, Difference {totalDifference:+0.##;-0.##;0}";
    }

    private void ApplyViewOnlyMode()
    {
        SaveButton.Click -= SaveButton_OnClick;
        SaveButton.Click += (_, _) => this.CloseWithResult(false);
        CancelButton.Visibility = Visibility.Collapsed;

        foreach (var child in EnumerateInputControls(this))
        {
            if (ReferenceEquals(child, SaveButton) ||
                ReferenceEquals(child, PrintDocumentButton) ||
                ReferenceEquals(child, SavePdfButton) ||
                ReferenceEquals(child, ExportExcelButton))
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

    private ReportTableResult BuildPrintTable() =>
        StockAdjustmentPrintService.BuildDetailTable(Values, _lines);

    private void PopulateValuesForExport()
    {
        var adjustmentNo = AdjustmentNoTextBox.Text.Trim();
        var adjustmentType = (AdjustmentTypeComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? string.Empty;
        var totalDifference = _lines.Sum(line => line.Difference);

        Values["adjustmentNo"] = adjustmentNo;
        Values["adjustmentDate"] = (AdjustmentDatePicker.SelectedDate ?? DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Values["location"] = LocationComboBox.Text.Trim();
        Values["adjustmentType"] = adjustmentType;
        Values["referenceNo"] = ReferenceNoTextBox.Text.Trim();
        Values["reason"] = ReasonTextBox.Text.Trim();
        Values["status"] = _status;
        Values["postingStatus"] = _postingStatus;
        Values["differenceQty"] = totalDifference.ToString("0.##", CultureInfo.InvariantCulture);
        Values["lineItemsCount"] = _lines.Count.ToString(CultureInfo.InvariantCulture);
    }

    private void PrintDocumentButton_OnClick(object sender, RoutedEventArgs e)
    {
        PopulateValuesForExport();
        StockAdjustmentPrintService.Print(this, BuildPrintTable());
    }

    private void SavePdfButton_OnClick(object sender, RoutedEventArgs e)
    {
        PopulateValuesForExport();
        var fileName = $"{AdjustmentNoTextBox.Text.Trim()}.pdf";
        StockAdjustmentPrintService.ExportPdf(this, BuildPrintTable(), fileName);
    }

    private void ExportExcelButton_OnClick(object sender, RoutedEventArgs e)
    {
        PopulateValuesForExport();
        var fileName = $"{AdjustmentNoTextBox.Text.Trim()}.csv";
        StockAdjustmentPrintService.ExportExcel(this, BuildPrintTable(), fileName);
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isViewOnly)
        {
            this.CloseWithResult(false);
            return;
        }
        var adjustmentNo = AdjustmentNoTextBox.Text.Trim();
        var location = LocationComboBox.Text.Trim();
        var adjustmentType = (AdjustmentTypeComboBox.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(adjustmentNo))
        {
            MessageBox.Show(this, "Adjustment No is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(location))
        {
            MessageBox.Show(this, "Location is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(adjustmentType))
        {
            MessageBox.Show(this, "Adjustment Type is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_lines.Count == 0)
        {
            MessageBox.Show(this, "Add at least one adjustment item.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_isEditMode && _postingStatus.Equals("Posted", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Posted stock adjustments cannot be edited.", "Stock Adjustment", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        NormalizeLineNumbers();
        RecalculateDifferences();

        foreach (var line in _lines)
        {
            if (string.IsNullOrWhiteSpace(line.ProductName))
            {
                MessageBox.Show(this, "Each row must have a product.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (line.AdjustedQuantity < 0)
            {
                MessageBox.Show(this, "Adjusted quantity cannot be negative.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!IsAbsoluteQuantityType(adjustmentType) && IsInboundType(adjustmentType) && line.Difference < 0)
            {
                MessageBox.Show(this, "Selected adjustment type only allows increase in quantity.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!IsAbsoluteQuantityType(adjustmentType) && IsOutboundType(adjustmentType) && line.Difference > 0)
            {
                MessageBox.Show(this, "Selected adjustment type only allows decrease in quantity.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        try
        {
            _workflowService.ApplyStockAdjustment(
                adjustmentNo,
                location,
                adjustmentType,
                _lines,
                AdjustmentDatePicker.SelectedDate ?? DateTime.Today);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Stock Adjustment", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _lineStore.SaveAdjustmentLines(adjustmentNo, _lines);

        var first = _lines[0];
        var totalDifference = _lines.Sum(line => line.Difference);

        Values["adjustmentNo"] = adjustmentNo;
        Values["adjustmentDate"] = (AdjustmentDatePicker.SelectedDate ?? DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Values["location"] = location;
        Values["adjustmentType"] = adjustmentType;
        Values["referenceNo"] = ReferenceNoTextBox.Text.Trim();
        Values["reason"] = ReasonTextBox.Text.Trim();
        Values["sku"] = first.Sku;
        Values["productName"] = first.ProductName;
        Values["currentQty"] = first.CurrentQuantity.ToString("0.##", CultureInfo.InvariantCulture);
        Values["adjustedQty"] = first.AdjustedQuantity.ToString("0.##", CultureInfo.InvariantCulture);
        Values["differenceQty"] = totalDifference.ToString("0.##", CultureInfo.InvariantCulture);
        Values["lineItemsCount"] = _lines.Count.ToString(CultureInfo.InvariantCulture);
        Values["totalAdjustment"] = _lines.Sum(line => Math.Abs(line.Difference)).ToString("0.##", CultureInfo.InvariantCulture);
        Values["postingStatus"] = "Posted";
        Values["status"] = "Completed";
        Values["notes"] = ReasonTextBox.Text.Trim();

        this.CloseWithResult(true);
    }

    private static bool IsAbsoluteQuantityType(string adjustmentType) =>
        adjustmentType.Equals("Recount", StringComparison.OrdinalIgnoreCase) ||
        adjustmentType.Equals("Opening Qty. Balance", StringComparison.OrdinalIgnoreCase);

    private static bool IsInboundType(string adjustmentType)
    {
        return adjustmentType.Equals("Increase", StringComparison.OrdinalIgnoreCase) ||
               adjustmentType.Equals("Found", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsOutboundType(string adjustmentType)
    {
        return adjustmentType.Equals("Decrease", StringComparison.OrdinalIgnoreCase) ||
               adjustmentType.Equals("Damage", StringComparison.OrdinalIgnoreCase) ||
               adjustmentType.Equals("Loss", StringComparison.OrdinalIgnoreCase);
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
