using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace AsapErpClone.Wpf.Views;

public partial class ChartOfAccountWizardWindow : Window
{
    private readonly DataTable _accountsTable;
    private readonly HashSet<string> _forbiddenParentNames;

    public ChartOfAccountWizardWindow(
        bool isEditMode,
        DataTable accountsTable,
        IDictionary<string, string>? initialValues = null,
        string? currentAccountName = null)
    {
        InitializeComponent();
        _accountsTable = accountsTable;
        _forbiddenParentNames = BuildForbiddenParentNames(accountsTable, currentAccountName);
        HeaderTitleText.Text = isEditMode ? "Edit Account" : "Create Account";
        SaveButton.Content = isEditMode ? "Update" : "Create";
        ApplyDefaults();
        LoadParentAccountOptions(selectedParentName: null);

        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void ApplyDefaults()
    {
        FinancialTypeCombo.SelectedIndex = 0;
        AccountClassCombo.SelectedIndex = 1;
        StatusCombo.SelectedIndex = 0;
        OpeningBalanceTextBox.Text = "0.00";
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        AccountCodeTextBox.Text = GetValue(values, "accountCode");
        AccountNameTextBox.Text = GetValue(values, "accountName");
        SelectComboByText(FinancialTypeCombo, GetValue(values, "accountType", "Asset"));
        SelectComboByText(AccountClassCombo, GetValue(values, "accountClass", "Detail Account"));
        SelectComboByText(StatusCombo, GetValue(values, "status", "Active"));
        OpeningBalanceTextBox.Text = GetValue(values, "openingBalance", "0");
        DescriptionTextBox.Text = GetValue(values, "description");
        LoadParentAccountOptions(GetValue(values, "parentAccount"));
    }

    private void LoadParentAccountOptions(string? selectedParentName)
    {
        var options = new List<ParentAccountOption>
        {
            new(string.Empty, "None (Root Account)", string.Empty)
        };

        var accounts = ReadAccounts();
        var parentNames = accounts
            .Select(item => item.ParentAccount)
            .Where(parent => !string.IsNullOrWhiteSpace(parent))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var account in accounts
                     .Where(item => !_forbiddenParentNames.Contains(item.AccountName))
                     .Where(item => item.IsHeader || parentNames.Contains(item.AccountName))
                     .OrderBy(item => SortableAccountCode(item.AccountCode))
                     .ThenBy(item => item.AccountName, StringComparer.OrdinalIgnoreCase))
        {
            var indent = account.Level > 0
                ? string.Concat(Enumerable.Repeat("-- ", account.Level))
                : string.Empty;
            options.Add(new ParentAccountOption(
                account.AccountName,
                $"{indent}{account.AccountName}",
                account.AccountType));
        }

        ParentAccountCombo.ItemsSource = options;
        ParentAccountCombo.DisplayMemberPath = nameof(ParentAccountOption.DisplayName);
        ParentAccountCombo.SelectedValuePath = nameof(ParentAccountOption.AccountName);

        if (!string.IsNullOrWhiteSpace(selectedParentName) &&
            options.Any(item => string.Equals(item.AccountName, selectedParentName, StringComparison.OrdinalIgnoreCase)))
        {
            ParentAccountCombo.SelectedValue = selectedParentName;
        }
        else
        {
            ParentAccountCombo.SelectedIndex = 0;
        }
    }

    private List<AccountInfo> ReadAccounts()
    {
        var accounts = new List<AccountInfo>();
        foreach (DataRow row in _accountsTable.Rows)
        {
            var accountName = ReadRowText(row, "accountName");
            if (string.IsNullOrWhiteSpace(accountName))
            {
                continue;
            }

            var accountClass = ReadRowText(row, "accountClass");
            var levelText = ReadRowText(row, "level", "0");
            var level = int.TryParse(levelText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedLevel)
                ? parsedLevel
                : 0;

            accounts.Add(new AccountInfo(
                AccountCode: ReadRowText(row, "accountCode"),
                AccountName: accountName,
                AccountType: ReadRowText(row, "accountType"),
                ParentAccount: ReadRowText(row, "parentAccount"),
                IsHeader: accountClass.StartsWith("Header", StringComparison.OrdinalIgnoreCase),
                Level: Math.Max(0, level)));
        }

        return accounts;
    }

