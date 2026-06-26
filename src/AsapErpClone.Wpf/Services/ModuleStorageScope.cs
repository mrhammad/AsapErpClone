using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

internal static class ModuleStorageScope
{
    private static readonly Dictionary<string, string[]> LegacyTablesByStorageFile =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["products.json"] = ["mod_products_list", "mod_products_create"],
            ["purchases.json"] = ["mod_purchases_list", "mod_purchases_create"],
            ["sales.json"] = ["mod_sales_list", "mod_sales_create", "mod_sales_pos"]
        };

    public static string? GetStorageFileKey(ModuleSchema schema)
    {
        if (string.IsNullOrWhiteSpace(schema.StorageFile))
        {
            return null;
        }

        return Path.GetFileName(schema.StorageFile.Trim()).ToLowerInvariant();
    }

    public static string GetCacheKey(ModuleSchema schema) =>
        GetStorageFileKey(schema) ?? schema.Id;

    public static string GetChangeScopeKey(ModuleSchema schema)
    {
        var storageKey = GetStorageFileKey(schema);
        return storageKey is null
            ? $"module:{schema.Id}"
            : $"module-file:{storageKey}";
    }

    public static bool MatchesChangeScope(ModuleSchema schema, string scope)
    {
        if (scope.Equals(GetChangeScopeKey(schema), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return scope.Equals($"module:{schema.Id}", StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolveNavigationModuleId(string moduleId) =>
        moduleId.ToLowerInvariant() switch
        {
            "products-create" => "products-list",
            _ => moduleId
        };

    public static IReadOnlyList<string> GetLegacySqlTables(ModuleSchema schema)
    {
        var target = SqlPersistenceHelpers.ModuleTable(schema);
        var legacy = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            $"mod_{SqlPersistenceHelpers.ToSqlIdentifier(schema.Id)}"
        };

        var storageKey = GetStorageFileKey(schema);
        if (storageKey is not null &&
            LegacyTablesByStorageFile.TryGetValue(storageKey, out var aliases))
        {
            foreach (var alias in aliases)
            {
                legacy.Add(alias);
            }
        }

        legacy.Remove(target);
        return legacy.ToList();
    }
}
