using System.Data;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Seeds Chart of Accounts with a standard small-business GL structure,
/// including accounts required for sales, purchase, and inventory posting.
/// </summary>
public static class ChartOfAccountDefaultRecordsService
{
    private sealed record DefaultAccount(
        string Code,
        string Name,
        string Type,
        string Parent,
        string AccountClass,
        string Description);

    private static readonly DefaultAccount[] DefaultAccounts =
    [
        new("1100", "Assets", "Asset", "", "Header (Group)", "Asset accounts group."),
        new("1101", "Cash", "Asset", "Assets", "Detail Account", "Petty cash and on-hand cash."),
        new("1102", "Bank", "Asset", "Assets", "Detail Account", "Bank and mobile wallet balances."),
        new("1110", "Accounts Receivable", "Asset", "Assets", "Detail Account", "Customer balances (required for sales posting)."),
        new("1120", "Inventory", "Asset", "Assets", "Detail Account", "Stock on hand (required for purchase and COGS posting)."),
        new("1130", "Prepaid Expenses", "Asset", "Assets", "Detail Account", "Prepaid rent, insurance, and similar."),
        new("1200", "Liability", "Liability", "", "Header (Group)", "Liability accounts group."),
        new("2101", "Accounts Payable", "Liability", "Liability", "Detail Account", "Supplier balances (required for purchase posting)."),
        new("2110", "Sales Tax Payable", "Liability", "Liability", "Detail Account", "Output tax collected on sales."),
        new("2120", "Accrued Expenses", "Liability", "Liability", "Detail Account", "Expenses incurred but not yet paid."),
        new("3000", "Equity", "Equity", "", "Header (Group)", "Owner equity accounts group."),
        new("3101", "Owner's Capital", "Equity", "Equity", "Detail Account", "Owner or partner capital."),
        new("3201", "Retained Earnings", "Equity", "Equity", "Detail Account", "Accumulated profit and loss."),
        new("4000", "Revenue", "Revenue", "", "Header (Group)", "Income accounts group."),
        new("4101", "Sales Revenue", "Revenue", "Revenue", "Detail Account", "Product and service sales (required for sales posting)."),
        new("4201", "Other Income", "Revenue", "Revenue", "Detail Account", "Miscellaneous income."),
        new("5000", "Expenses", "Expense", "", "Header (Group)", "Expense accounts group."),
        new("5101", "Cost of Goods Sold", "Expense", "Expenses", "Detail Account", "Inventory cost on sales (required for COGS posting)."),
        new("5201", "Salaries Expense", "Expense", "Expenses", "Detail Account", "Payroll and wages."),
        new("5202", "Rent Expense", "Expense", "Expenses", "Detail Account", "Office and store rent."),
        new("5203", "Utilities Expense", "Expense", "Expenses", "Detail Account", "Electricity, water, and internet."),
        new("5204", "Office Supplies", "Expense", "Expenses", "Detail Account", "Stationery and consumables."),
        new("5205", "Depreciation Expense", "Expense", "Expenses", "Detail Account", "Fixed asset depreciation.")
    ];

    public static int ReplaceWithDefaults(DataTable table)
    {
        table.Clear();

        foreach (var account in DefaultAccounts)
        {
            var row = table.NewRow();
            row["accountCode"] = account.Code;
            row["accountName"] = account.Name;
            row["accountType"] = account.Type;
            row["parentAccount"] = account.Parent;
            row["accountClass"] = account.AccountClass;
            row["status"] = "Active";
            row["openingBalance"] = "0.00";
            row["level"] = string.IsNullOrWhiteSpace(account.Parent) ? "0" : "1";
            row["description"] = account.Description;
            table.Rows.Add(row);
        }

        return table.Rows.Count;
    }
}
