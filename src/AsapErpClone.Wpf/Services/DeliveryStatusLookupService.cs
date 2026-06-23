using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class DeliveryStatusLookupService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog? _schemaCatalog;

    public DeliveryStatusLookupService(JsonRecordStore recordStore, ModuleSchemaCatalog? schemaCatalog = null)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<string> LoadActiveStatusNames()
    {
        return LoadActiveStatuses()
            .Select(item => item.StatusName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public string ResolveDefaultStatusName()
    {
        var active = LoadActiveStatuses();
        var defaultStatus = active.FirstOrDefault(item => item.IsDefault);
        if (defaultStatus is not null)
        {
            return defaultStatus.StatusName;
        }

        var pending = ResolveSystemStatusName(DeliveryStatusSystemTags.Pending);
        if (!string.IsNullOrWhiteSpace(pending))
        {
            return pending;
        }

        return active.FirstOrDefault()?.StatusName ?? LoadFormDeliveryStatuses.Pending;
    }

    public string? ResolveSystemStatusName(string systemTag)
    {
        if (string.IsNullOrWhiteSpace(systemTag))
        {
            return null;
        }

        var match = LoadActiveStatuses()
            .FirstOrDefault(item => item.SystemTag.Equals(systemTag, StringComparison.OrdinalIgnoreCase));
        return match?.StatusName;
    }

    public bool IsEligibleForLoadForm(string? statusName)
    {
        if (string.IsNullOrWhiteSpace(statusName))
        {
            return true;
        }

        var configured = LoadAllStatuses()
            .FirstOrDefault(item => item.StatusName.Equals(statusName.Trim(), StringComparison.OrdinalIgnoreCase));
        if (configured is not null)
        {
            return configured.IsActive && configured.EligibleForLoadForm;
        }

        return statusName.Equals(LoadFormDeliveryStatuses.Pending, StringComparison.OrdinalIgnoreCase);
    }

    public void BindDeliveryStatusComboBox(System.Windows.Controls.ComboBox comboBox, string? selectedValue = null)
    {
        comboBox.IsEditable = false;
        var names = LoadActiveStatusNames().ToList();

        if (!string.IsNullOrWhiteSpace(selectedValue))
        {
            var trimmed = selectedValue.Trim();
            if (!names.Any(name => name.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                names.Add(trimmed);
                names.Sort(StringComparer.OrdinalIgnoreCase);
            }
        }

        comboBox.ItemsSource = names;

        if (string.IsNullOrWhiteSpace(selectedValue))
        {
            var defaultName = ResolveDefaultStatusName();
            var match = names.FirstOrDefault(name => name.Equals(defaultName, StringComparison.OrdinalIgnoreCase));
            comboBox.SelectedItem = match ?? (names.Count > 0 ? names[0] : null);
            return;
        }

        var selected = selectedValue.Trim();
        comboBox.SelectedItem = names.FirstOrDefault(name => name.Equals(selected, StringComparison.OrdinalIgnoreCase)) ?? selected;
    }

    public bool TryUpdateInvoiceDeliveryStatus(string invoiceNo, string newStatus, out string errorMessage)
    {
        errorMessage = string.Empty;
        if (string.IsNullOrWhiteSpace(invoiceNo))
        {
            errorMessage = "Invoice number is required.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(newStatus))
        {
            errorMessage = "Delivery status is required.";
            return false;
        }

        var schema = _schemaCatalog?.GetSchemaOrDefault("sales-list", "Sales Invoices")
            ?? new ModuleSchema
            {
                Id = "sales-list",
                Title = "Sales Invoices",
                StorageFile = "sales.json",
                Fields = []
            };
        var table = _recordStore.Load(schema);
        EnsureSalesDeliveryColumns(table);

        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(item => ReadText(item, "invoiceNo").Equals(invoiceNo.Trim(), StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            errorMessage = $"Invoice {invoiceNo} was not found.";
            return false;
        }

        var trimmedStatus = newStatus.Trim();
        row["deliveryStatus"] = trimmedStatus;

        var onLoadFormStatus = ResolveSystemStatusName(DeliveryStatusSystemTags.OnLoadForm)
            ?? LoadFormDeliveryStatuses.OnLoadForm;
        if (!trimmedStatus.Equals(onLoadFormStatus, StringComparison.OrdinalIgnoreCase) &&
            table.Columns.Contains("loadFormNo"))
        {
            row["loadFormNo"] = string.Empty;
        }

        _recordStore.Save(schema, table);
        return true;
    }

    private static void EnsureSalesDeliveryColumns(DataTable table)
    {
        if (!table.Columns.Contains("deliveryStatus"))
        {
            table.Columns.Add("deliveryStatus", typeof(string));
        }

        if (!table.Columns.Contains("loadFormNo"))
        {
            table.Columns.Add("loadFormNo", typeof(string));
        }
    }

    public static bool EnsureDefaultStatuses(DataTable table)
    {
        EnsureColumns(table);
        var changed = false;

        changed |= EnsureStatusRow(
            table,
            LoadFormDeliveryStatuses.Pending,
            "Invoice is waiting to be assigned to a load form.",
            isDefault: true,
            eligibleForLoadForm: true,
            DeliveryStatusSystemTags.Pending);
        changed |= EnsureStatusRow(
            table,
            LoadFormDeliveryStatuses.OnLoadForm,
            "Invoice is assigned to an open load form.",
            isDefault: false,
            eligibleForLoadForm: false,
            DeliveryStatusSystemTags.OnLoadForm);
        changed |= EnsureStatusRow(
            table,
            LoadFormDeliveryStatuses.Delivered,
            "Invoice has been delivered to the customer.",
            isDefault: false,
            eligibleForLoadForm: false,
            DeliveryStatusSystemTags.Delivered);

        return changed;
    }

    private static bool EnsureStatusRow(
        DataTable table,
        string statusName,
        string description,
        bool isDefault,
        bool eligibleForLoadForm,
        string systemTag)
    {
        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(item =>
                ReadText(item, "systemTag").Equals(systemTag, StringComparison.OrdinalIgnoreCase) ||
                ReadText(item, "statusName").Equals(statusName, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            row = table.NewRow();
            row["statusName"] = statusName;
            row["description"] = description;
            row["status"] = "Active";
            row["isDefault"] = isDefault ? "true" : "false";
            row["eligibleForLoadForm"] = eligibleForLoadForm ? "true" : "false";
            row["systemTag"] = systemTag;
            table.Rows.Add(row);
            return true;
        }

        var changed = false;
        changed |= SetIfEmpty(row, "statusName", statusName);
        changed |= SetIfEmpty(row, "description", description);
        changed |= SetIfEmpty(row, "status", "Active");
        changed |= SetIfEmpty(row, "systemTag", systemTag);
        if (isDefault && !ReadBool(row, "isDefault"))
        {
            row["isDefault"] = "true";
            changed = true;
        }

        return changed;
    }

    private static void EnsureColumns(DataTable table)
    {
        AddColumnIfMissing(table, "statusName");
        AddColumnIfMissing(table, "description");
        AddColumnIfMissing(table, "status");
        AddColumnIfMissing(table, "isDefault");
        AddColumnIfMissing(table, "eligibleForLoadForm");
        AddColumnIfMissing(table, "systemTag");
    }

    private static void AddColumnIfMissing(DataTable table, string columnName)
    {
        if (!table.Columns.Contains(columnName))
        {
            table.Columns.Add(columnName, typeof(string));
        }
    }

    private static bool SetIfEmpty(DataRow row, string column, string value)
    {
        if (!row.Table.Columns.Contains(column) || !string.IsNullOrWhiteSpace(row[column]?.ToString()))
        {
            return false;
        }

        row[column] = value;
        return true;
    }

    private IReadOnlyList<DeliveryStatusDefinition> LoadActiveStatuses() =>
        LoadAllStatuses().Where(item => item.IsActive).ToList();

    private IReadOnlyList<DeliveryStatusDefinition> LoadAllStatuses()
    {
        var table = _recordStore.Load(ResolveSchema());
        var statuses = new List<DeliveryStatusDefinition>();

        foreach (DataRow row in table.Rows)
        {
            var statusName = ReadText(row, "statusName");
            if (string.IsNullOrWhiteSpace(statusName))
            {
                continue;
            }

            statuses.Add(new DeliveryStatusDefinition
            {
                StatusName = statusName,
                Description = ReadText(row, "description"),
                IsActive = ReadText(row, "status", "Active").Equals("Active", StringComparison.OrdinalIgnoreCase),
                IsDefault = ReadBool(row, "isDefault"),
                EligibleForLoadForm = ReadBool(row, "eligibleForLoadForm"),
                SystemTag = ReadText(row, "systemTag")
            });
        }

        return statuses;
    }

    private ModuleSchema ResolveSchema()
    {
        if (_schemaCatalog is not null)
        {
            return _schemaCatalog.GetSchemaOrDefault("settings-delivery-statuses", "Delivery Statuses");
        }

        return new ModuleSchema
        {
            Id = "settings-delivery-statuses",
            Title = "Delivery Statuses",
            StorageFile = "delivery-statuses.json",
            Fields =
            [
                new FieldSchema { Key = "statusName", Label = "Status Name", Required = true },
                new FieldSchema { Key = "description", Label = "Description" },
                new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Active", "Inactive"], DefaultValue = "Active" },
                new FieldSchema { Key = "isDefault", Label = "Default for New Invoices", Type = "bool", DefaultValue = "false" },
                new FieldSchema { Key = "eligibleForLoadForm", Label = "Show in Load Form", Type = "bool", DefaultValue = "false" },
                new FieldSchema { Key = "systemTag", Label = "System Tag" }
            ]
        };
    }

    private static bool ReadBool(DataRow row, string column)
    {
        var value = ReadText(row, column);
        return value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
               value == "1";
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

    private sealed class DeliveryStatusDefinition
    {
        public string StatusName { get; init; } = string.Empty;

        public string Description { get; init; } = string.Empty;

        public bool IsActive { get; init; }

        public bool IsDefault { get; init; }

        public bool EligibleForLoadForm { get; init; }

        public string SystemTag { get; init; } = string.Empty;
    }
}
