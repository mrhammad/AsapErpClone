using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace AsapErpClone.Wpf.Views;

public partial class SalesPersonWizardWindow : Window
{
    private readonly bool _isEditMode;

    public SalesPersonWizardWindow(bool isEditMode, IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        HeaderTitleText.Text = isEditMode ? "Edit Sales Person" : "Add Sales Person";
        SaveButton.Content = isEditMode ? "Update" : "Create";
        StatusCombo.SelectedIndex = 0;

        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void LoadValues(IDictionary<string, string> values)
    {
        NameTextBox.Text = GetValue(values, "name");
        PhoneTextBox.Text = GetValue(values, "phone");
        EmailTextBox.Text = GetValue(values, "email");
        SelectComboByText(StatusCombo, GetValue(values, "status", "Active"));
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

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var name = NameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show(this, "Name is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Values["name"] = name;
        Values["phone"] = PhoneTextBox.Text.Trim();
        Values["email"] = EmailTextBox.Text.Trim();
        Values["status"] = (StatusCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? StatusCombo.Text.Trim();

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
