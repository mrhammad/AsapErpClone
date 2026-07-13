using System.Data;
using System.Globalization;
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

    /// <summary>
    /// Payment account names for report filters (registry + accounts referenced on documents).
    /// </summary>
    public IReadOnlyList<string> LoadReportFilterAccountNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var label in LoadPaymentAccountOptions(includePlaceholder: false, activeOnly: false))
        {
            var name = ExtractAccountName(label);
            if (!string.IsNullOrWhiteSpace(name))
            {
                names.Add(name);
            }
        }

        try
        {
            foreach (var payment in new DocumentPaymentStore().LoadAll())
            {
                var name = ExtractAccountName(payment.PaymentAccount);
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }
        }
        catch
        {
            // Ignore payment store read failures.
        }

        AppendPaymentAccountsFromModule(names, "sales-list", "paymentAccount");
        AppendPaymentAccountsFromModule(names, "purchases-list", "paymentAccount");

        return names
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool MatchesPaymentAccountFilter(string? selectedPaymentAccount, string ledgerAccountName)
    {
        if (string.IsNullOrWhiteSpace(selectedPaymentAccount) ||
            selectedPaymentAccount.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(ledgerAccountName))
        {
            return false;
        }

        var paymentAccountName = ExtractAccountName(selectedPaymentAccount);
        if (ledgerAccountName.Equals(paymentAccountName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var linkedChartAccount = TryResolveLinkedChartAccountName(paymentAccountName);
        return !string.IsNullOrWhiteSpace(linkedChartAccount) &&
               ledgerAccountName.Equals(linkedChartAccount, StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<string> LoadPaymentAccountOptions(bool includePlaceholder = true, bool activeOnly = true)
    {
        var options = new List<string>();
        if (includePlaceholder)
        {
            options.Add("-- Select Payment Account --");
        }

        try
        {
            var schema = ResolvePaymentAccountSchema();
            var table = _recordStore.Load(schema);
            if (_schemaCatalog is not null)
            {
                try
                {
                    new PaymentAccountLedgerService(_recordStore, _schemaCatalog)
                        .SyncStoredBalances(schema, table);
                }
                catch
                {
                    // Fall back to stored balance values when ledger sync fails.
                }
            }

            var rows = table.Rows.Cast<DataRow>().ToList();
            var accounts = rows
                .Where(row => !activeOnly || IsActivePaymentAccount(row))
                .Select(row => FormatPaymentAccountLabel(row, activeOnly: true))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (activeOnly && accounts.Count == 0 && rows.Count > 0)
            {
                accounts = rows
                    .Select(row => FormatPaymentAccountLabel(row, activeOnly: false))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            options.AddRange(accounts);
        }
        catch
        {
            // Keep placeholder only when payment accounts cannot be loaded.
        }

        return options;
    }

    public IReadOnlyList<string> LoadLinkedChartAccountOptions()
    {
        try
        {
            var chartTable = _recordStore.Load(ResolveChartSchema());
            return chartTable.Rows
                .Cast<DataRow>()
                .Where(IsSelectableChartAccount)
                .Select(FormatChartAccountLabel)
                .Where(label => !string.IsNullOrWhiteSpace(label))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(label => label, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public void BindPaymentAccountComboBox(
        System.Windows.Controls.ComboBox comboBox,
        string? selectedValue = null,
        bool activeOnly = true)
    {
        var options = LoadPaymentAccountOptions(activeOnly: activeOnly).ToList();
        comboBox.ItemsSource = options;
        comboBox.IsEditable = false;

        if (!string.IsNullOrWhiteSpace(selectedValue))
        {
            var trimmed = ExtractAccountName(selectedValue);
            var match = options.FirstOrDefault(item =>
                ExtractAccountName(item).Equals(trimmed, StringComparison.OrdinalIgnoreCase) ||
                item.Equals(selectedValue.Trim(), StringComparison.OrdinalIgnoreCase));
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

    public static string ExtractAccountName(string? displayLabel)
    {
        if (string.IsNullOrWhiteSpace(displayLabel))
        {
            return string.Empty;
        }

        var trimmed = displayLabel.Trim();
        const string inactiveSuffix = " (Inactive)";
        if (trimmed.EndsWith(inactiveSuffix, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^inactiveSuffix.Length].Trim();
        }

        // Strip trailing balance display, e.g. "Alfa Digital (5000.00)".
        if (trimmed.EndsWith(')'))
        {
            var open = trimmed.LastIndexOf(" (", StringComparison.Ordinal);
            if (open > 0)
            {
                var inside = trimmed[(open + 2)..^1].Trim();
                if (decimal.TryParse(inside, NumberStyles.Number, CultureInfo.InvariantCulture, out _) ||
                    decimal.TryParse(inside, NumberStyles.Number, CultureInfo.CurrentCulture, out _))
                {
                    return trimmed[..open].Trim();
                }
            }
        }

        return trimmed;
    }

    /// <summary>
    /// Resolves the chart-of-accounts name linked to a payment account (e.g. "Bank Account" → "Bank").
    /// </summary>
    public string? TryResolveLinkedChartAccountName(string? paymentAccountLabel)
    {
        var paymentAccountName = ExtractAccountName(paymentAccountLabel);
        if (string.IsNullOrWhiteSpace(paymentAccountName))
        {
            return null;
        }

        try
        {
            var table = _recordStore.Load(ResolvePaymentAccountSchema());
            foreach (DataRow row in table.Rows)
            {
                if (!ReadText(row, "accountName").Equals(paymentAccountName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var linked = ReadText(row, "linkedAccount");
                return string.IsNullOrWhiteSpace(linked)
                    ? null
                    : ExtractChartAccountName(linked);
            }
        }
        catch
        {
            // Fall back to method-based defaults when payment accounts cannot be loaded.
        }

        return null;
    }

    public bool IsKnownPaymentAccount(string? paymentAccountLabel)
    {
        var paymentAccountName = ExtractAccountName(paymentAccountLabel);
        if (string.IsNullOrWhiteSpace(paymentAccountName))
        {
            return false;
        }

        try
        {
            var table = _recordStore.Load(ResolvePaymentAccountSchema());
            return table.Rows.Cast<DataRow>().Any(row =>
                ReadText(row, "accountName").Equals(paymentAccountName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    public static string ExtractChartAccountName(string? linkedAccountLabel)
    {
        if (string.IsNullOrWhiteSpace(linkedAccountLabel))
        {
            return string.Empty;
        }

        var trimmed = linkedAccountLabel.Trim();
        var dashIndex = trimmed.IndexOf(" - ", StringComparison.Ordinal);
        if (dashIndex > 0 && dashIndex < trimmed.Length - 3)
        {
            return trimmed[(dashIndex + 3)..].Trim();
        }

        return trimmed;
    }

    private static bool IsActivePaymentAccount(DataRow row)
    {
        var status = ReadText(row, "status");
        if (string.IsNullOrWhiteSpace(status))
        {
            return true;
        }

        if (status.Contains("Inactive", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return status.Contains("Active", StringComparison.OrdinalIgnoreCase) ||
               !status.Contains("ComboBoxItem", StringComparison.Ordinal);
    }

    private static string FormatPaymentAccountLabel(DataRow row, bool activeOnly)
    {
        var name = ReadText(row, "accountName");
        if (string.IsNullOrWhiteSpace(name))
        {
            name = ReadText(row, "accountNumber");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var balance = ReadBalance(row);
        var label = $"{name} ({balance.ToString("0.00", CultureInfo.InvariantCulture)})";

        if (!activeOnly && !IsActivePaymentAccount(row))
        {
            return $"{label} (Inactive)";
        }

        return label;
    }

    private static decimal ReadBalance(DataRow row)
    {
        var balanceText = ReadText(row, "balance");
        if (string.IsNullOrWhiteSpace(balanceText))
        {
            balanceText = ReadText(row, "openingBalance", "0");
        }

        if (decimal.TryParse(balanceText, NumberStyles.Any, CultureInfo.InvariantCulture, out var balance) ||
            decimal.TryParse(balanceText, NumberStyles.Any, CultureInfo.CurrentCulture, out balance))
        {
            return balance;
        }

        return 0m;
    }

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

    private ModuleSchema ResolvePaymentAccountSchema()
    {
        if (_schemaCatalog is not null)
        {
            return _schemaCatalog.GetSchemaOrDefault("accounting-payment-accounts", "Payment Accounts");
        }

        return new ModuleSchema
        {
            Id = "accounting-payment-accounts",
            Title = "Payment Accounts",
            StorageFile = "payment-accounts.json",
            Fields =
            [
                new FieldSchema { Key = "accountName", Label = "Account Name", Required = true },
                new FieldSchema { Key = "accountNumber", Label = "Account Number" },
                new FieldSchema { Key = "bankName", Label = "Bank Name" },
                new FieldSchema { Key = "branchName", Label = "Branch Name" },
                new FieldSchema { Key = "linkedAccount", Label = "Linked Account" },
                new FieldSchema { Key = "openingBalance", Label = "Opening Balance", Type = "currency" },
                new FieldSchema { Key = "balance", Label = "Balance", Type = "currency" },
                new FieldSchema { Key = "status", Label = "Status" },
                new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
            ]
        };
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

    private void AppendPaymentAccountsFromModule(HashSet<string> names, string moduleId, string columnName)
    {
        try
        {
            var table = _recordStore.Load(ResolveModuleSchema(moduleId));
            if (!table.Columns.Contains(columnName))
            {
                return;
            }

            foreach (DataRow row in table.Rows)
            {
                var name = ExtractAccountName(ReadText(row, columnName));
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }
        }
        catch
        {
            // Ignore module read failures.
        }
    }

    private ModuleSchema ResolveModuleSchema(string moduleId) =>
        _schemaCatalog?.GetSchemaOrDefault(moduleId, moduleId) ??
        new ModuleSchema { Id = moduleId, Title = moduleId, StorageFile = $"{moduleId}.json" };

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
