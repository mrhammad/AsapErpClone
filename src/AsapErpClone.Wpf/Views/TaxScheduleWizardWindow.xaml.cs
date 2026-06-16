using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class TaxScheduleWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly bool _isViewMode;

    public TaxScheduleWizardWindow(
        bool isEditMode = false,
        bool isViewMode = false,
        IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _isViewMode = isViewMode;

        var headerTitle = isViewMode
            ? "View Tax Schedule"
            : isEditMode
                ? "Edit Tax Schedule"
                : "Create Tax Schedule";
        HeaderTitleText.Text = headerTitle;
        Title = headerTitle;
        SaveButton.Content = isEditMode ? "Update Tax Schedule" : "Save Tax Schedule";
        SaveButton.Visibility = isViewMode ? Visibility.Collapsed : Visibility.Visible;

        StatusComboBox.SelectedIndex = 0;
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }

        if (isViewMode)
        {
            SetReadOnly(true);
        }
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void LoadValues(IDictionary<string, string> values)
    {
        ScheduleNameTextBox.Text = GetValue(values, "scheduleName");
        ScheduleCodeTextBox.Text = GetValue(values, "scheduleCode");
        SortOrderTextBox.Text = GetValue(values, "sortOrder", "0");
        DescriptionTextBox.Text = GetValue(values, "description");
        GstRateFilerTextBox.Text = GetValue(values, "gstRateFiler", "0");
        GstRateNonFilerTextBox.Text = GetValue(values, "gstRateNonFiler", "0");
        AdtRateFilerTextBox.Text = GetValue(values, "adtRateFiler", "0");
        AdtRateNonFilerTextBox.Text = GetValue(values, "adtRateNonFiler", "0");
        SelectComboByText(StatusComboBox, GetValue(values, "status", TaxScheduleService.ActiveStatus));
        IsDefaultCheckBox.IsChecked = GetValue(values, "isDefault")
            .Equals(TaxScheduleService.DefaultYes, StringComparison.OrdinalIgnoreCase);
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        Values["scheduleName"] = ScheduleNameTextBox.Text.Trim();
        Values["scheduleCode"] = ScheduleCodeTextBox.Text.Trim().ToUpperInvariant();
        Values["sortOrder"] = SortOrderTextBox.Text.Trim();
        Values["description"] = DescriptionTextBox.Text.Trim();
        Values["gstRateFiler"] = GstRateFilerTextBox.Text.Trim();
        Values["gstRateNonFiler"] = GstRateNonFilerTextBox.Text.Trim();
        Values["adtRateFiler"] = AdtRateFilerTextBox.Text.Trim();
        Values["adtRateNonFiler"] = AdtRateNonFilerTextBox.Text.Trim();
        Values["status"] = GetComboText(StatusComboBox, TaxScheduleService.InactiveStatus);
        Values["isDefault"] = IsDefaultCheckBox.IsChecked == true
            ? TaxScheduleService.DefaultYes
            : TaxScheduleService.DefaultNo;

        if (!TaxScheduleService.TryValidateValues(Values, out var error))
        {
            MessageBox.Show(this, error, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DialogResult = true;
        Close();
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void SetReadOnly(bool readOnly)
    {
        ScheduleNameTextBox.IsReadOnly = readOnly;
        ScheduleCodeTextBox.IsReadOnly = readOnly;
        SortOrderTextBox.IsReadOnly = readOnly;
        DescriptionTextBox.IsReadOnly = readOnly;
        GstRateFilerTextBox.IsReadOnly = readOnly;
        GstRateNonFilerTextBox.IsReadOnly = readOnly;
        AdtRateFilerTextBox.IsReadOnly = readOnly;
        AdtRateNonFilerTextBox.IsReadOnly = readOnly;
        StatusComboBox.IsEnabled = !readOnly;
        IsDefaultCheckBox.IsEnabled = !readOnly;
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "") =>
        values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

    private static string GetComboText(ComboBox combo, string fallback) =>
        combo.SelectedItem is ComboBoxItem item
            ? item.Content?.ToString()?.Trim() ?? fallback
            : combo.Text.Trim();

    private static void SelectComboByText(ComboBox combo, string text)
    {
        foreach (var item in combo.Items)
        {
            var content = item is ComboBoxItem comboItem ? comboItem.Content?.ToString() : item?.ToString();
            if (string.Equals(content, text, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        combo.Text = text;
    }
}
