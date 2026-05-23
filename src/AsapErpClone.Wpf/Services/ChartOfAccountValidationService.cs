using System.Data;

namespace AsapErpClone.Wpf.Services;

public sealed class ChartOfAccountValidationService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public ChartOfAccountValidationService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public ChartAccount ResolvePostingAccount(string requestedAccountName, string? expectedAccountType = null, bool requireParent = true)
    {
        if (string.IsNullOrWhiteSpace(requestedAccountName))
        {
            throw new InvalidOperationException("Chart account name is required for posting.");
        }

        var chartSchema = _schemaCatalog.GetSchemaOrDefault("accounting-chart-of-accounts", "Chart of Accounts");
        var chartTable = _recordStore.Load(chartSchema);
        if (chartTable.Rows.Count == 0)
        {
            throw new InvalidOperationException("Chart of Accounts is empty. Create required accounts before posting transactions.");
        }

        var row = FindAccountRow(chartTable, requestedAccountName);
        if (row is null)
        {
            throw new InvalidOperationException(
                $"Chart account '{requestedAccountName}' was not found. Create it as an active detail account first.");
        }

        var accountName = ReadRowText(row, "accountName", requestedAccountName);
        var accountCode = ReadRowText(row, "accountCode");
        var accountType = ReadRowText(row, "accountType");
        var parentAccount = ReadRowText(row, "parentAccount");
        var accountClass = ResolveAccountClass(chartTable, row);
        var isActive = ResolveIsActive(row);

        if (!string.IsNullOrWhiteSpace(expectedAccountType) &&
            !accountType.Equals(expectedAccountType, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Chart account '{accountName}' must be of type '{expectedAccountType}', but current type is '{accountType}'.");
        }

        if (!isActive)
        {
            throw new InvalidOperationException(
                $"Chart account '{accountName}' is inactive. Activate it before posting transactions.");
        }

        if (accountClass.StartsWith("Header", StringComparison.OrdinalIgnoreCase) ||
            HasDirectChildren(chartTable, accountName))
        {
            throw new InvalidOperationException(
                $"Chart account '{accountName}' is a header/group account and cannot be used for transaction posting.");
        }

        if (requireParent && string.IsNullOrWhiteSpace(parentAccount))
        {
            throw new InvalidOperationException(
                $"Chart account '{accountName}' must be linked to a parent group account before posting.");
        }

        return new ChartAccount(
            AccountCode: accountCode,
            AccountName: accountName,
            AccountType: accountType,
            ParentAccount: parentAccount);
    }

    private static DataRow? FindAccountRow(DataTable table, string accountName)
    {
        foreach (DataRow row in table.Rows)
        {
            if (ReadRowText(row, "accountName").Equals(accountName, StringComparison.OrdinalIgnoreCase))
            {
                return row;
            }
        }

        return null;
    }

    private static bool ResolveIsActive(DataRow row)
    {
        var status = ReadRowText(row, "status");
        if (!string.IsNullOrWhiteSpace(status))
        {
            return !status.Equals("Inactive", StringComparison.OrdinalIgnoreCase);
        }

        var activeRaw = ReadRowText(row, "active");
        if (!string.IsNullOrWhiteSpace(activeRaw))
        {
            return activeRaw.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                   activeRaw.Equals("1", StringComparison.OrdinalIgnoreCase) ||
                   activeRaw.Equals("yes", StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private static string ResolveAccountClass(DataTable table, DataRow row)
    {
        var accountClass = ReadRowText(row, "accountClass");
        if (!string.IsNullOrWhiteSpace(accountClass))
        {
            return accountClass;
        }

        var accountName = ReadRowText(row, "accountName");
        if (HasDirectChildren(table, accountName))
        {
            return "Header (Group)";
        }

        return "Detail Account";
    }

    private static bool HasDirectChildren(DataTable table, string parentAccountName)
    {
        if (string.IsNullOrWhiteSpace(parentAccountName))
        {
            return false;
        }

        foreach (DataRow row in table.Rows)
        {
            if (ReadRowText(row, "parentAccount").Equals(parentAccountName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string ReadRowText(DataRow row, string columnName, string fallback = "")
    {
        if (!row.Table.Columns.Contains(columnName))
        {
            return fallback;
        }

        var value = row[columnName]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }
}

public sealed record ChartAccount(
    string AccountCode,
    string AccountName,
    string AccountType,
    string ParentAccount);
