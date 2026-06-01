namespace AsapErpClone.Wpf.Models;

public sealed class PosHeldSale
{
    public string HoldId { get; set; } = string.Empty;

    public DateTime HeldAt { get; set; }

    public string Customer { get; set; } = string.Empty;

    public string SalesPerson { get; set; } = string.Empty;

    public string Warehouse { get; set; } = string.Empty;

    public decimal Discount { get; set; }

    public decimal Shipping { get; set; }

    public List<DocumentLine> Lines { get; set; } = [];
}
