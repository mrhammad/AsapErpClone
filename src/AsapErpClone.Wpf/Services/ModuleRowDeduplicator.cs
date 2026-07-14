using System.Data;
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
}
