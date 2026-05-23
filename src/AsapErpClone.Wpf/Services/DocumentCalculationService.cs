using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class DocumentCalculationService
{
    public DocumentTotals Calculate(IReadOnlyList<DocumentLine> lines, decimal taxPercent, decimal discount)
    {
        decimal subtotal = 0;
        decimal costTotal = 0;
        decimal totalQuantity = 0;

        foreach (var line in lines)
        {
            subtotal += line.Quantity * line.UnitPrice;
            costTotal += line.Quantity * line.UnitCost;
            totalQuantity += line.Quantity;
        }

        var taxAmount = subtotal * (taxPercent / 100m);
        var total = subtotal + taxAmount - discount;
        if (total < 0)
        {
            total = 0;
        }

        return new DocumentTotals
        {
            Subtotal = subtotal,
            TaxPercent = taxPercent,
            TaxAmount = taxAmount,
            Discount = discount,
            Total = total,
            CostTotal = costTotal,
            TotalQuantity = totalQuantity
        };
    }
}

public sealed class DocumentTotals
{
    public decimal Subtotal { get; init; }

    public decimal TaxPercent { get; init; }

    public decimal TaxAmount { get; init; }

    public decimal Discount { get; init; }

    public decimal Total { get; init; }

    public decimal CostTotal { get; init; }

    public decimal TotalQuantity { get; init; }
}
