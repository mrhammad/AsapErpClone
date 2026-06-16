using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Ensures GL accounts required for sales/purchase posting exist in Chart of Accounts.
/// </summary>
public sealed class ChartOfAccountPostingSetupService
{
    private static readonly (string Name, string Type, string Parent)[] RequiredAccounts =
    [
        ("Cash", "Asset", "Assets"),
        ("Bank", "Asset", "Assets"),
        ("Accounts Receivable", "Asset", "Assets"),
        ("Inventory", "Asset", "Assets"),
        ("Accounts Payable", "Liability", "Liability"),
        ("Sales Revenue", "Revenue", "Revenue"),
        ("Cost of Goods Sold", "Expense", "Expenses"),
        ("Sales Tax Payable", "Liability", "Liability"),
        ("Input Tax Receivable", "Asset", "Assets"),
        ("Withholding Tax Receivable", "Asset", "Assets"),
        ("Bank Charges", "Expense", "Expenses")
    ];

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public ChartOfAccountPostingSetupService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<string> EnsureRequiredAccounts()
    {
        var chartSchema = _schemaCatalog.GetSchemaOrDefault("accounting-chart-of-accounts", "Chart of Accounts");
        var chartTable = _recordStore.Load(chartSchema);
        var changes = new List<string>();

        EnsureHeaderGroup(chartTable, "Assets", "Asset", "1100", changes);
        EnsureHeaderGroup(chartTable, "Liability", "Liability", "1200", changes);
        EnsureHeaderGroup(chartTable, "Liabilities", "Liability", "1200", changes);
        EnsureHeaderGroup(chartTable, "Revenue", "Revenue", "1400", changes);
        EnsureHeaderGroup(chartTable, "Expenses", "Expense", "1500", changes);

        foreach (var (name, type, parent) in RequiredAccounts)
        {
            var row = FindAccountByName(chartTable, name);
            if (row is null)
            {
                AddDetailAccount(chartTable, name, type, ResolveParent(chartTable, parent, type), NextCode(chartTable, type));
                changes.Add($"Added '{name}' ({type}).");
                continue;
            }

            if (!ReadText(row, "accountType").Equals(type, StringComparison.OrdinalIgnoreCase))
            {
                row["accountType"] = type;
                changes.Add($"Updated '{name}' type to {type}.");
            }

            if (ReadText(row, "accountClass").Contains("Header", StringComparison.OrdinalIgnoreCase))
            {
                row["accountClass"] = "Detail Account";
                changes.Add($"Changed '{name}' to Detail Account.");
            }

            if (!ReadText(row, "status").Equals("Active", StringComparison.OrdinalIgnoreCase))
            {
                row["status"] = "Active";
                changes.Add($"Activated '{name}'.");
            }

            var currentParent = ReadText(row, "parentAccount");
            if (string.IsNullOrWhiteSpace(currentParent))
            {
                row["parentAccount"] = ResolveParent(chartTable, parent, type);
                changes.Add($"Linked '{name}' to parent '{row["parentAccount"]}'.");
            }
        }

        if (changes.Count > 0)
        {
            _recordStore.Save(chartSchema, chartTable);
        }

        return changes;
    }

    private static void EnsureHeaderGroup(DataTable table, string name, string type, string defaultCode, IList<string> changes)
    {
        if (FindAccountByName(table, name) is not null)
        {
            return;
        }

        var row = table.NewRow();
        row["accountCode"] = defaultCode;
        row["accountName"] = name;
        row["accountType"] = type;
        row["parentAccount"] = string.Empty;
        row["accountClass"] = "Header (Group)";
        row["status"] = "Active";
        row["openingBalance"] = "0.00";
        row["level"] = "0";
        row["description"] = "System group for posting.";
        table.Rows.Add(row);
        changes.Add($"Added group '{name}'.");
    }

    private static void AddDetailAccount(DataTable table, string name, string type, string parent, string code)
    {
        var row = table.NewRow();
        row["accountCode"] = code;
        row["accountName"] = name;
        row["accountType"] = type;
        row["parentAccount"] = parent;
        row["accountClass"] = "Detail Account";
        row["status"] = "Active";
        row["openingBalance"] = "0.00";
        row["level"] = "1";
        row["description"] = "Required for ERP auto-posting.";
        table.Rows.Add(row);
    }

    private static string ResolveParent(DataTable table, string preferredParent, string accountType)
    {
        if (FindAccountByName(table, preferredParent) is not null)
        {
            return preferredParent;
        }

        return accountType switch
        {
            "Asset" => FindAccountByName(table, "Assets") is not null ? "Assets" : preferredParent,
            "Liability" => FindAccountByName(table, "Liability") is not null
                ? "Liability"
                : FindAccountByName(table, "Liabilities") is not null ? "Liabilities" : preferredParent,
            "Revenue" => FindAccountByName(table, "Revenue") is not null ? "Revenue" : preferredParent,
            "Expense" => FindAccountByName(table, "Expenses") is not null ? "Expenses" : preferredParent,
            _ => preferredParent
        };
    }

    private static string NextCode(DataTable table, string accountType)
    {
        var prefix = accountType switch
        {
            "Asset" => "11",
            "Liability" => "21",
            "Revenue" => "40",
            "Expense" => "51",
            _ => "99"
        };

        var max = 0;
        foreach (DataRow row in table.Rows)
        {
            var code = ReadText(row, "accountCode");
            if (code.StartsWith(prefix, StringComparison.Ordinal) &&
                int.TryParse(code, NumberStyles.Any, CultureInfo.InvariantCulture, out var numeric))
            {
                max = Math.Max(max, numeric);
            }
        }

        return max > 0 ? (max + 1).ToString(CultureInfo.InvariantCulture) : $"{prefix}01";
    }

    private static DataRow? FindAccountByName(DataTable table, string accountName) =>
        table.Rows.Cast<DataRow>()
            .FirstOrDefault(row => ReadText(row, "accountName").Equals(accountName, StringComparison.OrdinalIgnoreCase));

    private static string ReadText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }
}
