using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class PaymentAccountLookupService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog? _schemaCatalog;

    public PaymentAccountLookupService(JsonRecordStore recordStore, ModuleSchemaCatalog? schemaCatalog = null)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<string> LoadPaymentAccountOptions(bool includePlaceholder = true)
    {
        var options = new List<string>();
        if (includePlaceholder)
        {
            options.Add("-- Select Account --");
        }

        try
        {
            var chartTable = _recordStore.Load(ResolveChartSchema());
            var accounts = chartTable.Rows
                .Cast<DataRow>()
                .Where(IsSelectableChartAccount)
                .Select(FormatChartAccountLabel)
                .Where(label => !string.IsNullOrWhiteSpace(label))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(label => label, StringComparer.OrdinalIgnoreCase);

            options.AddRange(accounts);
        }
        catch
        {
            // Keep placeholder only when chart of accounts cannot be loaded.
        }

        return options;
    }

    public void BindPaymentAccountComboBox(
        System.Windows.Controls.ComboBox comboBox,
        string? selectedValue = null)
    {
        var options = LoadPaymentAccountOptions().ToList();
        comboBox.ItemsSource = options;

        if (!string.IsNullOrWhiteSpace(selectedValue))
        {
            var trimmed = selectedValue.Trim();
            var match = options.FirstOrDefault(item =>
                item.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                comboBox.SelectedItem = match;
                return;
            }

            if (!trimmed.StartsWith("--", StringComparison.Ordinal))
            {
                options.Add(trimmed);
                comboBox.ItemsSource = options;
                comboBox.SelectedItem = trimmed;
                return;
            }
        }

        comboBox.SelectedIndex = 0;
    }

    public static bool IsPlaceholderAccount(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        value.Trim().StartsWith("--", StringComparison.Ordinal);

    private static bool IsSelectableChartAccount(DataRow row)
    {
        var accountName = ReadText(row, "accountName");
        if (string.IsNullOrWhiteSpace(accountName))
        {
            return false;
        }

        var status = ReadText(row, "status", "Active");
        if (!status.Equals("Active", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var accountClass = ReadText(row, "accountClass", "Detail Account");
        return !accountClass.Contains("Header", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatChartAccountLabel(DataRow row)
    {
        var accountCode = ReadText(row, "accountCode");
        var accountName = ReadText(row, "accountName");
        return string.IsNullOrWhiteSpace(accountCode)
            ? accountName
            : $"{accountCode} - {accountName}";
    }

    private ModuleSchema ResolveChartSchema()
    {
        if (_schemaCatalog is not null)
        {
            return _schemaCatalog.GetSchemaOrDefault("accounting-chart-of-accounts", "Chart of Accounts");
        }

        return new ModuleSchema
        {
            Id = "accounting-chart-of-accounts",
            Title = "Chart of Accounts",
            StorageFile = "chart-of-accounts.json",
            Fields =
            [
                new FieldSchema { Key = "accountCode", Label = "Code" },
                new FieldSchema { Key = "accountName", Label = "Account Name", Required = true },
                new FieldSchema { Key = "accountClass", Label = "Account Class" },
                new FieldSchema { Key = "status", Label = "Status" }
            ]
        };
    }

    private static string ReadText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }
}
