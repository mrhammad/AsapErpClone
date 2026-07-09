using System.Data;
using System.Globalization;
using System.Text.Json;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ProductLocationInventoryService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog? _schemaCatalog;
    private ProductMasterLookupService? _productMasterLookup;

    public ProductLocationInventoryService(JsonRecordStore recordStore, ModuleSchemaCatalog? schemaCatalog = null)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<ProductLocationInventoryEntry> LoadEntries(
        IDictionary<string, string> values,
        string sku,
        bool preferStockLevelQuantities)
    {
        var entries = ParseEntries(ReadStringField(values, "productLocations"));
        if (entries.Count == 0)
        {
            entries = ParseLegacySingleLocation(values);
        }

        if (!preferStockLevelQuantities || string.IsNullOrWhiteSpace(sku))
        {
            return entries;
        }

        var stockByLocation = LoadStockQuantitiesByLocation(sku);
        if (stockByLocation.Count == 0)
        {
            return entries;
        }

        var merged = new List<ProductLocationInventoryEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var stockEntry in stockByLocation)
        {
            var existing = entries.FirstOrDefault(item =>
                item.Location.Equals(stockEntry.Key, StringComparison.OrdinalIgnoreCase));

            merged.Add(new ProductLocationInventoryEntry
            {
                Location = stockEntry.Key,
                Stock = stockEntry.Value.Quantity,
                LowStockAlert = existing?.LowStockAlert ?? stockEntry.Value.MinimumLevel,
                BinLocation = existing?.BinLocation ?? string.Empty
            });
            seen.Add(stockEntry.Key);
        }

        foreach (var entry in entries)
        {
            if (seen.Contains(entry.Location))
            {
                continue;
            }

            merged.Add(Clone(entry));
            seen.Add(entry.Location);
        }

        return merged
            .OrderBy(item => item.Location, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void ApplyAggregatesToValues(
        IDictionary<string, string?> values,
        IReadOnlyList<ProductLocationInventoryEntry> entries)
    {
        var normalized = NormalizeEntries(entries);
        values["productLocations"] = SerializeEntries(normalized);
        values["location"] = string.Join(", ", normalized.Select(item => item.Location));
        values["stock"] = normalized.Sum(item => item.Stock).ToString("0.##", CultureInfo.InvariantCulture);
        values["lowStockAlert"] = normalized.Count == 0
            ? "0"
            : normalized.Max(item => item.LowStockAlert).ToString(CultureInfo.InvariantCulture);
        values["binLocation"] = string.Join(
            ", ",
            normalized
                .Where(item => !string.IsNullOrWhiteSpace(item.BinLocation))
                .Select(item => $"{item.Location}: {item.BinLocation}"));
    }

    /// <summary>
    /// Updates product master stock fields from current Stock Levels (live quantities by location).
    /// </summary>
    public int RefreshProductsFromStockLevels(string? skuFilter = null)
    {
        if (_schemaCatalog is null)
        {
            return 0;
        }

        RepairOrphanedStockSkus();

        var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var productsTable = _recordStore.Load(productsSchema);
        var stockBySku = LoadAllStockEntriesBySku();
        var updated = 0;

        foreach (DataRow row in productsTable.Rows)
        {
            var sku = ReadText(row, "sku");
            if (string.IsNullOrWhiteSpace(sku))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(skuFilter) &&
                !sku.Equals(skuFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            stockBySku.TryGetValue(sku, out var entries);
            ApplyStockFieldsToProductRow(row, entries ?? []);
            updated++;
        }

        if (updated > 0)
        {
            _recordStore.Save(productsSchema, productsTable);
        }

        RefreshVariantParentStockAggregate(skuFilter);

        return updated;
    }

    public void RefreshVariantParentStockAggregate(string? variantSku)
    {
        if (_schemaCatalog is null || string.IsNullOrWhiteSpace(variantSku))
        {
            return;
        }

        if (!ProductVariantService.TryParseAutoVariantSku(variantSku, out var parentSku, out _))
        {
            return;
        }

        new ProductVariantService(_recordStore, _schemaCatalog).RefreshParentStockAggregate(parentSku);
    }

    public decimal GetLiveTotalStock(string sku)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            return 0;
        }

        return LoadStockQuantitiesByLocation(sku).Values.Sum(item => item.Quantity);
    }

    public void SyncStockLevels(
        IDictionary<string, string?> values,
        IReadOnlyList<ProductLocationInventoryEntry> entries)
    {
        if (!IsStockItem(values))
        {
            return;
        }

        var sku = ReadNullableField(values, "sku");
        if (string.IsNullOrWhiteSpace(sku))
        {
            return;
        }

        var productName = ReadNullableField(values, "name");
        var category = ReadNullableField(values, "category");
        var unit = ReadNullableField(values, "unit");
        var costPrice = ParseDecimal(ReadNullableField(values, "costPrice"), 0);
        var normalized = NormalizeEntries(entries);
        if (normalized.Count == 0)
        {
            return;
        }

        var stockSchema = ResolveStockLevelsSchema();
        var stockTable = _recordStore.Load(stockSchema);
        var selectedLocations = normalized
            .Select(item => item.Location)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in normalized)
        {
            UpsertStockLevelRow(
                stockTable,
                sku,
                productName,
                category,
                unit,
                costPrice,
                entry);
        }

        RemoveUnselectedStockRows(stockTable, sku, selectedLocations);
        _recordStore.Save(stockSchema, stockTable);
        RefreshProductsFromStockLevels(sku);
    }

    private Dictionary<string, List<ProductLocationInventoryEntry>> LoadAllStockEntriesBySku()
    {
        var stockSchema = ResolveStockLevelsSchema();
        var stockTable = _recordStore.Load(stockSchema);
        var result = new Dictionary<string, List<ProductLocationInventoryEntry>>(StringComparer.OrdinalIgnoreCase);

        foreach (DataRow row in stockTable.Rows)
        {
            var sku = ReadText(row, "sku");
            if (string.IsNullOrWhiteSpace(sku))
            {
                sku = ResolveProductMasterLookup().ResolveSku(
                    string.Empty,
                    ReadText(row, "productName"));
            }

            var location = ReadText(row, "location");
            if (string.IsNullOrWhiteSpace(sku) || string.IsNullOrWhiteSpace(location))
            {
                continue;
            }

            if (!result.TryGetValue(sku, out var entries))
            {
                entries = [];
                result[sku] = entries;
            }

            entries.Add(new ProductLocationInventoryEntry
            {
                Location = location,
                Stock = ParseDecimal(ReadText(row, "quantity"), 0),
                LowStockAlert = (int)ParseDecimal(ReadText(row, "minimumLevel"), 0),
                BinLocation = string.Empty
            });
        }

        foreach (var sku in result.Keys.ToList())
        {
            result[sku] = NormalizeEntries(result[sku]);
        }

        return result;
    }

    private void RepairOrphanedStockSkus()
    {
        if (_schemaCatalog is null)
        {
            return;
        }

        var stockSchema = ResolveStockLevelsSchema();
        var stockTable = _recordStore.Load(stockSchema);
        var lookup = ResolveProductMasterLookup();
        var changed = false;

        foreach (DataRow row in stockTable.Rows)
        {
            var sku = ReadText(row, "sku");
            if (!string.IsNullOrWhiteSpace(sku))
            {
                continue;
            }

            var resolvedSku = lookup.ResolveSku(string.Empty, ReadText(row, "productName"));
            if (string.IsNullOrWhiteSpace(resolvedSku))
            {
                continue;
            }

            row["sku"] = resolvedSku;
            changed = true;
        }

        if (changed)
        {
            _recordStore.Save(stockSchema, stockTable);
        }
    }

    private ProductMasterLookupService ResolveProductMasterLookup() =>
        _productMasterLookup ??= new ProductMasterLookupService(_recordStore, _schemaCatalog);

    private void ApplyStockFieldsToProductRow(DataRow row, IReadOnlyList<ProductLocationInventoryEntry> entries)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DataColumn column in row.Table.Columns)
        {
            values[column.ColumnName] = row[column]?.ToString();
        }

        ApplyAggregatesToValues(values, entries);

        foreach (var pair in values)
        {
            if (row.Table.Columns.Contains(pair.Key))
            {
                row[pair.Key] = pair.Value ?? string.Empty;
            }
        }
    }

    public static string SerializeEntries(IReadOnlyList<ProductLocationInventoryEntry> entries) =>
        JsonSerializer.Serialize(entries, SerializerOptions);

    public static IReadOnlyList<ProductLocationInventoryEntry> ParseEntries(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<ProductLocationInventoryEntry>>(json, SerializerOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static List<ProductLocationInventoryEntry> ParseLegacySingleLocation(IDictionary<string, string> values)
    {
        var location = ReadStringField(values, "location");
        if (string.IsNullOrWhiteSpace(location))
        {
            return [];
        }

        return
        [
            new ProductLocationInventoryEntry
            {
                Location = location.Trim(),
                Stock = ParseDecimal(ReadStringField(values, "stock"), 0),
                LowStockAlert = ParseInt(ReadStringField(values, "lowStockAlert"), 0),
                BinLocation = ReadStringField(values, "binLocation")
            }
        ];
    }

    private Dictionary<string, (decimal Quantity, int MinimumLevel)> LoadStockQuantitiesByLocation(string sku)
    {
        var stockSchema = ResolveStockLevelsSchema();
        var stockTable = _recordStore.Load(stockSchema);
        var result = new Dictionary<string, (decimal Quantity, int MinimumLevel)>(StringComparer.OrdinalIgnoreCase);

        foreach (DataRow row in stockTable.Rows)
        {
            if (!ReadText(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var location = ReadText(row, "location");
            if (string.IsNullOrWhiteSpace(location))
            {
                continue;
            }

            result[location] = (
                ParseDecimal(ReadText(row, "quantity"), 0),
                (int)ParseDecimal(ReadText(row, "minimumLevel"), 0));
        }

        return result;
    }

    private void UpsertStockLevelRow(
        DataTable stockTable,
        string sku,
        string productName,
        string category,
        string unit,
        decimal costPrice,
        ProductLocationInventoryEntry entry)
    {
        DataRow? row = null;
        foreach (DataRow candidate in stockTable.Rows)
        {
            if (ReadText(candidate, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase) &&
                ReadText(candidate, "location").Equals(entry.Location, StringComparison.OrdinalIgnoreCase))
            {
                row = candidate;
                break;
            }
        }

        if (row is null)
        {
            row = stockTable.NewRow();
            row["sku"] = sku;
            row["location"] = entry.Location;
            stockTable.Rows.Add(row);
        }

        row["productName"] = productName;
        row["quantity"] = entry.Stock.ToString("0.##", CultureInfo.InvariantCulture);
        if (stockTable.Columns.Contains("category"))
        {
            row["category"] = category;
        }

        if (stockTable.Columns.Contains("unit"))
        {
            row["unit"] = unit;
        }

        if (stockTable.Columns.Contains("costPrice"))
        {
            row["costPrice"] = costPrice.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (stockTable.Columns.Contains("minimumLevel"))
        {
            row["minimumLevel"] = entry.LowStockAlert.ToString(CultureInfo.InvariantCulture);
        }

        if (stockTable.Columns.Contains("value"))
        {
            row["value"] = (entry.Stock * costPrice).ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (stockTable.Columns.Contains("lastUpdated"))
        {
            row["lastUpdated"] = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (stockTable.Columns.Contains("status"))
        {
            row["status"] = ResolveStockStatus(entry.Stock, entry.LowStockAlert);
        }
    }

    private static void RemoveUnselectedStockRows(
        DataTable stockTable,
        string sku,
        IReadOnlySet<string> selectedLocations)
    {
        for (var index = stockTable.Rows.Count - 1; index >= 0; index--)
        {
            var row = stockTable.Rows[index];
            if (!ReadText(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var location = ReadText(row, "location");
            if (!selectedLocations.Contains(location))
            {
                stockTable.Rows.RemoveAt(index);
            }
        }
    }

    private static List<ProductLocationInventoryEntry> NormalizeEntries(IReadOnlyList<ProductLocationInventoryEntry> entries) =>
        entries
            .Where(item => !string.IsNullOrWhiteSpace(item.Location))
            .GroupBy(item => item.Location.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var first = group.First();
                return new ProductLocationInventoryEntry
                {
                    Location = group.Key,
                    Stock = group.Sum(item => item.Stock),
                    LowStockAlert = group.Max(item => item.LowStockAlert),
                    BinLocation = first.BinLocation?.Trim() ?? string.Empty
                };
            })
            .OrderBy(item => item.Location, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static ProductLocationInventoryEntry Clone(ProductLocationInventoryEntry entry) =>
        new()
        {
            Location = entry.Location,
            Stock = entry.Stock,
            LowStockAlert = entry.LowStockAlert,
            BinLocation = entry.BinLocation
        };

    public static bool TracksInventory(IDictionary<string, string?> values)
    {
        var stockType = ReadNullableField(values, "stockType");
        var productType = ReadNullableField(values, "productType");
        return !stockType.Equals("Non Stock", StringComparison.OrdinalIgnoreCase) &&
               !productType.Equals("Service", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsStockItem(IDictionary<string, string?> values) => TracksInventory(values);

    private static Dictionary<string, string?> ReadRowValues(DataRow row)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (DataColumn column in row.Table.Columns)
        {
            values[column.ColumnName] = row[column]?.ToString();
        }

        return values;
    }

    private static string ResolveStockStatus(decimal quantity, int minimumLevel)
    {
        if (quantity <= 0)
        {
            return "Out of Stock";
        }

        if (minimumLevel > 0 && quantity <= minimumLevel)
        {
            return "Low";
        }

        return "Normal";
    }

    private ModuleSchema ResolveStockLevelsSchema()
    {
        if (_schemaCatalog is not null)
        {
            return _schemaCatalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
        }

        return new ModuleSchema
        {
            Id = "stock-levels",
            Title = "Stock Levels",
            StorageFile = "stock-levels.json",
            Fields =
            [
                new FieldSchema { Key = "sku", Label = "SKU", Required = true },
                new FieldSchema { Key = "productName", Label = "Product Name", Required = true },
                new FieldSchema { Key = "location", Label = "Location", Required = true },
                new FieldSchema { Key = "quantity", Label = "Quantity", Type = "number", Required = true },
                new FieldSchema { Key = "minimumLevel", Label = "Minimum Level", Type = "number" },
                new FieldSchema { Key = "status", Label = "Status" }
            ]
        };
    }

    private static string ReadStringField(IDictionary<string, string> values, string key)
    {
        if (!values.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return value.Trim();
    }

    private static string ReadNullableField(IDictionary<string, string?> values, string key)
    {
        if (!values.TryGetValue(key, out var value) || string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return value.Trim();
    }

    private static decimal ParseDecimal(string? text, decimal fallback) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static int ParseInt(string? text, int fallback) =>
        int.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static string ReadText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }
}
