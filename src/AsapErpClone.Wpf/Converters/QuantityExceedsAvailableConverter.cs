using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace AsapErpClone.Wpf.Converters;

/// <summary>
/// MultiBinding: [0]=Quantity, [1]=AvailableQuantity.
/// Returns a red brush when quantity exceeds available stock; otherwise transparent/white.
/// </summary>
public sealed class QuantityExceedsAvailableConverter : IMultiValueConverter
{
    private static readonly SolidColorBrush ExceededBrush = CreateBrush(254, 226, 226); // #FEE2E2
    private static readonly SolidColorBrush ExceededForeground = CreateBrush(185, 28, 28); // #B91C1C
    private static readonly SolidColorBrush NormalBrush = Brushes.Transparent;
    private static readonly SolidColorBrush NormalForeground = CreateBrush(15, 23, 42); // #0F172A

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var quantity = ReadDecimal(values, 0);
        var available = ReadDecimal(values, 1);
        var exceeded = quantity > available;

        var mode = parameter?.ToString()?.Trim() ?? "Background";
        if (mode.Equals("Foreground", StringComparison.OrdinalIgnoreCase))
        {
            return exceeded ? ExceededForeground : NormalForeground;
        }

        if (mode.Equals("Bool", StringComparison.OrdinalIgnoreCase))
        {
            return exceeded;
        }

        return exceeded ? ExceededBrush : NormalBrush;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static decimal ReadDecimal(IReadOnlyList<object>? values, int index)
    {
        if (values is null || index >= values.Count || values[index] is null)
        {
            return 0m;
        }

        if (values[index] is decimal decimalValue)
        {
            return decimalValue;
        }

        var text = values[index]?.ToString();
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0m;
    }

    private static SolidColorBrush CreateBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
