using System.Globalization;
using System.Windows.Data;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Converters;

public sealed class SalesReturnStatusDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var status = value?.ToString()?.Trim() ?? string.Empty;
        if (SalesReturnRefundStatus.IsReceivableAdjusted(status))
        {
            return "ADJUSTED";
        }

        if (SalesReturnRefundStatus.IsCashRefundProcessed(status))
        {
            return "REFUNDED";
        }

        if (string.IsNullOrWhiteSpace(status) ||
            status.Equals(SalesReturnRefundStatus.Pending, StringComparison.OrdinalIgnoreCase) ||
            status.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            return "PENDING";
        }

        return status.ToUpperInvariant();
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() ?? string.Empty;
}
