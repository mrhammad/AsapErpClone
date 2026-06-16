using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class SalesPersonLookupService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog? _schemaCatalog;

    public SalesPersonLookupService(JsonRecordStore recordStore, ModuleSchemaCatalog? schemaCatalog = null)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<string> LoadActiveSalesPersonNames()
    {
        var table = _recordStore.Load(ResolveSchema());
        var names = new List<string>();

        foreach (DataRow row in table.Rows)
        {
            if (!IsActive(row))
            {
                continue;
            }

            var name = ReadText(row, "name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                names.Add(name);
            }
        }

        return names
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public string ResolveDefaultSalesPerson(string? preferred = null)
    {
        var names = LoadActiveSalesPersonNames();
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            var trimmed = preferred.Trim();
            var match = names.FirstOrDefault(item =>
                item.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return names.FirstOrDefault() ?? string.Empty;
    }

    public void BindSalesPersonComboBox(System.Windows.Controls.ComboBox comboBox, string? selectedValue = null)
    {
        comboBox.IsEditable = false;
        var names = LoadActiveSalesPersonNames();
        comboBox.ItemsSource = names;

        if (!string.IsNullOrWhiteSpace(selectedValue))
        {
            var trimmed = selectedValue.Trim();
            var match = names.FirstOrDefault(item =>
                item.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                comboBox.SelectedItem = match;
                return;
            }

            if (names.Count == 0)
            {
                comboBox.ItemsSource = new[] { trimmed };
                comboBox.SelectedItem = trimmed;
                return;
            }
        }

        comboBox.SelectedIndex = names.Count > 0 ? 0 : -1;
    }

    public void BindClientManagerComboBox(System.Windows.Controls.ComboBox comboBox, string? selectedValue = null)
    {
        comboBox.IsEditable = true;
        var names = LoadActiveSalesPersonNames().ToList();

        if (!string.IsNullOrWhiteSpace(selectedValue))
        {
            var trimmed = selectedValue.Trim();
            if (!trimmed.Equals("All Managers", StringComparison.OrdinalIgnoreCase) &&
                !names.Any(name => name.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                names.Add(trimmed);
                names.Sort(StringComparer.OrdinalIgnoreCase);
            }
        }

        comboBox.ItemsSource = names;

        if (string.IsNullOrWhiteSpace(selectedValue))
        {
            comboBox.SelectedIndex = -1;
            comboBox.Text = string.Empty;
            return;
        }

        var selected = selectedValue.Trim();
        if (selected.Equals("All Managers", StringComparison.OrdinalIgnoreCase))
        {
            comboBox.SelectedIndex = -1;
            comboBox.Text = string.Empty;
            return;
        }

        var match = names.FirstOrDefault(name => name.Equals(selected, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            comboBox.SelectedItem = match;
            comboBox.Text = match;
            return;
        }

        comboBox.Text = selected;
    }

    private ModuleSchema ResolveSchema()
    {
        if (_schemaCatalog is not null)
        {
            return _schemaCatalog.GetSchemaOrDefault("settings-sales-persons", "Sales Persons");
        }

        return new ModuleSchema
        {
            Id = "settings-sales-persons",
            Title = "Sales Persons",
            StorageFile = "sales-persons.json",
            Fields =
            [
                new FieldSchema { Key = "name", Label = "Name", Required = true },
                new FieldSchema { Key = "phone", Label = "Phone" },
                new FieldSchema { Key = "email", Label = "Email" },
                new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Active", "Inactive"], DefaultValue = "Active" }
            ]
        };
    }

    private static bool IsActive(DataRow row)
    {
        var status = ReadText(row, "status", "Active");
        return status.Equals("Active", StringComparison.OrdinalIgnoreCase);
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
