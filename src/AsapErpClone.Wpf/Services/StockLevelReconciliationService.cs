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

        var (keys, expectedQuantities) = CollectReconciliationKeys(table);
        foreach (var (sku, location) in keys)
        {
            var expectedQuantity = expectedQuantities.TryGetValue((sku, location), out var quantity)
                ? quantity
                : 0m;
            if (ReconcileStockRow(table, sku, location, expectedQuantity))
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

    private (HashSet<(string Sku, string Location)> Keys, Dictionary<(string Sku, string Location), decimal> ExpectedQuantities)
        CollectReconciliationKeys(DataTable stockTable)
    {
        var keys = new HashSet<(string Sku, string Location)>(StockKeyComparer.Instance);
        var expectedQuantities = new Dictionary<(string Sku, string Location), decimal>(StockKeyComparer.Instance);

        foreach (DataRow row in stockTable.Rows)
        {
            var sku = ResolveSku(row);
            var location = _locationLookup.CanonicalizeLocation(ReadText(row, "location"));
            if (!string.IsNullOrWhiteSpace(sku) && !string.IsNullOrWhiteSpace(location))
            {
                keys.Add((sku, location));
            }
        }

        foreach (var sku in CollectDistinctSkus(stockTable))
        {
            var balances = CanonicalizeBalances(_movementLedger.ComputeLedgerBalancesByLocation(sku));
            foreach (var (location, quantity) in balances)
            {
                var key = (sku, location);
                keys.Add(key);
                expectedQuantities[key] = quantity;
            }
        }

        foreach (var key in keys)
        {
            expectedQuantities.TryAdd(key, 0m);
        }

        return (keys, expectedQuantities);
    }

    private Dictionary<string, decimal> CanonicalizeBalances(IReadOnlyDictionary<string, decimal> balances)
    {
        var canonical = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in balances)
        {
            var location = _locationLookup.CanonicalizeLocation(pair.Key);
            if (string.IsNullOrWhiteSpace(location))
            {
                continue;
            }

            canonical.TryGetValue(location, out var current);
            canonical[location] = current + pair.Value;
        }

        return canonical;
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

    private bool ReconcileStockRow(
        DataTable table,
        string sku,
        string location,
        decimal expectedQuantity)
    {
        var canonicalLocation = _locationLookup.CanonicalizeLocation(location);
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
        var groups = table.Rows.Cast<DataRow>()
            .Select(row => new
            {
                Row = row,
                Sku = ResolveSku(row),
                Location = _locationLookup.CanonicalizeLocation(ReadText(row, "location"))
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.Sku) && !string.IsNullOrWhiteSpace(item.Location))
            .GroupBy(item => (item.Sku, item.Location), StockKeyComparer.Instance)
            .Where(group => group.Count() > 1 ||
                            !ReadText(group.First().Row, "location")
                                .Equals(group.Key.Location, StringComparison.Ordinal));

        foreach (var group in groups.ToList())
        {
            var rows = group.Select(item => item.Row).ToList();
            var keeper = rows[0];
            var totalQty = rows.Sum(ReadDecimalQuantity);
            keeper["sku"] = group.Key.Sku;
            keeper["location"] = group.Key.Location;
            if (table.Columns.Contains("quantity"))
            {
                keeper["quantity"] = totalQty.ToString("0.##", CultureInfo.InvariantCulture);
            }

            changed++;
            for (var index = 1; index < rows.Count; index++)
            {
                table.Rows.Remove(rows[index]);
                changed++;
            }
        }
    }

    private static decimal ReadDecimalQuantity(DataRow row)
    {
        if (!row.Table.Columns.Contains("quantity"))
        {
            return 0m;
        }

        var text = row["quantity"]?.ToString()?.Trim() ?? string.Empty;
        return decimal.TryParse(
            text.Replace(",", string.Empty, StringComparison.Ordinal),
            NumberStyles.Any,
            CultureInfo.InvariantCulture,
            out var value)
            ? value
            : 0m;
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
