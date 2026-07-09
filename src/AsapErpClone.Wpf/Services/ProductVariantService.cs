using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ProductVariantService
{
    public static readonly string[] DefaultSizeTypes = ["Standard", "Kids", "Plus", "Custom"];

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ProductVariantStore _variantStore;
    private readonly ProductLocationInventoryService _inventoryService;

    public ProductVariantService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        ProductVariantStore? variantStore = null)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _variantStore = variantStore ?? new ProductVariantStore(DataPersistenceRuntime.Options.AppName);
        _inventoryService = new ProductLocationInventoryService(recordStore, schemaCatalog);
    }

    public ProductVariantService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog, ProductVariantStore variantStore, ProductLocationInventoryService inventoryService)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _variantStore = variantStore;
        _inventoryService = inventoryService;
    }

    public static bool IsVariantProductType(string? productType) =>
        productType?.Equals("Variant", StringComparison.OrdinalIgnoreCase) == true;

    public static string BuildVariantSku(string parentSku, int variantIndex)
    {
        if (string.IsNullOrWhiteSpace(parentSku) || variantIndex < 1)
        {
            return string.Empty;
        }

        return $"{parentSku.Trim()}-{variantIndex}";
    }

    public static bool TryParseAutoVariantSku(string sku, out string parentSku, out int variantIndex)
    {
        parentSku = string.Empty;
        variantIndex = 0;
        if (string.IsNullOrWhiteSpace(sku))
        {
            return false;
        }

        var trimmed = sku.Trim();
        var lastDash = trimmed.LastIndexOf('-');
        if (lastDash <= 0 || lastDash >= trimmed.Length - 1)
        {
            return false;
        }

        if (!int.TryParse(trimmed.AsSpan(lastDash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out variantIndex) ||
            variantIndex < 1)
        {
            return false;
        }

        parentSku = trimmed[..lastDash].Trim();
        return !string.IsNullOrWhiteSpace(parentSku);
    }

    public static int GetNextVariantSkuIndex(string parentSku, IEnumerable<string> existingSkus)
    {
        if (string.IsNullOrWhiteSpace(parentSku))
        {
            return 1;
        }

        var prefix = $"{parentSku.Trim()}-";
        var max = 0;
        foreach (var sku in existingSkus)
        {
            if (string.IsNullOrWhiteSpace(sku) ||
                !sku.Trim().StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var suffix = sku.Trim()[prefix.Length..];
            if (int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
            {
                max = Math.Max(max, index);
            }
        }

        return max + 1;
    }

    public static void ApplyAutoVariantSkus(
        string parentSku,
        IList<ProductVariantRow> rows,
        string? previousParentSku = null)
    {
        if (string.IsNullOrWhiteSpace(parentSku) || rows.Count == 0)
        {
            return;
        }

        var normalizedParent = parentSku.Trim();
        var normalizedPrevious = previousParentSku?.Trim();

        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Sku))
            {
                continue;
            }

            if (!TryParseAutoVariantSku(row.Sku, out var parsedParent, out var index))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(normalizedPrevious) &&
                parsedParent.Equals(normalizedPrevious, StringComparison.OrdinalIgnoreCase))
            {
                row.Sku = BuildVariantSku(normalizedParent, index);
            }
        }

        var nextIndex = GetNextVariantSkuIndex(normalizedParent, rows.Select(item => item.Sku));
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.Sku))
            {
                row.Sku = BuildVariantSku(normalizedParent, nextIndex++);
            }
        }
    }

    public IReadOnlyList<ProductVariant> LoadVariants(string parentSku) =>
        _variantStore.Load(parentSku);

    public string? TryValidateVariants(
        string parentSku,
        IReadOnlyList<ProductVariant> variants,
        string? previousParentSku = null)
    {
        if (variants.Count == 0)
        {
            return "Add at least one variation for a variant product.";
        }

        var seenSkus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reservedSkus = BuildReservedSkuSet(parentSku, previousParentSku);

        for (var index = 0; index < variants.Count; index++)
        {
            var variant = variants[index];
            if (string.IsNullOrWhiteSpace(variant.VariationTitle))
            {
                return $"Variation row {index + 1}: Size / Variation Title is required.";
            }

            if (string.IsNullOrWhiteSpace(variant.Sku))
            {
                return $"Variation row {index + 1}: SKU is required.";
            }

            if (!seenSkus.Add(variant.Sku.Trim()))
            {
                return $"Duplicate variant SKU '{variant.Sku}' in the variations grid.";
            }

            if (reservedSkus.Contains(variant.Sku.Trim()))
            {
                return $"SKU '{variant.Sku}' is already used by another product or variant.";
            }
        }

        return null;
    }

    public void SaveAndSync(string parentSku, IDictionary<string, string?> parentValues, IReadOnlyList<ProductVariant> variants)
    {
        _variantStore.Save(parentSku, variants);
        SyncVariantStock(parentValues, variants);
        UpdateParentStockAggregate(parentSku, variants);
    }

    public void RefreshParentStockAggregate(string parentSku)
    {
        if (string.IsNullOrWhiteSpace(parentSku))
        {
            return;
        }

        UpdateParentStockAggregate(parentSku, LoadVariants(parentSku));
    }

    public void RefreshAllParentStockAggregates()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            if (!IsVariantProductType(ReadText(row, "productType")))
            {
                continue;
            }

            var parentSku = ReadText(row, "sku");
            if (!string.IsNullOrWhiteSpace(parentSku))
            {
                RefreshParentStockAggregate(parentSku);
            }
        }
    }

    public void DeleteVariantsForParent(string parentSku) => _variantStore.DeleteForParent(parentSku);

    public void ClearVariantsIfNotVariantProduct(IDictionary<string, string?> values)
    {
        if (!values.TryGetValue("sku", out var sku) || string.IsNullOrWhiteSpace(sku))
        {
            return;
        }

        if (IsVariantProductType(values.TryGetValue("productType", out var type) ? type : null))
        {
            return;
        }

        _variantStore.DeleteForParent(sku);
    }

    public static string BuildDisplayName(string parentName, ProductVariant variant)
    {
        var parts = new List<string>();
        AppendDisplayPart(parts, variant.SizeType);
        AppendDisplayPart(parts, variant.VariationTitle);
        AppendDisplayPart(parts, variant.Color);
        AppendDisplayPart(parts, variant.Style);

        if (parts.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(variant.Sku))
            {
                return $"{parentName} ({variant.Sku.Trim()})";
            }

            return parentName;
        }

        return $"{parentName} — {string.Join(" / ", parts)}";
    }

    private static void AppendDisplayPart(List<string> parts, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var trimmed = value.Trim();
        if (trimmed.Equals("N/A", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        parts.Add(trimmed);
    }

    private void SyncVariantStock(IDictionary<string, string?> parentValues, IReadOnlyList<ProductVariant> variants)
    {
        var locationEntries = ProductLocationInventoryService.ParseEntries(
            parentValues.TryGetValue("productLocations", out var json) ? json : null);
        if (locationEntries.Count == 0)
        {
            var location = parentValues.TryGetValue("location", out var loc) ? loc : null;
            if (string.IsNullOrWhiteSpace(location))
            {
                location = new LocationLookupService(_recordStore).ResolveDefaultLocation();
            }

            if (!string.IsNullOrWhiteSpace(location))
            {
                locationEntries =
                [
                    new ProductLocationInventoryEntry
                    {
                        Location = location.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).First(),
                        Stock = 0,
                        LowStockAlert = 0,
                        BinLocation = string.Empty
                    }
                ];
            }
        }

        foreach (var variant in variants.Where(item => item.IsActive))
        {
            var values = new Dictionary<string, string?>(parentValues, StringComparer.OrdinalIgnoreCase)
            {
                ["sku"] = variant.Sku,
                ["name"] = BuildDisplayName(parentValues.TryGetValue("name", out var name) ? name ?? string.Empty : string.Empty, variant),
                ["costPrice"] = variant.CostPrice.ToString("0.00", CultureInfo.InvariantCulture),
                ["salePrice"] = variant.SalePrice.ToString("0.00", CultureInfo.InvariantCulture),
                ["stock"] = "0"
            };
            _inventoryService.SyncStockLevels(values, locationEntries);
        }
    }

    private void UpdateParentStockAggregate(string parentSku, IReadOnlyList<ProductVariant> variants)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var table = _recordStore.Load(schema);
        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(item => ReadText(item, "sku").Equals(parentSku, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return;
        }

        var totalStock = variants
            .Where(variant => variant.IsActive)
            .Sum(variant => _inventoryService.GetLiveTotalStock(variant.Sku));

        if (row.Table.Columns.Contains("stock"))
        {
            row["stock"] = totalStock.ToString("0.##", CultureInfo.InvariantCulture);
        }

        _recordStore.Save(schema, table);
    }

    private HashSet<string> BuildReservedSkuSet(string parentSku, string? previousParentSku)
    {
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var schema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            var sku = ReadText(row, "sku");
            if (string.IsNullOrWhiteSpace(sku))
            {
                continue;
            }

            if (sku.Equals(parentSku, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(previousParentSku) &&
                sku.Equals(previousParentSku, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            reserved.Add(sku);
        }

        foreach (var variant in _variantStore.LoadAll())
        {
            if (variant.ParentSku.Equals(parentSku, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(previousParentSku) &&
                variant.ParentSku.Equals(previousParentSku, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(variant.Sku))
            {
                reserved.Add(variant.Sku);
            }
        }

        return reserved;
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
