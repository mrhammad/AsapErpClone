using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class LocationLookupService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog? _schemaCatalog;

    public LocationLookupService(JsonRecordStore recordStore, ModuleSchemaCatalog? schemaCatalog = null)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public static bool IsLocationFilterField(string fieldKey) =>
        fieldKey.Equals("location", StringComparison.OrdinalIgnoreCase) ||
        fieldKey.Equals("warehouse", StringComparison.OrdinalIgnoreCase) ||
        fieldKey.Equals("fromLocation", StringComparison.OrdinalIgnoreCase) ||
        fieldKey.Equals("toLocation", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<string> LoadActiveLocationNames()
    {
        var table = _recordStore.Load(ResolveLocationsSchema());
        var names = new List<string>();

        foreach (DataRow row in table.Rows)
        {
            if (!IsActive(row))
            {
                continue;
            }

            var locationName = ReadText(row, "locationName");
            if (string.IsNullOrWhiteSpace(locationName))
            {
                locationName = ReadText(row, "locationCode");
            }

            if (!string.IsNullOrWhiteSpace(locationName))
            {
                names.Add(locationName);
            }
        }

        return names
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<string> LoadFilterOptions(
        IEnumerable<string>? additionalValues = null,
        bool includeAllOption = false,
        string allOptionLabel = "All Locations")
    {
        var values = LoadActiveLocationNames().ToList();

        if (additionalValues is not null)
        {
            foreach (var value in additionalValues)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                var trimmed = value.Trim();
                if (!values.Any(item => item.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
                {
                    values.Add(trimmed);
                }
            }
        }

        values = values
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (includeAllOption)
        {
            // Drop any value that duplicates the "all" placeholder (e.g. a caller passing the
            // current filter, which may itself be "All Warehouses") before inserting it once.
            values.RemoveAll(value => value.Equals(allOptionLabel, StringComparison.OrdinalIgnoreCase));
            values.Insert(0, allOptionLabel);
        }

        return values;
    }

    public IReadOnlyList<string> LoadFilterOptionsForField(
        string fieldKey,
        DataTable? table = null,
        bool includeAllOption = false,
        string allOptionLabel = "All Locations")
    {
        IEnumerable<string>? tableValues = null;
        if (table is not null && table.Columns.Contains(fieldKey))
        {
            tableValues = table.Rows.Cast<DataRow>()
                .Select(row => row[fieldKey]?.ToString() ?? string.Empty);
        }

        return LoadFilterOptions(tableValues, includeAllOption, allOptionLabel);
    }

    public string CanonicalizeLocation(string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return string.Empty;
        }

        var trimmed = location.Trim();
        var match = LoadActiveLocationNames()
            .FirstOrDefault(name => name.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        return match ?? trimmed;
    }

    public string ResolveDefaultLocation(string? preferred = null)
    {
        var locations = LoadActiveLocationNames();
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            var trimmed = preferred.Trim();
            var match = locations.FirstOrDefault(item =>
                item.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return locations.FirstOrDefault() ?? string.Empty;
    }

    public void BindLocationComboBox(System.Windows.Controls.ComboBox comboBox, string? selectedValue = null, bool isEditable = true)
    {
        comboBox.IsEditable = isEditable;
        var locations = LoadActiveLocationNames();
        comboBox.ItemsSource = locations;

        if (!string.IsNullOrWhiteSpace(selectedValue))
        {
            var trimmed = selectedValue.Trim();
            var match = locations.FirstOrDefault(item =>
                item.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                comboBox.SelectedItem = match;
                return;
            }
        }

        if (locations.Count > 0)
        {
            comboBox.SelectedIndex = 0;
        }
        else
        {
            comboBox.Text = string.Empty;
        }
    }

    public string GenerateNextLocationCode()
    {
        var table = _recordStore.Load(ResolveLocationsSchema());
        return GenerateNextLocationCode(table);
    }

    public static string GenerateNextLocationCode(DataTable table)
    {
        const string column = "locationCode";
        if (!table.Columns.Contains(column))
        {
            return "0001";
        }

        var max = 0;
        foreach (DataRow row in table.Rows)
        {
            var raw = row[column]?.ToString()?.Trim() ?? string.Empty;
            if (int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            {
                max = Math.Max(max, value);
                continue;
            }

            var digits = new string(raw.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value))
            {
                max = Math.Max(max, value);
            }
        }

        return (max + 1).ToString("0000", CultureInfo.InvariantCulture);
    }

    private ModuleSchema ResolveLocationsSchema()
    {
        if (_schemaCatalog is not null)
        {
            return _schemaCatalog.GetSchemaOrDefault("stock-locations", "Locations");
        }

        return new ModuleSchema
        {
            Id = "stock-locations",
            Title = "Locations",
            StorageFile = "stock-locations.json",
            Fields =
            [
                new FieldSchema { Key = "locationCode", Label = "Code", Required = true },
                new FieldSchema { Key = "locationName", Label = "Location Name", Required = true },
                new FieldSchema { Key = "manager", Label = "Manager" },
                new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Active", "Inactive"], DefaultValue = "Active" },
                new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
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
