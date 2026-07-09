using System.Data;
using System.Globalization;
using System.Text;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class SalesStockAvailabilityService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private ProductVariantStore? _variantStore;

    public SalesStockAvailabilityService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public string? ValidateSaleLines(
        IEnumerable<DocumentLine> lines,
        string defaultWarehouse,
        IEnumerable<DocumentLine>? restorePreviouslyPostedLines = null)
    {
        var activeLines = lines
            .Where(line => line.Quantity > 0 &&
                           (!string.IsNullOrWhiteSpace(line.Sku) || !string.IsNullOrWhiteSpace(line.ProductName)))
            .ToList();
        if (activeLines.Count == 0)
        {
            return "Add at least one line item with quantity before saving the invoice.";
        }

        var required = AggregateQuantities(activeLines, defaultWarehouse);
        var restored = restorePreviouslyPostedLines is null
            ? new Dictionary<string, Requirement>(StringComparer.OrdinalIgnoreCase)
            : AggregateQuantities(restorePreviouslyPostedLines, defaultWarehouse);

        var errors = new List<string>();
        foreach (var (key, requirement) in required)
        {
            if (!ShouldTrackStock(requirement.Sku))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(requirement.Sku) && string.IsNullOrWhiteSpace(requirement.ProductName))
            {
                errors.Add("A line item is missing both SKU and product name, so stock cannot be verified.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(requirement.Location))
            {
                errors.Add($"{requirement.ProductName}: warehouse/location is required.");
                continue;
            }

            var available = GetAvailableQuantity(requirement.Sku, requirement.Location, requirement.ProductName);
            if (restored.TryGetValue(key, out var previouslyPosted))
            {
                available += previouslyPosted.Quantity;
            }

            if (requirement.Quantity > available)
            {
                var productLabel = string.IsNullOrWhiteSpace(requirement.ProductName)
                    ? requirement.Sku
                    : $"{requirement.ProductName} ({requirement.Sku})";
                errors.Add(
                    available <= 0
                        ? $"{productLabel} at {requirement.Location} is out of stock (requested {requirement.Quantity:0.##})."
                        : $"{productLabel} at {requirement.Location}: only {available:0.##} available, but {requirement.Quantity:0.##} requested.");
            }
        }

        if (errors.Count == 0)
        {
            return null;
        }

        var builder = new StringBuilder();
        builder.AppendLine("Cannot save invoice because stock is insufficient:");
        foreach (var error in errors)
        {
            builder.AppendLine($"• {error}");
        }

        return builder.ToString().TrimEnd();
    }

    public string? ValidateCartIncrement(
        string sku,
        string productName,
        decimal additionalQuantity,
        IEnumerable<DocumentLine> currentCartLines,
        string warehouse)
    {
        if (additionalQuantity <= 0 || !ShouldTrackStock(sku))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(sku) && string.IsNullOrWhiteSpace(productName))
        {
            return "The product has no SKU or name; stock cannot be verified.";
        }

        var location = string.IsNullOrWhiteSpace(warehouse)
            ? new LocationLookupService(_recordStore, _schemaCatalog).ResolveDefaultLocation()
            : warehouse.Trim();

        var existingQty = currentCartLines
            .Where(line => LinesReferToSameStock(line.Sku, sku, line.ProductName, productName))
            .Sum(DocumentLineQuantityHelper.GetBaseQuantity);

        var requested = existingQty + additionalQuantity;
        var available = GetAvailableQuantity(sku, location, productName);
        if (requested > available)
        {
            return available <= 0
                ? $"{productName} is out of stock at {location}."
                : $"{productName}: only {available:0.##} available at {location}.";
        }

        return null;
    }

    public decimal GetAvailableQuantity(string sku, string location, string? productName = null) =>
        GetNetAvailableQuantity(sku, location, productName, [], null);

    public string ResolveStockSku(string sku, string? productName = null) =>
        ResolveCanonicalSku(sku.Trim(), productName?.Trim() ?? string.Empty);

    public decimal GetNetAvailableQuantity(
        string sku,
        string location,
        string? productName,
        IEnumerable<DocumentLine> documentLines,
        DocumentLine? excludingLine = null)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return 0;
        }

        var normalizedLocation = location.Trim();
        var normalizedSku = sku.Trim();
        var normalizedName = productName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedSku) && string.IsNullOrWhiteSpace(normalizedName))
        {
            return 0;
        }

        var onHand = ReadOnHandQuantity(normalizedSku, normalizedLocation, normalizedName);
        var reserved = documentLines
            .Where(line => !ReferenceEquals(line, excludingLine) && line.Quantity > 0)
            .Where(line =>
            {
                var lineLocation = string.IsNullOrWhiteSpace(line.Warehouse)
                    ? normalizedLocation
                    : line.Warehouse.Trim();
                return lineLocation.Equals(normalizedLocation, StringComparison.OrdinalIgnoreCase) &&
                       LinesReferToSameStock(line.Sku, normalizedSku, line.ProductName, normalizedName);
            })
            .Sum(DocumentLineQuantityHelper.GetBaseQuantity);

        return Math.Max(0, onHand - reserved);
    }

    private decimal ReadOnHandQuantity(string sku, string location, string productName)
    {
        var stockSchema = _schemaCatalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
        var table = _recordStore.Load(stockSchema);
        var canonicalSku = ResolveCanonicalSku(sku, productName);

        if (!string.IsNullOrWhiteSpace(canonicalSku))
        {
            foreach (DataRow row in table.Rows)
            {
                if (!LocationMatches(row, location))
                {
                    continue;
                }

                if (ReadText(row, "sku").Equals(canonicalSku, StringComparison.OrdinalIgnoreCase))
                {
                    return ReadDecimal(ReadText(row, "quantity"));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(sku))
        {
            foreach (DataRow row in table.Rows)
            {
                if (!LocationMatches(row, location))
                {
                    continue;
                }

                if (ReadText(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase))
                {
                    return ReadDecimal(ReadText(row, "quantity"));
                }
            }
        }

        if (string.IsNullOrWhiteSpace(productName))
        {
            return 0;
        }

        foreach (DataRow row in table.Rows)
        {
            if (!LocationMatches(row, location))
            {
                continue;
            }

            if (ReadText(row, "productName").Equals(productName, StringComparison.OrdinalIgnoreCase))
            {
                return ReadDecimal(ReadText(row, "quantity"));
            }
        }

        return 0;
    }

    private string ResolveCanonicalSku(string sku, string productName)
    {
        if (!string.IsNullOrWhiteSpace(sku))
        {
            var trimmed = sku.Trim();
            if (VariantSkuExists(trimmed))
            {
                return trimmed;
            }

            return trimmed;
        }

        if (string.IsNullOrWhiteSpace(productName))
        {
            return string.Empty;
        }

        foreach (var variant in ResolveVariantStore().LoadAll())
        {
            var displayName = ProductVariantService.BuildDisplayName(
                ResolveParentProductName(variant.ParentSku),
                variant);
            if (displayName.Equals(productName.Trim(), StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(variant.Sku))
            {
                return variant.Sku.Trim();
            }
        }

        return new ProductMasterLookupService(_recordStore, _schemaCatalog)
            .ResolveSku(string.Empty, productName);
    }

    private bool VariantSkuExists(string sku)
    {
        if (!ProductVariantService.TryParseAutoVariantSku(sku, out _, out _))
        {
            return false;
        }

        return ResolveVariantStore()
            .LoadAll()
            .Any(variant => variant.Sku.Equals(sku, StringComparison.OrdinalIgnoreCase));
    }

    private string ResolveParentProductName(string parentSku)
    {
        var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        foreach (DataRow row in _recordStore.Load(productsSchema).Rows)
        {
            if (ReadText(row, "sku").Equals(parentSku, StringComparison.OrdinalIgnoreCase))
            {
                return ReadText(row, "name");
            }
        }

        return parentSku;
    }

    private ProductVariantStore ResolveVariantStore() =>
        _variantStore ??= new ProductVariantStore(DataPersistenceRuntime.Options.AppName);

    private bool ShouldTrackStock(string sku)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            return true;
        }

        var lookup = LoadStockTrackingLookup();
        if (lookup.TryGetValue(sku.Trim(), out var tracksStock))
        {
            return tracksStock;
        }

        if (ProductVariantService.TryParseAutoVariantSku(sku, out var parentSku, out _) &&
            VariantSkuExists(sku.Trim()) &&
            lookup.TryGetValue(parentSku, out tracksStock))
        {
            return tracksStock;
        }

        return true;
    }

    private Dictionary<string, bool> LoadStockTrackingLookup()
    {
        var lookup = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var table = _recordStore.Load(productsSchema);
        foreach (DataRow row in table.Rows)
        {
            var productSku = ReadText(row, "sku");
            if (string.IsNullOrWhiteSpace(productSku))
            {
                continue;
            }

            var stockType = ReadText(row, "stockType");
            var productType = ReadText(row, "productType");
            var tracksStock = !stockType.Equals("Non Stock", StringComparison.OrdinalIgnoreCase) &&
                              !productType.Equals("Service", StringComparison.OrdinalIgnoreCase);
            lookup[productSku] = tracksStock;
        }

        return lookup;
    }

    private static bool LinesReferToSameStock(
        string leftSku,
        string rightSku,
        string leftProductName,
        string rightProductName)
    {
        if (!string.IsNullOrWhiteSpace(leftSku) &&
            !string.IsNullOrWhiteSpace(rightSku) &&
            leftSku.Trim().Equals(rightSku.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(leftProductName) &&
               !string.IsNullOrWhiteSpace(rightProductName) &&
               leftProductName.Trim().Equals(rightProductName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool LocationMatches(DataRow row, string location) =>
        ReadText(row, "location").Equals(location, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, Requirement> AggregateQuantities(
        IEnumerable<DocumentLine> lines,
        string defaultWarehouse)
    {
        var totals = new Dictionary<string, Requirement>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            if (line.Quantity <= 0)
            {
                continue;
            }

            var sku = line.Sku.Trim();
            var location = string.IsNullOrWhiteSpace(line.Warehouse) ? defaultWarehouse.Trim() : line.Warehouse.Trim();
            var key = BuildKey(sku, location, line.ProductName);
            if (!totals.TryGetValue(key, out var requirement))
            {
                requirement = new Requirement(sku, line.ProductName, location, 0);
                totals[key] = requirement;
            }

            requirement.Quantity += DocumentLineQuantityHelper.GetBaseQuantity(line);
            if (string.IsNullOrWhiteSpace(requirement.ProductName) && !string.IsNullOrWhiteSpace(line.ProductName))
            {
                requirement.ProductName = line.ProductName;
            }
        }

        return totals;
    }

    private static string BuildKey(string sku, string location, string productName) =>
        $"{sku}|{location}|{productName.Trim()}";

    private static string ReadText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }

    private static decimal ReadDecimal(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var normalized = text.Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;
    }

    private sealed class Requirement(string sku, string productName, string location, decimal quantity)
    {
        public string Sku { get; } = sku;

        public string ProductName { get; set; } = productName;

        public string Location { get; } = location;

        public decimal Quantity { get; set; } = quantity;
    }
}
