using System.Data;
using System.Globalization;
using System.Text;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class SalesStockAvailabilityService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private Dictionary<string, bool>? _stockTrackingBySku;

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

            if (string.IsNullOrWhiteSpace(requirement.Sku))
            {
                errors.Add($"{requirement.ProductName}: SKU is required to check stock.");
                continue;
            }

            if (string.IsNullOrWhiteSpace(requirement.Location))
            {
                errors.Add($"{requirement.ProductName}: warehouse/location is required.");
                continue;
            }

            var available = GetAvailableQuantity(requirement.Sku, requirement.Location);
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

        if (string.IsNullOrWhiteSpace(sku))
        {
            return $"{productName} has no SKU; stock cannot be verified.";
        }

        var location = string.IsNullOrWhiteSpace(warehouse)
            ? new LocationLookupService(_recordStore, _schemaCatalog).ResolveDefaultLocation()
            : warehouse.Trim();

        var existingQty = currentCartLines
            .Where(line => line.Sku.Equals(sku, StringComparison.OrdinalIgnoreCase))
            .Sum(DocumentLineQuantityHelper.GetBaseQuantity);

        var requested = existingQty + additionalQuantity;
        var available = GetAvailableQuantity(sku, location);
        if (requested > available)
        {
            return available <= 0
                ? $"{productName} is out of stock at {location}."
                : $"{productName}: only {available:0.##} available at {location}.";
        }

        return null;
    }

    public decimal GetAvailableQuantity(string sku, string location)
    {
        if (string.IsNullOrWhiteSpace(sku) || string.IsNullOrWhiteSpace(location))
        {
            return 0;
        }

        var stockSchema = _schemaCatalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
        var table = _recordStore.Load(stockSchema);
        foreach (DataRow row in table.Rows)
        {
            if (!ReadText(row, "sku").Equals(sku.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!ReadText(row, "location").Equals(location.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return ReadDecimal(ReadText(row, "quantity"));
        }

        return 0;
    }

    private bool ShouldTrackStock(string sku)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            return true;
        }

        _stockTrackingBySku ??= LoadStockTrackingLookup();
        return !_stockTrackingBySku.TryGetValue(sku.Trim(), out var tracksStock) || tracksStock;
    }

    private Dictionary<string, bool> LoadStockTrackingLookup()
    {
        var lookup = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var table = _recordStore.Load(productsSchema);
        foreach (DataRow row in table.Rows)
        {
            var sku = ReadText(row, "sku");
            if (string.IsNullOrWhiteSpace(sku))
            {
                continue;
            }

            var stockType = ReadText(row, "stockType");
            var productType = ReadText(row, "productType");
            var tracksStock = !stockType.Equals("Non Stock", StringComparison.OrdinalIgnoreCase) &&
                              !productType.Equals("Service", StringComparison.OrdinalIgnoreCase);
            lookup[sku] = tracksStock;
        }

        return lookup;
    }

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
            var key = BuildKey(sku, location);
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

    private static string BuildKey(string sku, string location) => $"{sku}|{location}";

    private static string ReadText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }

    private static decimal ReadDecimal(object? value)
    {
        var text = value?.ToString();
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
