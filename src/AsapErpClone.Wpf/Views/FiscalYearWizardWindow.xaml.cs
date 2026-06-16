using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class FiscalYearWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly bool _isViewMode;

    public FiscalYearWizardWindow(
        bool isEditMode = false,
        bool isViewMode = false,
        IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _isViewMode = isViewMode;

        HeaderTitleText.Text = isViewMode
            ? "View Fiscal Year"
            : isEditMode
                ? "Edit Fiscal Year"
                : "Create Fiscal Year";
        SaveButton.Content = isEditMode ? "Update Fiscal Year" : "Save Fiscal Year";
        SaveButton.Visibility = isViewMode ? Visibility.Collapsed : Visibility.Visible;

        StatusComboBox.SelectedIndex = 0;
        StartDatePicker.SelectedDate = new DateTime(DateTime.Today.Year, 7, 1);
        EndDatePicker.SelectedDate = new DateTime(DateTime.Today.Year + 1, 6, 30);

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
        YearNameTextBox.Text = GetValue(values, "yearName");
        StartDatePicker.SelectedDate = ParseDate(GetValue(values, "startDate")) ?? StartDatePicker.SelectedDate;
        EndDatePicker.SelectedDate = ParseDate(GetValue(values, "endDate")) ?? EndDatePicker.SelectedDate;
        NotesTextBox.Text = GetValue(values, "notes");

        var status = GetValue(values, "status", FiscalYearService.InactiveValue);
        if (GetValue(values, "isActive").Equals(FiscalYearService.ActiveValue, StringComparison.OrdinalIgnoreCase))
        {
            status = FiscalYearService.ActiveValue;
        }

        SelectComboByText(StatusComboBox, status);
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        Values["yearName"] = YearNameTextBox.Text.Trim();
        Values["startDate"] = (StartDatePicker.SelectedDate ?? DateTime.Today)
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Values["endDate"] = (EndDatePicker.SelectedDate ?? DateTime.Today)
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Values["notes"] = NotesTextBox.Text.Trim();
        Values["status"] = GetComboText(StatusComboBox, FiscalYearService.InactiveValue);
        Values["isClosed"] = FiscalYearService.OpenValue;

        if (!FiscalYearService.TryValidateValues(Values, out var error))
        {
            MessageBox.Show(this, error, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (Values["status"].Equals(FiscalYearService.ActiveValue, StringComparison.OrdinalIgnoreCase))
        {
            Values["isActive"] = FiscalYearService.ActiveValue;
        }
        else
        {
            Values["isActive"] = FiscalYearService.InactiveValue;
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
        YearNameTextBox.IsReadOnly = readOnly;
        NotesTextBox.IsReadOnly = readOnly;
        StartDatePicker.IsEnabled = !readOnly;
        EndDatePicker.IsEnabled = !readOnly;
        StatusComboBox.IsEnabled = !readOnly;
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "") =>
        values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

    private static DateTime? ParseDate(string text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
            ? date
            : null;

    private static string GetComboText(ComboBox combo, string fallback = "")
    {
        var text = combo.SelectedItem is ComboBoxItem item
            ? item.Content?.ToString()
            : combo.Text;
        return string.IsNullOrWhiteSpace(text) ? fallback : text.Trim();
    }

    private static void SelectComboByText(ComboBox combo, string text)
    {
        foreach (var item in combo.Items)
        {
            var content = item is ComboBoxItem comboItem
                ? comboItem.Content?.ToString()
                : item?.ToString();
            if (string.Equals(content, text, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        combo.Text = text;
    }
}
