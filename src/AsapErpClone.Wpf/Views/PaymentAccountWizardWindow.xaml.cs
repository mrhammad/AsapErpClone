using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PaymentAccountWizardWindow : Window
{
    private readonly PaymentAccountLookupService _lookup;
    private readonly bool _isEditMode;
    private readonly bool _isViewMode;
    private string _existingBalance = "0.00";

    public PaymentAccountWizardWindow(
        bool isEditMode = false,
        bool isViewMode = false,
        IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _isViewMode = isViewMode;
        _lookup = new PaymentAccountLookupService(new JsonRecordStore("AsapErpClone"), new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog());

        HeaderTitleText.Text = isViewMode
            ? "View Payment Account"
            : isEditMode
                ? "Edit Payment Account"
                : "Create Payment Account";
        SaveButton.Content = isEditMode ? "Update Payment Account" : "Save Payment Account";
        SaveButton.Visibility = isViewMode ? Visibility.Collapsed : Visibility.Visible;

        LoadLinkedAccountOptions();
        StatusComboBox.SelectedIndex = 0;

        if (initialValues is not null)
        {
            LoadValues(initialValues);
            _existingBalance = GetValue(initialValues, "balance", GetValue(initialValues, "openingBalance", "0.00"));
        }

        if (isViewMode)
        {
            SetReadOnly(true);
        }
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void LoadLinkedAccountOptions()
    {
        var options = new List<string> { "Select Account" };
        options.AddRange(_lookup.LoadLinkedChartAccountOptions());
        LinkedAccountComboBox.ItemsSource = options;
        LinkedAccountComboBox.SelectedIndex = 0;
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        AccountNameTextBox.Text = GetValue(values, "accountName");
        AccountNumberTextBox.Text = GetValue(values, "accountNumber");
        BankNameTextBox.Text = GetValue(values, "bankName");
        BranchNameTextBox.Text = GetValue(values, "branchName");
        OpeningBalanceTextBox.Text = GetValue(values, "openingBalance", GetValue(values, "balance", "0"));
        NotesTextBox.Text = GetValue(values, "notes");
        SelectComboByText(StatusComboBox, GetValue(values, "status", "Inactive"));
        SelectComboByText(LinkedAccountComboBox, GetValue(values, "linkedAccount"));
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var accountName = AccountNameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(accountName))
        {
            MessageBox.Show(this, "Account Name is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var linkedAccount = GetComboText(LinkedAccountComboBox);
        if (string.IsNullOrWhiteSpace(linkedAccount) ||
            linkedAccount.Equals("Select Account", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Linked Account is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!decimal.TryParse(OpeningBalanceTextBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var openingBalance))
        {
            MessageBox.Show(this, "Opening Balance must be a valid number.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Values["accountName"] = accountName;
        Values["accountNumber"] = AccountNumberTextBox.Text.Trim();
        Values["bankName"] = BankNameTextBox.Text.Trim();
        Values["branchName"] = BranchNameTextBox.Text.Trim();
        Values["linkedAccount"] = linkedAccount;
        Values["openingBalance"] = openingBalance.ToString("0.00", CultureInfo.InvariantCulture);
        Values["status"] = GetComboText(StatusComboBox, "Inactive");
        Values["notes"] = NotesTextBox.Text.Trim();
        Values["balance"] = _isEditMode
            ? _existingBalance
            : openingBalance.ToString("0.00", CultureInfo.InvariantCulture);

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
        AccountNameTextBox.IsReadOnly = readOnly;
        AccountNumberTextBox.IsReadOnly = readOnly;
        BankNameTextBox.IsReadOnly = readOnly;
        BranchNameTextBox.IsReadOnly = readOnly;
        OpeningBalanceTextBox.IsReadOnly = readOnly;
        NotesTextBox.IsReadOnly = readOnly;
        LinkedAccountComboBox.IsEnabled = !readOnly;
        StatusComboBox.IsEnabled = !readOnly;
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "") =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;

    private static string GetComboText(ComboBox comboBox, string fallback = "")
    {
        if (comboBox.SelectedItem is ComboBoxItem item)
        {
            var content = item.Content?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(content))
            {
                return content;
            }
        }

        var selected = comboBox.SelectedItem?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(selected) ? comboBox.Text.Trim() : selected;
    }

    private static void SelectComboByText(ComboBox comboBox, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var normalized = NormalizeStatusValue(value);

        foreach (var item in comboBox.Items)
        {
            var text = item is ComboBoxItem comboItem
                ? comboItem.Content?.ToString()?.Trim()
                : item?.ToString()?.Trim();
            if (string.Equals(text, value, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(NormalizeStatusValue(text), normalized, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedItem = item;
                return;
            }
        }

        comboBox.Items.Add(value);
        comboBox.SelectedItem = value;
    }

    private static string NormalizeStatusValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Active";
        }

        if (value.Contains("Inactive", StringComparison.OrdinalIgnoreCase))
        {
            return "Inactive";
        }

        if (value.Contains("Active", StringComparison.OrdinalIgnoreCase))
        {
            return "Active";
        }

        return value.Trim();
    }
}
