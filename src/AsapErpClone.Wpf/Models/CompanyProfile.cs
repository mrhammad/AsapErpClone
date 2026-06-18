namespace AsapErpClone.Wpf.Models;

public sealed class CompanyProfile
{
    public string CompanyName { get; init; } = "Your Company Name";

    public string Address { get; init; } = string.Empty;

    public string CurrencyCode { get; init; } = "PKR";

    public static CompanyProfile Default { get; } = new();
}
