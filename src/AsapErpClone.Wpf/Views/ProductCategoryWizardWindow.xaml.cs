using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace AsapErpClone.Wpf.Views;

public partial class ProductCategoryWizardWindow : Window
{
    private readonly bool _isEditMode;

    public ProductCategoryWizardWindow(bool isEditMode, IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        HeaderTitleText.Text = isEditMode ? "Product Categories Edit" : "Product Categories Create";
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
        StatusCombo.SelectedIndex = 0;
        DisplayOrderTextBox.Text = "0";
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        NameTextBox.Text = GetValue(values, "name");
        SlugTextBox.Text = GetValue(values, "slug");
        GroupNameTextBox.Text = GetValue(values, "groupName");
        SelectComboByText(StatusCombo, GetValue(values, "status", "Active"));
        DescriptionTextBox.Text = GetValue(values, "description");
        ImageTextBox.Text = GetValue(values, "image");
        DisplayOrderTextBox.Text = GetValue(values, "displayOrder", "0");
        MetaTitleTextBox.Text = GetValue(values, "metaTitle");
        MetaDescriptionTextBox.Text = GetValue(values, "metaDescription");
        MetaKeywordsTextBox.Text = GetValue(values, "metaKeywords");
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "")
        => values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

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

    private static int ParseInt(string? text, int fallback)
    {
        return int.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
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
        Values["slug"] = SlugTextBox.Text.Trim();
        Values["groupName"] = GroupNameTextBox.Text.Trim();
        Values["status"] = (StatusCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? StatusCombo.Text.Trim();
        Values["description"] = DescriptionTextBox.Text.Trim();
        Values["image"] = ImageTextBox.Text.Trim();
        Values["displayOrder"] = ParseInt(DisplayOrderTextBox.Text, 0).ToString(CultureInfo.InvariantCulture);
        Values["metaTitle"] = MetaTitleTextBox.Text.Trim();
        Values["metaDescription"] = MetaDescriptionTextBox.Text.Trim();
        Values["metaKeywords"] = MetaKeywordsTextBox.Text.Trim();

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
