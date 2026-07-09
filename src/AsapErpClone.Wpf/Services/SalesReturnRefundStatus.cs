namespace AsapErpClone.Wpf.Services;

public static class SalesReturnRefundStatus
{
    public const string Pending = "Pending";
    public const string Adjusted = "Adjusted";
    public const string Processed = "Processed";

    public static bool IsFinalized(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value.Equals(Adjusted, StringComparison.OrdinalIgnoreCase) ||
               value.Equals(Processed, StringComparison.OrdinalIgnoreCase) ||
               value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
               value == "1";
    }

    public static bool IsCashRefundProcessed(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        (value.Equals(Processed, StringComparison.OrdinalIgnoreCase) ||
         value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
         value.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
         value == "1");

    public static bool IsReceivableAdjusted(string? value) =>
        value?.Equals(Adjusted, StringComparison.OrdinalIgnoreCase) == true;
}
