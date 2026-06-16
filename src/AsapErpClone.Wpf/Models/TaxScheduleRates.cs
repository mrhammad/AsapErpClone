namespace AsapErpClone.Wpf.Models;

public sealed class TaxScheduleRates
{
    public string ScheduleCode { get; init; } = string.Empty;

    public string ScheduleName { get; init; } = string.Empty;

    public decimal GstRate { get; init; }

    public decimal AdtRate { get; init; }
}
