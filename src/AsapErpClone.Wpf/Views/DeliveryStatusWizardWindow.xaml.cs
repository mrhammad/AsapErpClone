using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace AsapErpClone.Wpf.Views;

public partial class DeliveryStatusWizardWindow : Window
{
    private readonly bool _isEditMode;

    public DeliveryStatusWizardWindow(bool isEditMode, IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        HeaderTitleText.Text = isEditMode ? "Edit Delivery Status" : "Add Delivery Status";
        SaveButton.Content = isEditMode ? "Update" : "Create";
        StatusCombo.SelectedIndex = 0;
        SystemTagCombo.SelectedIndex = 0;

        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void LoadValues(IDictionary<string, string> values)
    {
        StatusNameTextBox.Text = GetValue(values, "statusName");
        DescriptionTextBox.Text = GetValue(values, "description");
        SelectComboByText(StatusCombo, GetValue(values, "status", "Active"));
        SelectSystemTag(GetValue(values, "systemTag"));
        IsDefaultCheckBox.IsChecked = ReadBool(GetValue(values, "isDefault"));
        EligibleForLoadFormCheckBox.IsChecked = ReadBool(GetValue(values, "eligibleForLoadForm"));
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var statusName = StatusNameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(statusName))
        {
            MessageBox.Show(this, "Status name is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Values["statusName"] = statusName;
        Values["description"] = DescriptionTextBox.Text.Trim();
        Values["status"] = (StatusCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? StatusCombo.Text.Trim();
        Values["isDefault"] = IsDefaultCheckBox.IsChecked == true ? "true" : "false";
        Values["eligibleForLoadForm"] = EligibleForLoadFormCheckBox.IsChecked == true ? "true" : "false";
        Values["systemTag"] = ResolveSelectedSystemTag();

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

    private string ResolveSelectedSystemTag()
    {
        if (SystemTagCombo.SelectedItem is ComboBoxItem item)
        {
            return item.Tag?.ToString()?.Trim() ?? string.Empty;
        }

        return string.Empty;
    }

    private void SelectSystemTag(string systemTag)
    {
        foreach (var item in SystemTagCombo.Items.OfType<ComboBoxItem>())
        {
            var tag = item.Tag?.ToString() ?? string.Empty;
            if (tag.Equals(systemTag, StringComparison.OrdinalIgnoreCase))
            {
                SystemTagCombo.SelectedItem = item;
                return;
            }
        }

        SystemTagCombo.SelectedIndex = 0;
    }

    private static bool ReadBool(string value) =>
        value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
        value == "1";

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "") =>
        values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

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
}
