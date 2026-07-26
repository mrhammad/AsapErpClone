using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

internal static class ModuleRowDeduplicator
{
    private static readonly Dictionary<string, string[]> BusinessKeysByStorageFile =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["sales.json"] = ["invoiceNo"],
            ["purchases.json"] = ["purchaseNo"],
            ["purchase-orders.json"] = ["poNo"],
            ["products.json"] = ["sku"],
            ["contacts.json"] = ["contactCode"],
            ["sales-orders.json"] = ["orderNo"],
            ["sales-returns.json"] = ["returnNo"],
            ["purchase-returns.json"] = ["returnNo"],
            ["load-forms.json"] = ["loadFormNo"],
            ["stock-adjustments.json"] = ["adjustmentNo"],
            ["stock-transfers.json"] = ["transferNo"],
            // Stock levels hold one row per SKU *per location*; deduplicating by SKU
            // alone deletes valid rows as soon as a product is stocked at two locations
            // (e.g. after a stock transfer).
            ["stock-levels.json"] = ["sku", "location"]
        };

    public static IReadOnlyList<string> GetBusinessKeyFields(ModuleSchema schema)
    {
        var storageKey = ModuleStorageScope.GetStorageFileKey(schema);
        if (storageKey is not null &&
            BusinessKeysByStorageFile.TryGetValue(storageKey, out var businessKeys))
        {
            return businessKeys;
        }

        var fallback = schema.Fields
            .FirstOrDefault(field => field.Required)
            ?.Key;
        return fallback is null ? [] : [fallback];
    }

    public static void DeduplicateDataTable(DataTable table, ModuleSchema schema)
    {
        var businessKeys = GetBusinessKeyFields(schema);
        if (businessKeys.Count == 0 ||
            businessKeys.Any(key => !table.Columns.Contains(key)))
        {
            return;
        }

        var storageKey = ModuleStorageScope.GetStorageFileKey(schema);
        if (storageKey is not null &&
            storageKey.Equals("stock-levels.json", StringComparison.OrdinalIgnoreCase))
        {
            DeduplicateStockLevelsSummingQuantities(table, businessKeys);
            return;
        }

        var keepIndexes = new HashSet<int>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var index = table.Rows.Count - 1; index >= 0; index--)
        {
            var row = table.Rows[index];
            if (row.RowState == DataRowState.Deleted)
            {
                continue;
            }

            var keyParts = businessKeys
                .Select(key => row[key]?.ToString()?.Trim() ?? string.Empty)
                .ToList();
            if (keyParts.All(string.IsNullOrWhiteSpace))
            {
                keepIndexes.Add(index);
                continue;
            }

            var key = string.Join("\u001F", keyParts);
            if (seen.Add(key))
            {
                keepIndexes.Add(index);
            }
        }

        for (var index = table.Rows.Count - 1; index >= 0; index--)
        {
            if (!keepIndexes.Contains(index))
            {
                table.Rows[index].Delete();
            }
        }

        table.AcceptChanges();
    }

    /// <summary>
    /// Collapses duplicate sku+location rows by summing quantities instead of
    /// silently discarding units (which caused Stock Levels &lt; product ledger).
    /// </summary>
    private static void DeduplicateStockLevelsSummingQuantities(
        DataTable table,
        IReadOnlyList<string> businessKeys)
    {
        var groups = new Dictionary<string, List<DataRow>>(StringComparer.OrdinalIgnoreCase);
        foreach (DataRow row in table.Rows)
        {
            if (row.RowState == DataRowState.Deleted)
            {
                continue;
            }

            var keyParts = businessKeys
                .Select(key => row[key]?.ToString()?.Trim() ?? string.Empty)
                .ToList();
            if (keyParts.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var key = string.Join("\u001F", keyParts.Select(part => part.ToLowerInvariant()));
            if (!groups.TryGetValue(key, out var rows))
            {
                rows = [];
                groups[key] = rows;
            }

            rows.Add(row);
        }

        var changed = false;
        foreach (var rows in groups.Values)
        {
            if (rows.Count < 2)
            {
                continue;
            }

            var keeper = rows[0];
            var totalQty = rows.Sum(ReadQuantity);
            if (table.Columns.Contains("quantity"))
            {
                keeper["quantity"] = totalQty.ToString("0.##", CultureInfo.InvariantCulture);
            }

            if (table.Columns.Contains("value") && table.Columns.Contains("costPrice"))
            {
                var cost = ReadDecimal(keeper, "costPrice");
                keeper["value"] = (totalQty * cost).ToString("0.00", CultureInfo.InvariantCulture);
            }

            for (var index = 1; index < rows.Count; index++)
            {
                rows[index].Delete();
            }

            changed = true;
        }

        if (changed)
        {
            table.AcceptChanges();
        }
    }

    private static decimal ReadQuantity(DataRow row) => ReadDecimal(row, "quantity");

    private static decimal ReadDecimal(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return 0m;
        }

        var text = row[column]?.ToString()?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0m;
        }

        var normalized = text.Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }
}
