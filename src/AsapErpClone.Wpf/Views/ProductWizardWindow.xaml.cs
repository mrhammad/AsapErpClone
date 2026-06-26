using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;
using Microsoft.Win32;

namespace AsapErpClone.Wpf.Views;

public partial class ProductWizardWindow : Window
{
    private readonly bool _isEditMode;
    private string _loadedParentSku = string.Empty;
    private string _productCodeBeforeEdit = string.Empty;
    private readonly LocationLookupService _locationLookup;
    private readonly ProductMasterLookupService _productMasterLookup;
    private readonly ProductLocationInventoryService _productLocationInventory;
    private readonly ProductVariantService _productVariantService;
    private readonly TaxScheduleService _taxScheduleService;
    private readonly ObservableCollection<ProductLocationInventoryRow> _locationInventoryRows = [];
    private readonly ObservableCollection<ProductVariantRow> _variantRows = [];
    private readonly Dictionary<string, CheckBox> _locationCheckboxes = new(StringComparer.OrdinalIgnoreCase);
    private string _imageDataBase64 = string.Empty;
    private string _imageFileName = string.Empty;

    public ProductWizardWindow(bool isEditMode, IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        var recordStore = new JsonRecordStore("AsapErpClone");
        var schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        _locationLookup = new LocationLookupService(recordStore, schemaCatalog);
        _productMasterLookup = new ProductMasterLookupService(recordStore);
        _productLocationInventory = new ProductLocationInventoryService(recordStore, schemaCatalog);
        _productVariantService = new ProductVariantService(recordStore, schemaCatalog);
        _taxScheduleService = new TaxScheduleService(recordStore, schemaCatalog);
        HeaderTitleText.Text = isEditMode ? "Edit Product" : "Create New Product";
        SaveButton.Content = isEditMode ? "Update Product" : "Create Product";

        LocationInventoryGrid.ItemsSource = _locationInventoryRows;
        VariantsGrid.ItemsSource = _variantRows;
        ConfigureVariantGridColumns();
        StockTypeCombo.SelectionChanged += (_, _) => UpdateProductTypeUi();
        ProductTypeCombo.SelectionChanged += ProductTypeCombo_OnSelectionChanged;
        BuildLocationCheckboxes();
        LoadClassificationOptions();
        LoadTaxScheduleOptions();
        BindPrimaryLocationOptions();
        UnitCombo.SelectionChanged += UnitCombo_OnSelectionChanged;
        ApplyDefaults();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }

        UpdateProductTypeUi();
        RecalculateProfitAndMargin();
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<ProductVariant> ProductVariants { get; private set; } = [];

    private void LoadClassificationOptions()
    {
        _productMasterLookup.BindCategoryComboBox(CategoryCombo);
        _productMasterLookup.BindUnitComboBox(UnitCombo);
        _productMasterLookup.BindBrandComboBox(BrandCombo);
    }

    private void LoadTaxScheduleOptions()
    {
        var options = _taxScheduleService.LoadActiveOptions();
        TaxScheduleCombo.ItemsSource = options;
        if (options.Count == 0)
        {
            TaxScheduleCombo.SelectedItem = null;
            return;
        }

        var defaultOption = options.FirstOrDefault(option => option.IsDefault) ?? options[0];
        TaxScheduleCombo.SelectedValue = defaultOption.Code;
    }

