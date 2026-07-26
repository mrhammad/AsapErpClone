using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Provides role lookups used by the Users module (role dropdown) and by the
/// authentication flow (resolving whether a role enforces payment supervision).
/// Roles are stored in the <c>admin-roles</c> module.
/// </summary>
public sealed class RoleLookupService
{
    public const string ModuleId = "admin-roles";

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public RoleLookupService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    /// <summary>Seeds the built-in roles the first time the roles module is used.</summary>
    public void EnsureDefaultRoles()
    {
        var schema = ResolveSchema();
        var table = _recordStore.Load(schema);
        if (EnsureDefaultRoleRows(table))
        {
            TrySave(schema, table);
        }
    }

    public IReadOnlyList<string> GetActiveRoleNames()
    {
        var schema = ResolveSchema();
        var table = _recordStore.Load(schema);

        return table.Rows.Cast<DataRow>()
            .Where(IsActive)
            .Select(row => ReadText(row, "roleName"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Returns whether payment supervision applies to a given role. Unknown or
    /// blank roles default to enabled (supervised) to stay on the safe side.
    /// </summary>
    public bool IsPaymentSupervisionEnabledForRole(string roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName))
        {
            return true;
        }

        var schema = ResolveSchema();
        var table = _recordStore.Load(schema);

        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(candidate =>
                ReadText(candidate, "roleName").Equals(roleName.Trim(), StringComparison.OrdinalIgnoreCase));

        if (row is null)
        {
            return true;
        }

        return IsTruthy(ReadText(row, "paymentSupervision"), fallback: true);
    }

    /// <summary>
    /// Returns whether the Load Form workflow/features are available to a given role.
    /// Unknown or blank roles default to enabled.
    /// </summary>
    public bool IsLoadFormEnabledForRole(string roleName)
    {
        if (string.IsNullOrWhiteSpace(roleName))
        {
            return true;
        }

        var schema = ResolveSchema();
        var table = _recordStore.Load(schema);

        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(candidate =>
                ReadText(candidate, "roleName").Equals(roleName.Trim(), StringComparison.OrdinalIgnoreCase));

        if (row is null)
        {
            return true;
        }

        return IsTruthy(ReadText(row, "loadFormEnabled"), fallback: true);
    }

    public static bool EnsureDefaultRoleRows(DataTable table)
    {
        var changed = false;
        // "Super Admin" matches the built-in bootstrap user role name.
        changed |= EnsureRole(table, "Super Admin", paymentSupervision: false, loadFormEnabled: true, "Built-in super administrator. Configure Load Form and payment supervision like any other role.");
        changed |= EnsureRole(table, "Administrator", paymentSupervision: false, loadFormEnabled: true, "Full access. Payments apply immediately without supervision.");
        changed |= EnsureRole(table, "User", paymentSupervision: true, loadFormEnabled: true, "Standard user. Payments are held for supervision approval.");
        return changed;
    }

    private static bool EnsureRole(DataTable table, string roleName, bool paymentSupervision, bool loadFormEnabled, string description)
    {
        var exists = table.Rows.Cast<DataRow>()
            .Any(row => ReadText(row, "roleName").Equals(roleName, StringComparison.OrdinalIgnoreCase));
        if (exists)
        {
            return false;
        }

        var row = table.NewRow();
        SetColumn(row, "roleName", roleName);
        SetColumn(row, "paymentSupervision", paymentSupervision ? "true" : "false");
        SetColumn(row, "loadFormEnabled", loadFormEnabled ? "true" : "false");
        SetColumn(row, "status", "Active");
        SetColumn(row, "description", description);
        SetColumn(row, "isSystemRole", "true");
        table.Rows.Add(row);
        return true;
    }

    private ModuleSchema ResolveSchema() => _schemaCatalog.GetSchemaOrDefault(ModuleId, "Roles");

    private void TrySave(ModuleSchema schema, DataTable table)
    {
        try
        {
            _recordStore.Save(schema, table);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("modified in another window", StringComparison.OrdinalIgnoreCase))
        {
            // Seeding is best-effort; another window already saved roles.
        }
    }

    private static bool IsActive(DataRow row)
    {
        var status = ReadText(row, "status");
        return string.IsNullOrWhiteSpace(status) ||
               status.Equals("Active", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTruthy(string value, bool fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        return !(value.Equals("false", StringComparison.OrdinalIgnoreCase) ||
                 value.Equals("no", StringComparison.OrdinalIgnoreCase) ||
                 value.Equals("0", StringComparison.Ordinal));
    }

    private static void SetColumn(DataRow row, string column, string value)
    {
        if (row.Table.Columns.Contains(column))
        {
            row[column] = value;
        }
    }

    private static string ReadText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }
}
