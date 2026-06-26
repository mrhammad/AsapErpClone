using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

internal static class ModuleRowDeduplicator
{
    private static readonly Dictionary<string, string> BusinessKeyByStorageFile =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["sales.json"] = "invoiceNo",
            ["purchases.json"] = "purchaseNo",
            ["purchase-orders.json"] = "poNo",
            ["products.json"] = "sku",
            ["contacts.json"] = "contactCode",
            ["sales-orders.json"] = "orderNo",
            ["sales-returns.json"] = "returnNo",
            ["purchase-returns.json"] = "returnNo",
            ["load-forms.json"] = "loadFormNo",
            ["stock-adjustments.json"] = "adjustmentNo",
            ["stock-transfers.json"] = "transferNo"
        };

    public static string? GetBusinessKeyField(ModuleSchema schema)
    {
        var storageKey = ModuleStorageScope.GetStorageFileKey(schema);
        if (storageKey is not null &&
            BusinessKeyByStorageFile.TryGetValue(storageKey, out var businessKey))
        {
            return businessKey;
        }

        return schema.Fields
            .FirstOrDefault(field => field.Required)
            ?.Key;
    }

    public static void DeduplicateDataTable(DataTable table, ModuleSchema schema)
    {
        var businessKey = GetBusinessKeyField(schema);
        if (string.IsNullOrWhiteSpace(businessKey) || !table.Columns.Contains(businessKey))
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

            var key = row[businessKey]?.ToString()?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(key))
            {
                keepIndexes.Add(index);
                continue;
            }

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
