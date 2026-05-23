using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace AsapErpClone.Wpf.Views;

public partial class ProductUnitWizardWindow : Window
{
    private readonly bool _isEditMode;

    public ProductUnitWizardWindow(bool isEditMode, IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        HeaderTitleText.Text = isEditMode ? "Units Edit" : "Units Create";
        SaveButton.Content = isEditMode ? "Update" : "Create";
        ApplyDefaults();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void ApplyDefaults()
    {
        AllowDecimalCombo.SelectedIndex = 1; // No
        StatusCombo.SelectedIndex = 0;
        ConversionFactorTextBox.Text = "1";
        IsBaseUnitCheckBox.IsChecked = true;
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        NameTextBox.Text = GetValue(values, "name");
        ShortNameTextBox.Text = GetValue(values, "shortName");
        SlugTextBox.Text = GetValue(values, "slug");
        SelectComboByText(AllowDecimalCombo, GetValue(values, "allowDecimal", "No"));
        SelectComboByText(StatusCombo, GetValue(values, "status", "Active"));
        IsBaseUnitCheckBox.IsChecked = ParseBool(GetValue(values, "isBaseUnit", "true"));
        BaseUnitTextBox.Text = GetValue(values, "baseUnit");
        ConversionFactorTextBox.Text = GetValue(values, "conversionFactor", "1");
        DescriptionTextBox.Text = GetValue(values, "description");
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "")
        => values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

    private static bool ParseBool(string value)
        => bool.TryParse(value, out var parsed) && parsed;

    private static decimal ParseDecimal(string? text, decimal fallback)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    private static void SelectComboByText(ComboBox combo, string value)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        combo.Text = value;
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var name = NameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show(this, "Name is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Values["name"] = name;
        Values["shortName"] = ShortNameTextBox.Text.Trim();
        Values["slug"] = SlugTextBox.Text.Trim();
        Values["allowDecimal"] = (AllowDecimalCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? AllowDecimalCombo.Text.Trim();
        Values["status"] = (StatusCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? StatusCombo.Text.Trim();
        Values["isBaseUnit"] = (IsBaseUnitCheckBox.IsChecked == true).ToString().ToLowerInvariant();
        Values["baseUnit"] = BaseUnitTextBox.Text.Trim();
        Values["conversionFactor"] = ParseDecimal(ConversionFactorTextBox.Text, 1).ToString("0.##", CultureInfo.InvariantCulture);
        Values["description"] = DescriptionTextBox.Text.Trim();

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
