using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ProductCatalogResolver
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ProductVariantStore _variantStore;

    public ProductCatalogResolver(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        ProductVariantStore? variantStore = null)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _variantStore = variantStore ?? new ProductVariantStore(DataPersistenceRuntime.Options.AppName);
    }

    public IReadOnlyList<SellableProductCatalogItem> LoadActiveSellableProducts()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var table = _recordStore.Load(schema);
        var variantsByParent = _variantStore.LoadAll()
            .GroupBy(variant => variant.ParentSku, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.OrderBy(item => item.LineNo).ToList(), StringComparer.OrdinalIgnoreCase);

        var results = new List<SellableProductCatalogItem>();
        foreach (DataRow row in table.Rows)
        {
            var status = ReadText(row, "status", "Active");
            if (!status.Equals("Active", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parentSku = ReadText(row, "sku");
            var parentName = ReadText(row, "name");
            if (string.IsNullOrWhiteSpace(parentName) && string.IsNullOrWhiteSpace(parentSku))
            {
                continue;
            }

            var productType = ReadText(row, "productType", "Single");
            if (ProductVariantService.IsVariantProductType(productType))
            {
                if (!variantsByParent.TryGetValue(parentSku, out var variants))
                {
                    continue;
                }

                foreach (var variant in variants.Where(item => item.IsActive))
                {
                    if (string.IsNullOrWhiteSpace(variant.Sku))
                    {
                        continue;
                    }

                    results.Add(BuildSellableItem(row, parentSku, parentName, variant));
                }

                continue;
            }

            if (string.IsNullOrWhiteSpace(parentSku))
            {
                continue;
            }

            results.Add(BuildSellableItem(row, parentSku, parentName, variant: null));
        }

        return results
            .OrderBy(item => item.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static SellableProductCatalogItem BuildSellableItem(
        DataRow parentRow,
        string parentSku,
        string parentName,
        ProductVariant? variant)
    {
        var defaultCost = ParseDecimal(ReadText(parentRow, "costPrice"));
        var defaultSale = ParseDecimal(ReadText(parentRow, "salePrice"));
        if (variant is null)
        {
            return new SellableProductCatalogItem
            {
                DisplayName = string.IsNullOrWhiteSpace(parentName) ? parentSku : parentName,
                Sku = parentSku,
                ParentSku = parentSku,
                Unit = ReadText(parentRow, "unit", "Pcs"),
                HsCode = FirstNonEmpty(ReadText(parentRow, "hscCode"), ReadText(parentRow, "hsCode")),
                Category = ReadText(parentRow, "category", "General"),
                Brand = ReadText(parentRow, "brand"),
                Barcode = ReadText(parentRow, "barcode"),
                TaxSchedule = ReadText(parentRow, "taxSchedule"),
                CostPrice = defaultCost,
                SalePrice = defaultSale,
                PiecesPerBox = ParseDecimal(ReadText(parentRow, "piecesPerBox")),
                BoxesPerCarton = ParseDecimal(ReadText(parentRow, "boxesPerCarton")),
                IsVariantLine = false,
                ParentRow = parentRow
            };
        }

        var cost = variant.CostPrice > 0 ? variant.CostPrice : defaultCost;
        var sale = variant.SalePrice > 0 ? variant.SalePrice : defaultSale;
        return new SellableProductCatalogItem
        {
            DisplayName = ProductVariantService.BuildDisplayName(parentName, variant),
            Sku = variant.Sku,
            ParentSku = parentSku,
            Unit = ReadText(parentRow, "unit", "Pcs"),
            HsCode = FirstNonEmpty(ReadText(parentRow, "hscCode"), ReadText(parentRow, "hsCode")),
            Category = ReadText(parentRow, "category", "General"),
            Brand = ReadText(parentRow, "brand"),
            Barcode = ReadText(parentRow, "barcode"),
            TaxSchedule = ReadText(parentRow, "taxSchedule"),
            CostPrice = cost,
            SalePrice = sale,
            PiecesPerBox = ParseDecimal(ReadText(parentRow, "piecesPerBox")),
            BoxesPerCarton = ParseDecimal(ReadText(parentRow, "boxesPerCarton")),
            IsVariantLine = true,
            ParentRow = parentRow
        };
    }

    private static string ReadText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static string FirstNonEmpty(params string[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return string.Empty;
    }

    private static decimal ParseDecimal(string text) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0m;
}
