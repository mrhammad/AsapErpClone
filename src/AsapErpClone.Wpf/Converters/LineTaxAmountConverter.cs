using System.Globalization;
using System.Windows.Data;

namespace AsapErpClone.Wpf.Converters;

/// <summary>
/// Qty × Rate × (GST% / 100) → line tax amount.
/// </summary>
public sealed class LineTaxAmountConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var qty = ParseDecimal(values.ElementAtOrDefault(0));
        var rate = ParseDecimal(values.ElementAtOrDefault(1));
        var gstRate = ParseDecimal(values.ElementAtOrDefault(2));
        return qty * rate * (gstRate / 100m);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static decimal ParseDecimal(object? raw)
    {
        if (raw is decimal decimalValue)
        {
            return decimalValue;
        }

        var text = raw?.ToString();
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }
}
