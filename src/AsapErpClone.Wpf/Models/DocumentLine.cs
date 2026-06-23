using System.Text.Json.Serialization;

namespace AsapErpClone.Wpf.Models;

public sealed class DocumentLine
{
    public string DocumentNo { get; set; } = string.Empty;

    public int LineNo { get; set; }

    public string Sku { get; set; } = string.Empty;

    public string ProductName { get; set; } = string.Empty;

    public decimal Quantity { get; set; }

    public decimal UnitPrice { get; set; }

    public decimal UnitCost { get; set; }

    public decimal ConversionFactor { get; set; } = 1;

    [JsonIgnore]
    public decimal BaseQuantity => Quantity * (ConversionFactor > 0 ? ConversionFactor : 1m);

    public decimal ItemDiscount { get; set; }

    public decimal AdtRate { get; set; }

    public string? HsCode { get; set; }

    public string? UnitName { get; set; }

    public string? BatchNumber { get; set; }

    public string? ExpiryDate { get; set; }

    public decimal GstRate { get; set; }

    public string? Warehouse { get; set; }

    [JsonIgnore]
    public decimal AvailableQuantity { get; set; }
}
