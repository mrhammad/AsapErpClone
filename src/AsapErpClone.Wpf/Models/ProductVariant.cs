namespace AsapErpClone.Wpf.Models;

public sealed class ProductVariant
{
    public string ParentSku { get; set; } = string.Empty;

    public int LineNo { get; set; }

    public string SizeType { get; set; } = "Standard";

    public string VariationTitle { get; set; } = string.Empty;

    public string Color { get; set; } = string.Empty;

    public string Style { get; set; } = string.Empty;

    public string Sku { get; set; } = string.Empty;

    public decimal CostPrice { get; set; }

    public decimal SalePrice { get; set; }

    public bool IsActive { get; set; } = true;
}
