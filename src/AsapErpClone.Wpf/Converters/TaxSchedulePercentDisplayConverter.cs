using System.Globalization;
using System.Windows.Data;

namespace AsapErpClone.Wpf.Converters;

public sealed class TaxSchedulePercentDisplayConverter : IValueConverter
{
    public static readonly TaxSchedulePercentDisplayConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null)
        {
            return "0.00%";
        }

        var text = value.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return "0.00%";
        }

        if (!decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var rate))
        {
            return text.EndsWith('%') ? text : $"{text}%";
        }

        return $"{rate:0.00}%";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