    private static HashSet<string> BuildForbiddenParentNames(DataTable table, string? currentAccountName)
    {
        var forbidden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(currentAccountName))
        {
            return forbidden;
        }

        forbidden.Add(currentAccountName);
        var childrenByParent = table.Rows
            .Cast<DataRow>()
            .Select(row => (
                Name: ReadRowText(row, "accountName"),
                Parent: ReadRowText(row, "parentAccount")))
            .Where(item => !string.IsNullOrWhiteSpace(item.Name) && !string.IsNullOrWhiteSpace(item.Parent))
            .GroupBy(item => item.Parent, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                group => group.Key,
                group => group.Select(item => item.Name).ToList(),
                StringComparer.OrdinalIgnoreCase);

        var queue = new Queue<string>();
        queue.Enqueue(currentAccountName);

        while (queue.Count > 0)
        {
            var parent = queue.Dequeue();
            if (!childrenByParent.TryGetValue(parent, out var children))
            {
                continue;
            }

            foreach (var child in children)
            {
                if (forbidden.Add(child))
                {
                    queue.Enqueue(child);
                }
            }
        }

        return forbidden;
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "")
        => values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

    private static string ReadRowText(DataRow row, string columnName, string fallback = "")
    {
        if (!row.Table.Columns.Contains(columnName))
        {
            return fallback;
        }

        var value = row[columnName]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static string SortableAccountCode(string code)
    {
        if (int.TryParse(code, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numeric))
        {
            return numeric.ToString("D12", CultureInfo.InvariantCulture);
        }

        return code;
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

    private static decimal ParseDecimal(string? text, decimal fallback)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }

    private void ParentAccountCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ParentAccountCombo.SelectedItem is not ParentAccountOption option ||
            string.IsNullOrWhiteSpace(option.AccountName) ||
            string.IsNullOrWhiteSpace(option.AccountType))
        {
            return;
        }

        SelectComboByText(FinancialTypeCombo, option.AccountType);
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var accountCode = AccountCodeTextBox.Text.Trim();
        var accountName = AccountNameTextBox.Text.Trim();
        var accountType = (FinancialTypeCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? FinancialTypeCombo.Text.Trim();
        var accountClass = (AccountClassCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? AccountClassCombo.Text.Trim();
        var status = (StatusCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? StatusCombo.Text.Trim();
        var parentAccount = ParentAccountCombo.SelectedValue?.ToString() ?? string.Empty;
        var openingBalance = ParseDecimal(OpeningBalanceTextBox.Text, 0m);

        if (string.IsNullOrWhiteSpace(accountCode))
        {
            MessageBox.Show(this, "Account Code is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(accountName))
        {
            MessageBox.Show(this, "Account Name is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(accountType))
        {
            MessageBox.Show(this, "Account Type is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(accountClass))
        {
            MessageBox.Show(this, "Account Class is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (accountClass.StartsWith("Detail", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(parentAccount))
        {
            MessageBox.Show(this, "Detail accounts must have a parent account.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Values["accountCode"] = accountCode;
        Values["accountName"] = accountName;
        Values["accountType"] = accountType;
        Values["parentAccount"] = parentAccount;
        Values["accountClass"] = accountClass;
        Values["status"] = string.IsNullOrWhiteSpace(status) ? "Active" : status;
        Values["openingBalance"] = openingBalance.ToString("0.00", CultureInfo.InvariantCulture);
        Values["description"] = DescriptionTextBox.Text.Trim();
        Values["level"] = "0";

        DialogResult = true;
        Close();
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private sealed record ParentAccountOption(string AccountName, string DisplayName, string AccountType);

    private sealed record AccountInfo(
        string AccountCode,
        string AccountName,
        string AccountType,
        string ParentAccount,
        bool IsHeader,
        int Level);
}
