using System.Globalization;
using System.Windows.Data;

namespace AsapErpClone.Wpf.Converters;

/// <summary>
/// Maps the per-user payment supervision flag to a friendly grid label.
/// Blank/unknown values default to "Enabled" to match runtime behavior.
/// </summary>
public sealed class PaymentSupervisionDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value?.ToString()?.Trim();
        var disabled = text is not null &&
            (text.Equals("false", StringComparison.OrdinalIgnoreCase) ||
             text.Equals("no", StringComparison.OrdinalIgnoreCase) ||
             text.Equals("0", StringComparison.Ordinal));

        return disabled ? "Disabled" : "Enabled";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
