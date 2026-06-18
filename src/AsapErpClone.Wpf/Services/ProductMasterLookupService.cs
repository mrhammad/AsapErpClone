using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ProductMasterLookupService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog? _schemaCatalog;

    public ProductMasterLookupService(JsonRecordStore recordStore, ModuleSchemaCatalog? schemaCatalog = null)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public static bool IsCategoryFilterField(string fieldKey) =>
        fieldKey.Equals("category", StringComparison.OrdinalIgnoreCase);

    public static bool IsBrandFilterField(string fieldKey) =>
        fieldKey.Equals("brand", StringComparison.OrdinalIgnoreCase);

    public static bool IsUnitFilterField(string fieldKey) =>
        fieldKey.Equals("unit", StringComparison.OrdinalIgnoreCase);

    public static bool IsProductMasterFilterField(string fieldKey) =>
        IsCategoryFilterField(fieldKey) ||
        IsBrandFilterField(fieldKey) ||
        IsUnitFilterField(fieldKey);

    public IReadOnlyList<string> LoadActiveCategoryNames() =>
        LoadActiveNames("product-categories", "product-categories.json", "Product Categories", useShortNameFallback: false);

    public IReadOnlyList<string> LoadActiveBrandNames() =>
        LoadActiveNames("product-brands", "product-brands.json", "Brands", useShortNameFallback: false);

    public IReadOnlyList<string> LoadActiveUnitNames() =>
        LoadActiveNames("product-units", "product-units.json", "Units", useShortNameFallback: true);

    public IReadOnlyList<string> LoadFilterOptions(
        string fieldKey,
        IEnumerable<string>? additionalValues = null)
    {
        var values = fieldKey switch
        {
            _ when IsCategoryFilterField(fieldKey) => LoadActiveCategoryNames().ToList(),
            _ when IsBrandFilterField(fieldKey) => LoadActiveBrandNames().ToList(),
            _ when IsUnitFilterField(fieldKey) => LoadActiveUnitNames().ToList(),
            _ => []
        };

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

        return values
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<string> LoadFilterOptionsForField(string fieldKey, DataTable? table = null)
    {
        IEnumerable<string>? tableValues = null;
        if (table is not null && table.Columns.Contains(fieldKey))
        {
            tableValues = table.Rows.Cast<DataRow>()
                .Select(row => row[fieldKey]?.ToString() ?? string.Empty);
        }

        return LoadFilterOptions(fieldKey, tableValues);
    }

    public string ResolveDefaultCategory(string? preferred = null) =>
        ResolveDefault(LoadActiveCategoryNames(), preferred);

    public string ResolveDefaultBrand(string? preferred = null) =>
        ResolveDefault(LoadActiveBrandNames(), preferred);

    public string ResolveDefaultUnit(string? preferred = null) =>
        ResolveDefault(LoadActiveUnitNames(), preferred);

    /// <summary>
    /// Resolves the canonical product SKU from a line SKU and/or product name.
    /// </summary>
    public string ResolveSku(string? sku, string? productName)
    {
        if (!string.IsNullOrWhiteSpace(sku))
        {
            return sku.Trim();
        }

        if (string.IsNullOrWhiteSpace(productName))
        {
            return string.Empty;
        }

        var productsSchema = ResolveSchema("products-list", "products.json", "Products");
        var productsTable = _recordStore.Load(productsSchema);
        foreach (DataRow row in productsTable.Rows)
        {
            var rowSku = ReadText(row, "sku");
            var rowName = ReadText(row, "name");
            if (rowName.Equals(productName.Trim(), StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(rowSku))
            {
                return rowSku;
            }
        }

        return string.Empty;
    }

    public void BindCategoryComboBox(System.Windows.Controls.ComboBox comboBox, string? selectedValue = null) =>
        BindComboBox(comboBox, LoadActiveCategoryNames(), selectedValue);

    public void BindBrandComboBox(System.Windows.Controls.ComboBox comboBox, string? selectedValue = null) =>
        BindComboBox(comboBox, LoadActiveBrandNames(), selectedValue);

    public void BindUnitComboBox(System.Windows.Controls.ComboBox comboBox, string? selectedValue = null) =>
        BindComboBox(comboBox, LoadActiveUnitNames(), selectedValue);

    private IReadOnlyList<string> LoadActiveNames(
        string moduleId,
        string storageFile,
        string title,
        bool useShortNameFallback)
    {
        var table = _recordStore.Load(ResolveSchema(moduleId, storageFile, title));
        var names = new List<string>();

        foreach (DataRow row in table.Rows)
        {
            if (!IsActive(row))
            {
                continue;
            }

            var name = ReadText(row, "name");
            if (useShortNameFallback && string.IsNullOrWhiteSpace(name))
            {
                name = ReadText(row, "shortName");
            }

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

    private static void BindComboBox(
        System.Windows.Controls.ComboBox comboBox,
        IReadOnlyList<string> options,
        string? selectedValue)
    {
        comboBox.IsEditable = false;
        comboBox.ItemsSource = options;

        if (!string.IsNullOrWhiteSpace(selectedValue))
        {
            var trimmed = selectedValue.Trim();
            var match = options.FirstOrDefault(item =>
                item.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                comboBox.SelectedItem = match;
                return;
            }
        }

        comboBox.SelectedIndex = options.Count > 0 ? 0 : -1;
    }

    private static string ResolveDefault(IReadOnlyList<string> options, string? preferred)
    {
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            var trimmed = preferred.Trim();
            var match = options.FirstOrDefault(item =>
                item.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return options.FirstOrDefault() ?? string.Empty;
    }

    private ModuleSchema ResolveSchema(string moduleId, string storageFile, string title)
    {
        if (_schemaCatalog is not null)
        {
            return _schemaCatalog.GetSchemaOrDefault(moduleId, title);
        }

        return new ModuleSchema
        {
            Id = moduleId,
            Title = title,
            StorageFile = storageFile,
            Fields =
            [
                new FieldSchema { Key = "name", Label = "Name", Required = true },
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
