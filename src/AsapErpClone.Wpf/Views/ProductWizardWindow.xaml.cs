using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace AsapErpClone.Wpf.Views;

public partial class ProductWizardWindow : Window
{
    private readonly bool _isEditMode;

    public ProductWizardWindow(bool isEditMode, IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        HeaderTitleText.Text = isEditMode ? "Edit Product" : "Create New Product";
        SaveButton.Content = isEditMode ? "Update Product" : "Create Product";

        ApplyDefaults();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }

        RecalculateProfitAndMargin();
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void ApplyDefaults()
    {
        SelectComboByText(ProductTypeCombo, "Single");
        SelectComboByText(StockTypeCombo, "Stock Item");
        SelectComboByText(CategoryCombo, "General");
        SelectComboByText(UnitCombo, "PCS");
        SelectComboByText(BrandCombo, "In-House");
        SelectComboByText(TaxStructureCombo, "None");
        SelectComboByText(TaxTypeCombo, "Exclusive");
        ActiveRadio.IsChecked = true;

        CostPriceTextBox.Text = "0";
        SalePriceTextBox.Text = "0";
        MaxDiscountTextBox.Text = "0";
        PurchaseDiscountTextBox.Text = "0";
        ManualTaxRateTextBox.Text = "0";
        LocationTextBox.Text = "Main Warehouse";
        StockTextBox.Text = "0";
        LowStockAlertTextBox.Text = "0";
        ExpiryWarningDaysTextBox.Text = "0";
        WeightTextBox.Text = "0";
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        SelectComboByText(ProductTypeCombo, GetValue(values, "productType", "Single"));
        SelectComboByText(StockTypeCombo, GetValue(values, "stockType", "Stock Item"));
        ProductNameTextBox.Text = GetValue(values, "name");
        SkuTextBox.Text = GetValue(values, "sku");
        BarcodeTextBox.Text = GetValue(values, "barcode");
        HsCodeTextBox.Text = GetValue(values, "hscCode");
        SelectComboByText(CategoryCombo, GetValue(values, "category", "General"));
        SelectComboByText(UnitCombo, GetValue(values, "unit", "PCS"));
        SelectComboByText(BrandCombo, GetValue(values, "brand", "In-House"));

        CostPriceTextBox.Text = GetValue(values, "costPrice", "0");
        SalePriceTextBox.Text = GetValue(values, "salePrice", "0");
        ProfitPercentTextBox.Text = GetValue(values, "profitPercent", "0.00");
        MarginPercentTextBox.Text = GetValue(values, "marginPercent", "0.00");
        MaxDiscountTextBox.Text = GetValue(values, "maxDiscountPercent", "0");
        PurchaseDiscountTextBox.Text = GetValue(values, "purchaseDiscountPercent", "0");

        SelectComboByText(TaxStructureCombo, GetValue(values, "taxStructure", "None"));
        ManualTaxRateTextBox.Text = GetValue(values, "manualTaxRate", "0");
        SelectComboByText(TaxTypeCombo, GetValue(values, "taxType", "Exclusive"));

        LocationTextBox.Text = GetValue(values, "location", "Main Warehouse");
        StockTextBox.Text = GetValue(values, "stock", "0");
        LowStockAlertTextBox.Text = GetValue(values, "lowStockAlert", "0");
        BinLocationTextBox.Text = GetValue(values, "binLocation");
        ImagePathTextBox.Text = GetValue(values, "imagePath");

        WarrantyPeriodTextBox.Text = GetValue(values, "warrantyPeriod");
        ExpiryWarningDaysTextBox.Text = GetValue(values, "expiryWarningDays", "0");
        WeightTextBox.Text = GetValue(values, "weight", "0");
        PackSizeTextBox.Text = GetValue(values, "packSize");

        DescriptionTextBox.Text = GetValue(values, "description");
        InternalNotesTextBox.Text = GetValue(values, "internalNotes");

        var status = GetValue(values, "status", "Active");
        ActiveRadio.IsChecked = status.Equals("Active", StringComparison.OrdinalIgnoreCase);
        InactiveRadio.IsChecked = !ActiveRadio.IsChecked;
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "")
        => values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

    private static void SelectComboByText(ComboBox combo, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                combo.Text = value;
                return;
            }
        }

        combo.Text = value;
    }

    private static string GetComboValue(ComboBox combo)
    {
        if (combo.SelectedItem is ComboBoxItem selected)
        {
            return selected.Content?.ToString()?.Trim() ?? string.Empty;
        }

        return combo.Text.Trim();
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

    private void ChooseImageButton_OnClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Image Files|*.png;*.jpg;*.jpeg;*.gif;*.webp|All Files|*.*"
        };

        if (dialog.ShowDialog(this) == true)
        {
            ImagePathTextBox.Text = dialog.FileName;
        }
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
            MessageBox.Show(this, "SKU is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(category))
        {
            MessageBox.Show(this, "Category is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(unit))
        {
            MessageBox.Show(this, "Unit of Measure is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var costPrice = ParseDecimal(CostPriceTextBox.Text);
        var salePrice = ParseDecimal(SalePriceTextBox.Text);
        var stock = ParseDecimal(StockTextBox.Text);

        Values["productType"] = GetComboValue(ProductTypeCombo);
        Values["stockType"] = GetComboValue(StockTypeCombo);
        Values["name"] = productName;
        Values["sku"] = sku;
        Values["barcode"] = BarcodeTextBox.Text.Trim();
        Values["hscCode"] = HsCodeTextBox.Text.Trim();
        Values["category"] = category;
        Values["unit"] = unit;
        Values["brand"] = GetComboValue(BrandCombo);
        Values["costPrice"] = costPrice.ToString("0.00", CultureInfo.InvariantCulture);
        Values["salePrice"] = salePrice.ToString("0.00", CultureInfo.InvariantCulture);
        Values["profitPercent"] = ParseDecimal(ProfitPercentTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        Values["marginPercent"] = ParseDecimal(MarginPercentTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        Values["maxDiscountPercent"] = ParseDecimal(MaxDiscountTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        Values["purchaseDiscountPercent"] = ParseDecimal(PurchaseDiscountTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        Values["taxStructure"] = GetComboValue(TaxStructureCombo);
        Values["manualTaxRate"] = ParseDecimal(ManualTaxRateTextBox.Text).ToString("0.##", CultureInfo.InvariantCulture);
        Values["taxType"] = GetComboValue(TaxTypeCombo);
        Values["location"] = LocationTextBox.Text.Trim();
        Values["stock"] = stock.ToString("0.##", CultureInfo.InvariantCulture);
        Values["lowStockAlert"] = ParseInt(LowStockAlertTextBox.Text).ToString(CultureInfo.InvariantCulture);
        Values["binLocation"] = BinLocationTextBox.Text.Trim();
        Values["warrantyPeriod"] = WarrantyPeriodTextBox.Text.Trim();
        Values["expiryWarningDays"] = ParseInt(ExpiryWarningDaysTextBox.Text).ToString(CultureInfo.InvariantCulture);
        Values["weight"] = ParseDecimal(WeightTextBox.Text).ToString("0.###", CultureInfo.InvariantCulture);
        Values["packSize"] = PackSizeTextBox.Text.Trim();
        Values["imagePath"] = ImagePathTextBox.Text.Trim();
        Values["status"] = ActiveRadio.IsChecked == true ? "Active" : "Inactive";
        Values["description"] = DescriptionTextBox.Text.Trim();
        Values["internalNotes"] = InternalNotesTextBox.Text.Trim();

        if (_isEditMode)
        {
            Values["updatedOn"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        DialogResult = true;
        Close();
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
