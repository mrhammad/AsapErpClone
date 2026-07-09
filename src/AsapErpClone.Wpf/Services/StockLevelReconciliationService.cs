using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Aligns authoritative stock-levels quantities with the movement ledger built from posted documents.
/// </summary>
public sealed class StockLevelReconciliationService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ProductStockMovementLedgerService _movementLedger;
    private readonly LocationLookupService _locationLookup;
    private readonly ProductMasterLookupService _productMasterLookup;

    public StockLevelReconciliationService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        ProductStockMovementLedgerService movementLedger,
        LocationLookupService locationLookup)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _movementLedger = movementLedger;
        _locationLookup = locationLookup;
        _productMasterLookup = new ProductMasterLookupService(recordStore, schemaCatalog);
    }

    public int ReconcileStockLevels(DataTable? stockTable = null)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
        var table = stockTable ?? _recordStore.Load(schema);
        var persist = stockTable is null;
        var changed = 0;

        RemoveDuplicateStockRows(table, ref changed);

        var keys = CollectReconciliationKeys(table);
        foreach (var (sku, location) in keys)
        {
            if (ReconcileStockRow(table, sku, location))
            {
                changed++;
            }
        }

        if (changed > 0 && persist)
        {
            _recordStore.Save(schema, table);
        }

        return changed;
    }

    private HashSet<(string Sku, string Location)> CollectReconciliationKeys(DataTable stockTable)
    {
        var keys = new HashSet<(string Sku, string Location)>(StockKeyComparer.Instance);

        foreach (DataRow row in stockTable.Rows)
        {
            var sku = ResolveSku(row);
            var location = _locationLookup.CanonicalizeLocation(ReadText(row, "location"));
            if (!string.IsNullOrWhiteSpace(sku) && !string.IsNullOrWhiteSpace(location))
            {
                keys.Add((sku, location));
            }
        }

        var skus = CollectDistinctSkus(stockTable);
        var locations = CollectDistinctLocations(stockTable);
        foreach (var sku in skus)
        {
            foreach (var location in locations)
            {
                var expectedQuantity = _movementLedger.ComputeLedgerClosingQuantity(sku, location);
                if (expectedQuantity != 0 || FindStockRow(stockTable, sku, location) is not null)
                {
                    keys.Add((sku, location));
                }
            }
        }

        return keys;
    }

    private HashSet<string> CollectDistinctSkus(DataTable stockTable)
    {
        var skus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (DataRow row in stockTable.Rows)
        {
            var sku = ResolveSku(row);
            if (!string.IsNullOrWhiteSpace(sku))
            {
                skus.Add(sku);
            }
        }

        AddSkusFromModule(skus, "products-list");
        AddSkusFromModule(skus, "product-variants");
        return skus;
    }

    private HashSet<string> CollectDistinctLocations(DataTable stockTable)
    {
        var locations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var location in _locationLookup.LoadActiveLocationNames())
        {
            locations.Add(_locationLookup.CanonicalizeLocation(location));
        }

        foreach (DataRow row in stockTable.Rows)
        {
            var location = ReadText(row, "location");
            if (!string.IsNullOrWhiteSpace(location))
            {
                locations.Add(_locationLookup.CanonicalizeLocation(location));
            }
        }

        AddLocationsFromModule(locations, "stock-transfers", "fromLocation", "toLocation");
        AddLocationsFromModule(locations, "stock-adjustments", "location");
        AddLocationsFromModule(locations, "purchases-list", "warehouse");
        AddLocationsFromModule(locations, "sales-list", "warehouse");
        AddLocationsFromModule(locations, "sales-returns", "warehouse");
        AddLocationsFromModule(locations, "purchase-returns", "warehouse");

        return locations;
    }

    private void AddSkusFromModule(HashSet<string> skus, string moduleId)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault(moduleId, moduleId);
        var table = _recordStore.Load(schema);
        if (!table.Columns.Contains("sku"))
        {
            return;
        }

        foreach (DataRow row in table.Rows)
        {
            var sku = ReadText(row, "sku");
            if (!string.IsNullOrWhiteSpace(sku))
            {
                skus.Add(sku);
            }
        }
    }

    private void AddLocationsFromModule(HashSet<string> locations, string moduleId, params string[] columns)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault(moduleId, moduleId);
        var table = _recordStore.Load(schema);
        foreach (var column in columns)
        {
            if (!table.Columns.Contains(column))
            {
                continue;
            }

            foreach (DataRow row in table.Rows)
            {
                var location = ReadText(row, column);
                if (!string.IsNullOrWhiteSpace(location))
                {
                    locations.Add(_locationLookup.CanonicalizeLocation(location));
                }
            }
        }
    }

    private bool ReconcileStockRow(DataTable table, string sku, string location)
    {
        var canonicalLocation = _locationLookup.CanonicalizeLocation(location);
        var expectedQuantity = _movementLedger.ComputeLedgerClosingQuantity(sku, canonicalLocation);
        var row = FindStockRow(table, sku, canonicalLocation);
        var changed = false;

        if (row is null)
        {
            if (expectedQuantity == 0)
            {
                return false;
            }

            row = table.NewRow();
            row["sku"] = sku;
            row["location"] = canonicalLocation;
            row["productName"] = ResolveProductName(sku);
            if (table.Columns.Contains("quantity"))
            {
                row["quantity"] = "0";
            }

            if (table.Columns.Contains("status"))
            {
                row["status"] = "Normal";
            }

            table.Rows.Add(row);
            changed = true;
        }
        else if (!ReadText(row, "location").Equals(canonicalLocation, StringComparison.Ordinal))
        {
            row["location"] = canonicalLocation;
            changed = true;
        }

        var currentQuantity = ReadDecimal(row, "quantity");
        var costPrice = ResolveCostPrice(row, sku);
        var expectedValue = expectedQuantity * costPrice;
        var currentValue = ReadDecimal(row, "value");

        if (!ReadText(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase))
        {
            row["sku"] = sku;
            changed = true;
        }

        if (currentQuantity != expectedQuantity)
        {
            row["quantity"] = expectedQuantity.ToString("0.##", CultureInfo.InvariantCulture);
            changed = true;
        }

        if (row.Table.Columns.Contains("productName") && string.IsNullOrWhiteSpace(ReadText(row, "productName")))
        {
            row["productName"] = ResolveProductName(sku);
            changed = true;
        }

        if (row.Table.Columns.Contains("costPrice") && ReadDecimal(row, "costPrice") <= 0 && costPrice > 0)
        {
            row["costPrice"] = costPrice.ToString("0.00", CultureInfo.InvariantCulture);
            changed = true;
        }

        if (row.Table.Columns.Contains("value") && currentValue != expectedValue)
        {
            row["value"] = expectedValue.ToString("0.00", CultureInfo.InvariantCulture);
            changed = true;
        }

        if (row.Table.Columns.Contains("status"))
        {
            var minimum = ReadDecimal(row, "minimumLevel");
            var nextStatus = ResolveStockStatus(expectedQuantity, minimum);
            if (!ReadText(row, "status").Equals(nextStatus, StringComparison.OrdinalIgnoreCase))
            {
                row["status"] = nextStatus;
                changed = true;
            }
        }

        if (changed && row.Table.Columns.Contains("lastUpdated"))
        {
            row["lastUpdated"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return changed;
    }

    private void RemoveDuplicateStockRows(DataTable table, ref int changed)
    {
        var seen = new HashSet<(string Sku, string Location)>(StockKeyComparer.Instance);
        for (var index = table.Rows.Count - 1; index >= 0; index--)
        {
            var row = table.Rows[index];
            var sku = ResolveSku(row);
            var location = _locationLookup.CanonicalizeLocation(ReadText(row, "location"));
            if (string.IsNullOrWhiteSpace(sku) || string.IsNullOrWhiteSpace(location))
            {
                continue;
            }

            var key = (sku, location);
            if (!seen.Add(key))
            {
                table.Rows.RemoveAt(index);
                changed++;
                continue;
            }

            if (!ReadText(row, "location").Equals(location, StringComparison.Ordinal))
            {
                row["location"] = location;
                changed++;
            }
        }
    }

    private string ResolveSku(DataRow row)
    {
        var sku = ReadText(row, "sku");
        if (!string.IsNullOrWhiteSpace(sku))
        {
            return sku;
        }

        return _productMasterLookup.ResolveSku(string.Empty, ReadText(row, "productName"));
    }

    private string ResolveProductName(string sku)
    {
        var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        foreach (DataRow row in _recordStore.Load(productsSchema).Rows)
        {
            if (ReadText(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase))
            {
                var name = ReadText(row, "name");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }
            }
        }

        var variantsSchema = _schemaCatalog.GetSchemaOrDefault("product-variants", "Product Variants");
        foreach (DataRow row in _recordStore.Load(variantsSchema).Rows)
        {
            if (ReadText(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase))
            {
                var name = ReadText(row, "name");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name;
                }
            }
        }

        return sku;
    }

    private static DataRow? FindStockRow(DataTable table, string sku, string location)
    {
        foreach (DataRow row in table.Rows)
        {
            if (ReadText(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase) &&
                ReadText(row, "location").Equals(location, StringComparison.OrdinalIgnoreCase))
            {
                return row;
            }
        }

        return null;
    }

    private decimal ResolveCostPrice(DataRow row, string sku)
    {
        var existing = ReadDecimal(row, "costPrice");
        if (existing > 0)
        {
            return existing;
        }

        var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var productsTable = _recordStore.Load(productsSchema);
        foreach (DataRow productRow in productsTable.Rows)
        {
            if (!ReadText(productRow, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var cost = ReadDecimal(productRow, "costPrice");
            if (cost > 0)
            {
                return cost;
            }
        }

        var variantsSchema = _schemaCatalog.GetSchemaOrDefault("product-variants", "Product Variants");
        var variantsTable = _recordStore.Load(variantsSchema);
        foreach (DataRow variantRow in variantsTable.Rows)
        {
            if (!ReadText(variantRow, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var cost = ReadDecimal(variantRow, "costPrice");
            if (cost > 0)
            {
                return cost;
            }
        }

        return existing;
    }

    private static string ResolveStockStatus(decimal quantity, decimal minimumLevel)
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

    private static string ReadText(DataRow row, string column) =>
        row.Table.Columns.Contains(column) ? row[column]?.ToString()?.Trim() ?? string.Empty : string.Empty;

    private static decimal ReadDecimal(DataRow row, string column)
    {
        var text = ReadText(row, column);
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0m;
        }

        var normalized = text.Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }

    private sealed class StockKeyComparer : IEqualityComparer<(string Sku, string Location)>
    {
        public static StockKeyComparer Instance { get; } = new();

        public bool Equals((string Sku, string Location) x, (string Sku, string Location) y) =>
            x.Sku.Equals(y.Sku, StringComparison.OrdinalIgnoreCase) &&
            x.Location.Equals(y.Location, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode((string Sku, string Location) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Sku),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Location));
    }
}