    private void ApplyDefaults()
    {
        SelectComboByText(ProductTypeCombo, "Single");
        SelectComboByText(StockTypeCombo, "Stock Item");
        SelectComboByText(CategoryCombo, _productMasterLookup.ResolveDefaultCategory());
        SelectComboByText(UnitCombo, _productMasterLookup.ResolveDefaultUnit());
        SelectComboByText(BrandCombo, _productMasterLookup.ResolveDefaultBrand());
        ActiveRadio.IsChecked = true;

        CostPriceTextBox.Text = "0";
        SalePriceTextBox.Text = "0";
        MaxDiscountTextBox.Text = "0";
        PurchaseDiscountTextBox.Text = "0";
        FbrRateTextBox.Text = "0";
        ExpiryWarningDaysTextBox.Text = "0";
        WeightTextBox.Text = "0";
        PiecesPerBoxTextBox.Text = "0";
        BoxesPerCartonTextBox.Text = "0";
        TaxSaleTypeTextBox.Text = string.Empty;
        LoadTaxScheduleOptions();
        SyncFbrUomFromUnitIfEmpty();
        SelectDefaultLocations();
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        SelectComboByText(ProductTypeCombo, GetValue(values, "productType", "Single"));
        SelectComboByText(StockTypeCombo, GetValue(values, "stockType", "Stock Item"));
        ProductNameTextBox.Text = GetValue(values, "name");
        _loadedParentSku = GetValue(values, "sku");
        SkuTextBox.Text = _loadedParentSku;
        BarcodeTextBox.Text = GetValue(values, "barcode");
        HsCodeTextBox.Text = GetValue(values, "hscCode");
        FbrDescriptionTextBox.Text = GetValue(values, "fbrDescription");
        FbrUomTextBox.Text = GetValue(values, "fbrUom", GetValue(values, "unit"));
        FbrRateTextBox.Text = GetValue(values, "fbrRate", "0");
        SrpScheduleNoTextBox.Text = GetValue(values, "srpScheduleNo");
        SroSerialItemNoTextBox.Text = GetValue(values, "sroSerialItemNo");
        TaxSaleTypeTextBox.Text = GetValue(values, "salesType");
        SelectTaxSchedule(GetValue(values, "taxSchedule"));
        SelectComboByText(CategoryCombo, GetValue(values, "category", _productMasterLookup.ResolveDefaultCategory()));
        SelectComboByText(UnitCombo, GetValue(values, "unit", _productMasterLookup.ResolveDefaultUnit()));
        SelectComboByText(BrandCombo, GetValue(values, "brand", _productMasterLookup.ResolveDefaultBrand()));

        CostPriceTextBox.Text = GetValue(values, "costPrice", "0");
        SalePriceTextBox.Text = GetValue(values, "salePrice", "0");
        ProfitPercentTextBox.Text = GetValue(values, "profitPercent", "0.00");
        MarginPercentTextBox.Text = GetValue(values, "marginPercent", "0.00");
        MaxDiscountTextBox.Text = GetValue(values, "maxDiscountPercent", "0");
        PurchaseDiscountTextBox.Text = GetValue(values, "purchaseDiscountPercent", "0");

        LoadLocationInventory(values);
        LoadVariantRows(_loadedParentSku);
        LoadProductImage(values);

        WarrantyPeriodTextBox.Text = GetValue(values, "warrantyPeriod");
        ExpiryWarningDaysTextBox.Text = GetValue(values, "expiryWarningDays", "0");
        WeightTextBox.Text = GetValue(values, "weight", "0");
        PiecesPerBoxTextBox.Text = GetValue(values, "piecesPerBox", "0");
        BoxesPerCartonTextBox.Text = GetValue(values, "boxesPerCarton", "0");
        PackSizeTextBox.Text = GetValue(values, "packSize");

        DescriptionTextBox.Text = GetValue(values, "description");
        InternalNotesTextBox.Text = GetValue(values, "internalNotes");

        var status = GetValue(values, "status", "Active");
        ActiveRadio.IsChecked = status.Equals("Active", StringComparison.OrdinalIgnoreCase);
        InactiveRadio.IsChecked = !ActiveRadio.IsChecked;
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "")
        => values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

