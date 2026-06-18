using System.Globalization;
using System.Windows.Data;

namespace AsapErpClone.Wpf.Converters;

public sealed class SalesReturnStatusDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var processed = value?.ToString()?.Trim() ?? string.Empty;
        if (processed.Equals("true", StringComparison.OrdinalIgnoreCase) ||
            processed.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
            processed == "1")
        {
            return "PROCESSED";
        }

        return "PENDING";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() ?? string.Empty;
}
