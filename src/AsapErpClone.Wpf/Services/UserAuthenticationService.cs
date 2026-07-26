using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class UserAuthenticationService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public UserAuthenticationService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public bool TryAuthenticate(string username, string password, out AuthenticatedUser? user, out string errorMessage)
    {
        user = null;
        errorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            errorMessage = "Username and password are required.";
            return false;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("admin-users", "Users");
        var table = _recordStore.Load(schema);
        if (SystemUserBootstrapService.EnsureSuperAdminRow(table))
        {
            TrySaveUsersTable(schema, table);
        }

        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(candidate =>
                ReadRowText(candidate, "username").Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));

        if (row is null)
        {
            errorMessage = "Invalid username or password.";
            return false;
        }

        var status = ReadRowText(row, "status", "Active");
        if (!status.Equals("Active", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = $"This account is {status}. Contact an administrator.";
            return false;
        }

        var storedPassword = ReadRowText(row, "password");
        if (!storedPassword.Equals(password, StringComparison.Ordinal))
        {
            errorMessage = "Invalid username or password.";
            return false;
        }

        if (row.Table.Columns.Contains("lastLogin"))
        {
            row["lastLogin"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            TrySaveUsersTable(schema, table);
        }

        user = new AuthenticatedUser
        {
            FullName = ReadRowText(row, "fullName", username),
            Username = ReadRowText(row, "username", username),
            Email = ReadRowText(row, "email"),
            Role = ReadRowText(row, "role", "User"),
            IsSuperUser = ReadRowText(row, "username").Equals(SystemSuperAdminDefaults.Username, StringComparison.OrdinalIgnoreCase) ||
                          ReadRowText(row, "isSystemUser").Equals("true", StringComparison.OrdinalIgnoreCase),
            PaymentSupervisionEnabled = ResolvePaymentSupervisionEnabled(ReadRowText(row, "role")),
            LoadFormEnabled = ResolveLoadFormEnabled(ReadRowText(row, "role"))
        };

        return true;
    }

    private bool ResolvePaymentSupervisionEnabled(string roleName)
    {
        // Payment supervision policy is defined per role (see the Roles settings module).
        // Unknown/blank roles default to supervised.
        var roleLookup = new RoleLookupService(_recordStore, _schemaCatalog);
        return roleLookup.IsPaymentSupervisionEnabledForRole(roleName);
    }

    private bool ResolveLoadFormEnabled(string roleName)
    {
        // Load Form availability is defined per role. Unknown/blank roles default to enabled.
        var roleLookup = new RoleLookupService(_recordStore, _schemaCatalog);
        return roleLookup.IsLoadFormEnabledForRole(roleName);
    }

    private static string ReadRowText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private void TrySaveUsersTable(ModuleSchema schema, DataTable table)
    {
        try
        {
            _recordStore.Save(schema, table);
        }
        catch (InvalidOperationException ex) when (IsConcurrentUsersUpdate(ex))
        {
            // Best-effort save during login. Another window updated users first.
            // We should not block sign-in if credentials are already valid.
        }
    }

    private static bool IsConcurrentUsersUpdate(InvalidOperationException ex) =>
        ex.Message.Contains("modified in another window", StringComparison.OrdinalIgnoreCase);
}