    private void SelectTaxSchedule(string scheduleReference)
    {
        if (string.IsNullOrWhiteSpace(scheduleReference))
        {
            return;
        }

        if (TaxScheduleCombo.ItemsSource is IEnumerable<TaxScheduleOption> options)
        {
            var match = options.FirstOrDefault(option =>
                option.Code.Equals(scheduleReference, StringComparison.OrdinalIgnoreCase) ||
                option.Name.Equals(scheduleReference, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                TaxScheduleCombo.SelectedValue = match.Code;
            }
        }
    }

    private static void SelectComboByText(ComboBox combo, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        foreach (var item in combo.Items)
        {
            var text = item switch
            {
                ComboBoxItem comboItem => comboItem.Content?.ToString(),
                _ => item?.ToString()
            };

            if (string.Equals(text, value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        if (combo.IsEditable)
        {
            combo.Text = value;
        }
    }

    private static string GetComboValue(ComboBox combo)
    {
        return combo.SelectedItem switch
        {
            ComboBoxItem selected => selected.Content?.ToString()?.Trim() ?? string.Empty,
            null => combo.Text.Trim(),
            var selected => selected.ToString()?.Trim() ?? string.Empty
        };
    }

    private static decimal ParseDecimal(string? input)
    {
        return decimal.TryParse(input, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0m;
    }

    private static int ParseInt(string? input)
    {
        return int.TryParse(input, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
    }

    private void PriceTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        RecalculateProfitAndMargin();
    }

    private void RecalculateProfitAndMargin()
    {
        var cost = ParseDecimal(CostPriceTextBox.Text);
        var sale = ParseDecimal(SalePriceTextBox.Text);
        var profit = sale - cost;
        var profitPercent = cost > 0 ? (profit / cost) * 100 : 0;
        var marginPercent = sale > 0 ? (profit / sale) * 100 : 0;

        ProfitPercentTextBox.Text = profitPercent.ToString("0.##", CultureInfo.InvariantCulture);
        MarginPercentTextBox.Text = marginPercent.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void LoadProductImage(IDictionary<string, string> values)
    {
        _imageDataBase64 = GetValue(values, "imageData");
        _imageFileName = ProductImageHelper.ResolveDisplayFileName(GetValue(values, "imagePath"));

        if (string.IsNullOrWhiteSpace(_imageDataBase64))
        {
            var legacyPath = GetValue(values, "imagePath");
            var migrated = ProductImageHelper.TryLoadLegacyFilePathAsBase64(legacyPath);
            if (!string.IsNullOrWhiteSpace(migrated))
            {
                _imageDataBase64 = migrated;
            }
        }

        UpdateProductImagePreview();
    }

    private void UpdateProductImagePreview()
    {
        var preview = ProductImageHelper.TryCreatePreviewImage(_imageDataBase64);
        ProductImagePreview.Source = preview;
        ProductImagePreview.Visibility = preview is null ? Visibility.Collapsed : Visibility.Visible;
        ProductImagePlaceholderText.Visibility = preview is null ? Visibility.Visible : Visibility.Collapsed;

        if (string.IsNullOrWhiteSpace(_imageFileName) && !string.IsNullOrWhiteSpace(_imageDataBase64))
        {
            _imageFileName = "Saved image";
        }

        ProductImageFileNameText.Text = string.IsNullOrWhiteSpace(_imageFileName)
            ? string.Empty
            : _imageFileName;
    }

    private void ChooseImageButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Image Files|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.jfif;*.bmp|All Files|*.*"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        if (!ProductImageHelper.TryEncodeFile(dialog.FileName, out var base64, out var errorMessage))
        {
            MessageBox.Show(this, errorMessage, "Product Image", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _imageDataBase64 = base64;
        _imageFileName = Path.GetFileName(dialog.FileName);
        UpdateProductImagePreview();
    }

    private void ClearImageButton_OnClick(object sender, RoutedEventArgs e)
    {
        _imageDataBase64 = string.Empty;
        _imageFileName = string.Empty;
        UpdateProductImagePreview();
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var productName = ProductNameTextBox.Text.Trim();
        var sku = SkuTextBox.Text.Trim();
        var category = GetComboValue(CategoryCombo);
        var unit = GetComboValue(UnitCombo);

        if (string.IsNullOrWhiteSpace(productName))
        {
            MessageBox.Show(this, "Product Name is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(sku))
        {
            MessageBox.Show(
                this,
                IsVariantProductSelected() ? "Product Code is required." : "SKU is required.",
                "Validation",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (IsVariantProductSelected())
        {
            if (TracksStockForVariants() && string.IsNullOrWhiteSpace(GetPrimaryLocationValue()))
            {
                MessageBox.Show(this, "Location is required for variant stock items.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ApplyAutoVariantSkus();
            var variants = BuildVariantsForSave(sku);
            var variantError = _productVariantService.TryValidateVariants(
                sku,
                variants,
                _isEditMode ? _loadedParentSku : null);
            if (variantError is not null)
            {
                MessageBox.Show(this, variantError, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ProductVariants = variants;
        }
        else if (TracksInventory() && string.IsNullOrWhiteSpace(GetPrimaryLocationValue()))
        {
            MessageBox.Show(this, "Location is required for stock items.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(category))
        {
            MessageBox.Show(this, "Category is required. Add at least one active category in Products > Categories.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(unit))
        {
            MessageBox.Show(this, "Unit of Measure is required. Add at least one active unit in Products > Units.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SyncPrimaryLocationToInventory();

        if (!IsVariantProductSelected() && TracksInventory() && _locationInventoryRows.Count == 0)
        {
            MessageBox.Show(this, "Select at least one location for this stock item.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var costPrice = ParseDecimal(CostPriceTextBox.Text);
        var salePrice = ParseDecimal(SalePriceTextBox.Text);
        var locationEntries = BuildLocationEntriesForSave();

        if (IsVariantProductSelected())
        {
            _productLocationInventory.ApplyAggregatesToValues(Values, locationEntries);
        }

        Values["productType"] = GetComboValue(ProductTypeCombo);
        Values["stockType"] = GetComboValue(StockTypeCombo);
        Values["name"] = productName;
        Values["sku"] = sku;
        Values["barcode"] = BarcodeTextBox.Text.Trim();
        Values["hscCode"] = HsCodeTextBox.Text.Trim();
        Values["fbrDescription"] = FbrDescriptionTextBox.Text.Trim();
        Values["fbrUom"] = string.IsNullOrWhiteSpace(FbrUomTextBox.Text)
            ? unit
            : FbrUomTextBox.Text.Trim();
        Values["salesType"] = TaxSaleTypeTextBox.Text.Trim();
        Values["fbrRate"] = ParseDecimal(FbrRateTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        Values["srpScheduleNo"] = SrpScheduleNoTextBox.Text.Trim();
        Values["sroSerialItemNo"] = SroSerialItemNoTextBox.Text.Trim();
        Values["taxSchedule"] = TaxScheduleCombo.SelectedValue?.ToString()?.Trim() ?? string.Empty;
        Values["category"] = category;
        Values["unit"] = unit;
        Values["brand"] = GetComboValue(BrandCombo);
        Values["costPrice"] = costPrice.ToString("0.00", CultureInfo.InvariantCulture);
        Values["salePrice"] = salePrice.ToString("0.00", CultureInfo.InvariantCulture);
        Values["profitPercent"] = ParseDecimal(ProfitPercentTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        Values["marginPercent"] = ParseDecimal(MarginPercentTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        Values["maxDiscountPercent"] = ParseDecimal(MaxDiscountTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        Values["purchaseDiscountPercent"] = ParseDecimal(PurchaseDiscountTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        if (!IsVariantProductSelected())
        {
            _productLocationInventory.ApplyAggregatesToValues(Values, locationEntries);
        }
        Values["warrantyPeriod"] = WarrantyPeriodTextBox.Text.Trim();
        Values["expiryWarningDays"] = ParseInt(ExpiryWarningDaysTextBox.Text).ToString(CultureInfo.InvariantCulture);
        Values["weight"] = ParseDecimal(WeightTextBox.Text).ToString("0.###", CultureInfo.InvariantCulture);
        Values["piecesPerBox"] = ParseDecimal(PiecesPerBoxTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        Values["boxesPerCarton"] = ParseDecimal(BoxesPerCartonTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        Values["packSize"] = PackSizeTextBox.Text.Trim();
        Values["imagePath"] = _imageFileName;
        Values["imageData"] = _imageDataBase64;
        Values["status"] = ActiveRadio.IsChecked == true ? "Active" : "Inactive";
        Values["description"] = DescriptionTextBox.Text.Trim();
        Values["internalNotes"] = InternalNotesTextBox.Text.Trim();

        if (_isEditMode)
        {
            Values["updatedOn"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        this.CloseWithResult(true);
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }

    private void UnitCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SyncFbrUomFromUnitIfEmpty();

    private void SyncFbrUomFromUnitIfEmpty()
    {
        if (!string.IsNullOrWhiteSpace(FbrUomTextBox.Text))
        {
            return;
        }

        var unit = GetComboValue(UnitCombo);
        if (!string.IsNullOrWhiteSpace(unit))
        {
            FbrUomTextBox.Text = unit;
        }
    }

    private void BindPrimaryLocationOptions(string? selectedValue = null)
    {
        _locationLookup.BindLocationComboBox(PrimaryLocationComboBox, selectedValue);
    }

    private string GetPrimaryLocationValue() => PrimaryLocationComboBox.Text.Trim();

    private void PrimaryLocationComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        SyncPrimaryLocationToInventory();

    private void PrimaryLocationComboBox_OnLostFocus(object sender, RoutedEventArgs e) =>
        SyncPrimaryLocationToInventory();

    private void SyncPrimaryLocationToInventory()
    {
        if (!TracksInventory())
        {
            return;
        }

        var location = GetPrimaryLocationValue();
        if (string.IsNullOrWhiteSpace(location))
        {
            UpdateLocationSelectButtonText();
            return;
        }

        AddLocationRow(location);

        if (_locationCheckboxes.TryGetValue(location, out var checkbox))
        {
            checkbox.IsChecked = true;
        }

        UpdateLocationSelectButtonText();
    }

    private void BuildLocationCheckboxes()
    {
        LocationCheckboxPanel.Children.Clear();
        _locationCheckboxes.Clear();

        foreach (var location in _locationLookup.LoadActiveLocationNames())
        {
            var checkbox = new CheckBox
            {
                Content = location,
                Margin = new Thickness(0, 0, 0, 6)
            };
            checkbox.Checked += LocationCheckbox_OnChanged;
            checkbox.Unchecked += LocationCheckbox_OnChanged;
            _locationCheckboxes[location] = checkbox;
            LocationCheckboxPanel.Children.Add(checkbox);
        }

        UpdateLocationSelectButtonText();
    }

    private void LoadLocationInventory(IDictionary<string, string> values)
    {
        var sku = GetValue(values, "sku");
        var entries = _productLocationInventory.LoadEntries(values, sku, _isEditMode);
        _locationInventoryRows.Clear();

        foreach (var entry in entries)
        {
            _locationInventoryRows.Add(new ProductLocationInventoryRow(entry.Location)
            {
                Stock = entry.Stock,
                LowStockAlert = entry.LowStockAlert,
                BinLocation = entry.BinLocation
            });
        }

        foreach (var pair in _locationCheckboxes)
        {
            pair.Value.IsChecked = _locationInventoryRows.Any(row =>
                row.Location.Equals(pair.Key, StringComparison.OrdinalIgnoreCase));
        }

        var primaryLocation = entries.FirstOrDefault()?.Location;
        if (string.IsNullOrWhiteSpace(primaryLocation))
        {
            primaryLocation = GetValue(values, "location")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .FirstOrDefault();
        }

        BindPrimaryLocationOptions(primaryLocation);
        UpdateLocationSelectButtonText();
        UpdateInventorySectionVisibility();
    }

    private void SelectDefaultLocations()
    {
        var defaultLocation = _locationLookup.ResolveDefaultLocation();
        BindPrimaryLocationOptions(defaultLocation);
        if (string.IsNullOrWhiteSpace(defaultLocation))
        {
            UpdateLocationSelectButtonText();
            UpdateInventorySectionVisibility();
            return;
        }

        SyncPrimaryLocationToInventory();
        UpdateInventorySectionVisibility();
    }

    private void LocationSelectButton_OnClick(object sender, RoutedEventArgs e)
    {
        LocationSelectPopup.IsOpen = !LocationSelectPopup.IsOpen;
    }

    private void LocationSelectDoneButton_OnClick(object sender, RoutedEventArgs e)
    {
        LocationSelectPopup.IsOpen = false;
    }

    private void LocationCheckbox_OnChanged(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox checkbox || checkbox.Content is not string location)
        {
            return;
        }

        if (checkbox.IsChecked == true)
        {
            AddLocationRow(location);
        }
        else
        {
            RemoveLocationRow(location);
        }

        UpdateLocationSelectButtonText();
    }

    private void AddLocationRow(string location)
    {
        if (_locationInventoryRows.Any(row => row.Location.Equals(location, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        _locationInventoryRows.Add(new ProductLocationInventoryRow(location));
    }

    private void RemoveLocationRow(string location)
    {
        var row = _locationInventoryRows.FirstOrDefault(item =>
            item.Location.Equals(location, StringComparison.OrdinalIgnoreCase));
        if (row is not null)
        {
            _locationInventoryRows.Remove(row);
        }
    }

    private void UpdateLocationSelectButtonText()
    {
        var additionalLocations = _locationInventoryRows
            .Select(row => row.Location)
            .Where(location => !location.Equals(GetPrimaryLocationValue(), StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (additionalLocations.Count == 0)
        {
            LocationSelectButton.Content = "Add more locations...";
            return;
        }

        LocationSelectButton.Content = string.Join(", ", additionalLocations);
    }

    private void ConfigureVariantGridColumns()
    {
        if (VariantsGrid.Columns[0] is DataGridComboBoxColumn sizeTypeColumn)
        {
            sizeTypeColumn.ItemsSource = ProductVariantService.DefaultSizeTypes;
        }
    }

    private void LoadVariantRows(string parentSku)
    {
        _variantRows.Clear();
        if (!IsVariantProductSelected() || string.IsNullOrWhiteSpace(parentSku))
        {
            return;
        }

        foreach (var variant in _productVariantService.LoadVariants(parentSku))
        {
            _variantRows.Add(ProductVariantRow.FromVariant(variant));
        }
    }

    private void AddVariationButton_OnClick(object sender, RoutedEventArgs e)
    {
        var cost = ParseDecimal(CostPriceTextBox.Text);
        var sale = ParseDecimal(SalePriceTextBox.Text);
        var parentSku = SkuTextBox.Text.Trim();
        var nextIndex = ProductVariantService.GetNextVariantSkuIndex(parentSku, _variantRows.Select(row => row.Sku));
        _variantRows.Add(new ProductVariantRow
        {
            SizeType = "Standard",
            VariationTitle = "Standard",
            CostPrice = cost,
            SalePrice = sale,
            IsActive = true,
            Sku = ProductVariantService.BuildVariantSku(parentSku, nextIndex)
        });
    }

    private void SkuTextBox_OnGotFocus(object sender, RoutedEventArgs e) =>
        _productCodeBeforeEdit = SkuTextBox.Text.Trim();

    private void SkuTextBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (!IsVariantProductSelected())
        {
            return;
        }

        ApplyAutoVariantSkus(_productCodeBeforeEdit);
    }

    private void ApplyAutoVariantSkus(string? previousParentSku = null) =>
        ProductVariantService.ApplyAutoVariantSkus(
            SkuTextBox.Text.Trim(),
            _variantRows,
            previousParentSku ?? (_isEditMode ? _loadedParentSku : null));

    private IReadOnlyList<ProductVariant> BuildVariantsForSave(string parentSku)
    {
        var lineNo = 1;
        return _variantRows
            .Select(row => row.ToVariant(parentSku, lineNo++))
            .ToList();
    }

    private bool IsVariantProductSelected() =>
        ProductVariantService.IsVariantProductType(GetComboValue(ProductTypeCombo));

    private bool TracksStockForVariants()
    {
        if (IsServiceProductSelected())
        {
            return false;
        }

        var stockType = GetComboValue(StockTypeCombo);
        return !stockType.Equals("Non Stock", StringComparison.OrdinalIgnoreCase);
    }

    private void UpdateProductTypeUi()
    {
        var isVariant = IsVariantProductSelected();
        SkuLabelText.Text = isVariant ? "Product Code *" : "SKU *";
        VariationsSectionBorder.Visibility = isVariant ? Visibility.Visible : Visibility.Collapsed;

        if (isVariant && _variantRows.Count == 0 && string.IsNullOrWhiteSpace(_loadedParentSku))
        {
            AddVariationButton_OnClick(this, new RoutedEventArgs());
        }

        UpdateInventorySectionVisibility();
    }

    private void ProductTypeCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsServiceProductSelected())
        {
            SelectComboByText(StockTypeCombo, "Non Stock");
        }

        UpdateProductTypeUi();
    }

    private bool IsServiceProductSelected()
    {
        var productType = GetComboValue(ProductTypeCombo);
        return productType.Equals("Service", StringComparison.OrdinalIgnoreCase);
    }

    private bool TracksInventory()
    {
        if (IsServiceProductSelected() || IsVariantProductSelected())
        {
            return false;
        }

        var stockType = GetComboValue(StockTypeCombo);
        return !stockType.Equals("Non Stock", StringComparison.OrdinalIgnoreCase);
    }

    private IReadOnlyList<ProductLocationInventoryEntry> BuildLocationEntriesForSave()
    {
        if (IsVariantProductSelected())
        {
            if (!TracksStockForVariants())
            {
                return [];
            }

            var variantLocation = GetPrimaryLocationValue();
            if (string.IsNullOrWhiteSpace(variantLocation))
            {
                return [];
            }

            return
            [
                new ProductLocationInventoryEntry
                {
                    Location = variantLocation,
                    Stock = 0,
                    LowStockAlert = 0,
                    BinLocation = string.Empty
                }
            ];
        }

        if (TracksInventory())
        {
            return _locationInventoryRows.Select(row => row.ToEntry()).ToList();
        }

        var location = GetPrimaryLocationValue();
        if (string.IsNullOrWhiteSpace(location))
        {
            return [];
        }

        return
        [
            new ProductLocationInventoryEntry
            {
                Location = location,
                Stock = 0,
                LowStockAlert = 0,
                BinLocation = string.Empty
            }
        ];
    }

    private void UpdateInventorySectionVisibility()
    {
        var tracksInventory = TracksInventory();
        InventorySectionBorder.Visibility = tracksInventory ? Visibility.Visible : Visibility.Collapsed;
        PrimaryLocationComboBox.IsEnabled = tracksInventory || IsVariantProductSelected();
    }
}
