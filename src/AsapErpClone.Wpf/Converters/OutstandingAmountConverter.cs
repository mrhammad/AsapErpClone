using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Data;

namespace AsapErpClone.Wpf.Converters;

public sealed class OutstandingAmountConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Any(value => value == DependencyProperty.UnsetValue))
        {
            return string.Empty;
        }

        var total = ParseDecimal(values.ElementAtOrDefault(0));
        var paid = ParseDecimal(values.ElementAtOrDefault(1));
        var outstanding = total - paid;
        if (outstanding < 0)
        {
            outstanding = 0;
        }

        return outstanding.ToString("0.00", CultureInfo.InvariantCulture);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static decimal ParseDecimal(object? raw)
    {
        var text = raw?.ToString();
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }
}
