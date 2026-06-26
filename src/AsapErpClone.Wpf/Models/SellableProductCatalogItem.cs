using System.Data;

namespace AsapErpClone.Wpf.Models;

public sealed class SellableProductCatalogItem
{
    public string DisplayName { get; init; } = string.Empty;

    public string Sku { get; init; } = string.Empty;

    public string ParentSku { get; init; } = string.Empty;

    public string Unit { get; init; } = string.Empty;

    public string HsCode { get; init; } = string.Empty;

    public string Category { get; init; } = string.Empty;

    public string Brand { get; init; } = string.Empty;

    public string Barcode { get; init; } = string.Empty;

    public string TaxSchedule { get; init; } = string.Empty;

    public decimal CostPrice { get; init; }

    public decimal SalePrice { get; init; }

    public decimal PiecesPerBox { get; init; }

    public decimal BoxesPerCarton { get; init; }

    public bool IsVariantLine { get; init; }

    public DataRow ParentRow { get; init; } = null!;
}
