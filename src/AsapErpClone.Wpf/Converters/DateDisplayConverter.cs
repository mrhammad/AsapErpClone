using System.Globalization;
using System.Windows.Data;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Converters;

public sealed class DateDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value?.ToString()?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date) &&
            !TransactionDateTimeHelper.TryParse(text, out date))
        {
            return text;
        }

        return TransactionDateTimeHelper.FormatGridDateTime(date);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() ?? string.Empty;
}
