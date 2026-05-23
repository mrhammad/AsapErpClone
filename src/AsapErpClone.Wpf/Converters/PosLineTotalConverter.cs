using System.Globalization;
using System.Windows.Data;

namespace AsapErpClone.Wpf.Converters;

public sealed class PosLineTotalConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var quantity = ReadDecimal(values, 0);
        var unitPrice = ReadDecimal(values, 1);
        var gstRate = ReadDecimal(values, 2);
        var baseAmount = quantity * unitPrice;
        return baseAmount + (baseAmount * (gstRate / 100m));
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }

    private static decimal ReadDecimal(IReadOnlyList<object> values, int index)
    {
        if (index >= values.Count)
        {
            return 0m;
        }

        if (values[index] is decimal decimalValue)
        {
            return decimalValue;
        }

        var text = values[index]?.ToString();
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;
    }
}
