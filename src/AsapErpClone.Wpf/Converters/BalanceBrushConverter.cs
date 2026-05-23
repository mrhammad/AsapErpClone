using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace AsapErpClone.Wpf.Converters;

public sealed class BalanceBrushConverter : IValueConverter
{
    private static readonly Brush PositiveBrush = new SolidColorBrush(Color.FromRgb(22, 163, 74));
    private static readonly Brush NegativeBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
    private static readonly Brush NeutralBrush = new SolidColorBrush(Color.FromRgb(15, 23, 42));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value?.ToString()?.Trim() ?? string.Empty;
        if (text.Contains("cr", StringComparison.OrdinalIgnoreCase))
        {
            return PositiveBrush;
        }

        if (text.Contains("dr", StringComparison.OrdinalIgnoreCase))
        {
            return NegativeBrush;
        }

        if (decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
        {
            if (parsed > 0)
            {
                return PositiveBrush;
            }

            if (parsed < 0)
            {
                return NegativeBrush;
            }
        }

        return NeutralBrush;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
