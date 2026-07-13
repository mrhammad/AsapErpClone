using System.Globalization;
using System.Windows.Data;

namespace AsapErpClone.Wpf.Converters;

/// <summary>
/// Maps blank posting status values to "Draft" for grid badges.
/// WPF FallbackValue only applies when the binding fails, not when the value is empty.
/// </summary>
public sealed class BlankAsDraftConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(text) ? "Draft" : text;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() ?? string.Empty;
}
