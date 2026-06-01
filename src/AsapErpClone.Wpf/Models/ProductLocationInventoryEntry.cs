namespace AsapErpClone.Wpf.Models;

public sealed class ProductLocationInventoryEntry
{
    public string Location { get; set; } = string.Empty;

    public decimal Stock { get; set; }

    public int LowStockAlert { get; set; }

    public string BinLocation { get; set; } = string.Empty;
}
