using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class SystemUserBootstrapService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public SystemUserBootstrapService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public void EnsureSuperAdminExists()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("admin-users", "Users");
        var table = _recordStore.Load(schema);
        if (EnsureSuperAdminRow(table))
        {
            TrySaveUsersTable(schema, table);
        }
    }

    public static bool IsProtectedSuperAdmin(DataRow row)
    {
        var username = ReadRowText(row, "username");
        if (username.Equals(SystemSuperAdminDefaults.Username, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IsTruthy(row, "isSystemUser");
    }

    private static bool IsTruthy(DataRow row, string columnName)
    {
        if (!row.Table.Columns.Contains(columnName))
        {
            return false;
        }

        var value = row[columnName];
        return value switch
        {
            bool boolean => boolean,
            null or DBNull => false,
            _ => IsTruthyText(value.ToString())
        };
    }

    private static bool IsTruthyText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("1", StringComparison.Ordinal) ||
               value.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    public static bool EnsureSuperAdminRow(DataTable table)
    {
        var adminRow = FindSuperAdminRow(table);
        var isNewRow = adminRow is null;

        if (isNewRow)
        {
            adminRow = table.NewRow();
            table.Rows.Add(adminRow);
            ApplySeedValues(adminRow);
            return true;
        }

        var changed = false;
        changed |= SetIfEmpty(adminRow!, "fullName", SystemSuperAdminDefaults.FullName);
        changed |= SetIfEmpty(adminRow, "username", SystemSuperAdminDefaults.Username);
        changed |= SetIfEmpty(adminRow, "password", SystemSuperAdminDefaults.Password);
        changed |= SetIfEmpty(adminRow, "email", SystemSuperAdminDefaults.Email);
        changed |= SetIfEmpty(adminRow, "role", SystemSuperAdminDefaults.Role);
        changed |= SetIfEmpty(adminRow, "status", SystemSuperAdminDefaults.Status);
        changed |= SetIfEmpty(adminRow, "isSystemUser", SystemSuperAdminDefaults.IsSystemUser);
        changed |= MigrateLegacyBuiltInPassword(adminRow);
        return changed;
    }

    private static DataRow? FindSuperAdminRow(DataTable table)
    {
        foreach (DataRow row in table.Rows)
        {
            var username = ReadRowText(row, "username");
            var systemUser = ReadRowText(row, "isSystemUser");
            if (username.Equals(SystemSuperAdminDefaults.Username, StringComparison.OrdinalIgnoreCase) ||
                systemUser.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                return row;
            }
        }

        return null;
    }

    private static void ApplySeedValues(DataRow row)
    {
        SetColumn(row, "fullName", SystemSuperAdminDefaults.FullName);
        SetColumn(row, "username", SystemSuperAdminDefaults.Username);
        SetColumn(row, "password", SystemSuperAdminDefaults.Password);
        SetColumn(row, "email", SystemSuperAdminDefaults.Email);
        SetColumn(row, "role", SystemSuperAdminDefaults.Role);
        SetColumn(row, "status", SystemSuperAdminDefaults.Status);
        SetColumn(row, "isSystemUser", SystemSuperAdminDefaults.IsSystemUser);
    }

    private static void SetColumn(DataRow row, string columnName, string value)
    {
        if (row.Table.Columns.Contains(columnName))
        {
            row[columnName] = value;
        }
    }

    private static bool SetIfEmpty(DataRow row, string columnName, string value)
    {
        if (!row.Table.Columns.Contains(columnName))
        {
            return false;
        }

        var current = row[columnName]?.ToString()?.Trim();
        if (!string.IsNullOrWhiteSpace(current))
        {
            return false;
        }

        row[columnName] = value;
        return true;
    }

    private static bool MigrateLegacyBuiltInPassword(DataRow row)
    {
        if (!row.Table.Columns.Contains("password"))
        {
            return false;
        }

        var username = ReadRowText(row, "username");
        var password = ReadRowText(row, "password");
        if (!username.Equals(SystemSuperAdminDefaults.Username, StringComparison.OrdinalIgnoreCase) ||
            !password.Equals("admin", StringComparison.Ordinal))
        {
            return false;
        }

        row["password"] = SystemSuperAdminDefaults.Password;
        return true;
    }

    private static string ReadRowText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }

    private void TrySaveUsersTable(ModuleSchema schema, DataTable table)
    {
        try
        {
            _recordStore.Save(schema, table);
        }
        catch (InvalidOperationException ex) when (IsConcurrentUsersUpdate(ex))
        {
            // Another window/process updated the Users module first.
            // Bootstrapping is best-effort and should not block startup.
        }
    }

    private static bool IsConcurrentUsersUpdate(InvalidOperationException ex) =>
        ex.Message.Contains("modified in another window", StringComparison.OrdinalIgnoreCase);
}
