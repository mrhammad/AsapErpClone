using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Converters;

public sealed class PurchaseReturnBadgeVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var row = value switch
        {
            DataRowView rowView => rowView.Row,
            DataRow dataRow => dataRow,
            _ => null
        };

        if (row is null)
        {
            return Visibility.Collapsed;
        }

        if (ReadText(row, PurchaseReturnBalanceService.HasReturnFlagColumn).Equals("Yes", StringComparison.OrdinalIgnoreCase))
        {
            return Visibility.Visible;
        }

        var paymentStatus = ReadText(row, "paymentStatus");
        if (paymentStatus.Equals("Returned", StringComparison.OrdinalIgnoreCase))
        {
            return Visibility.Visible;
        }

        var returnedAmount = ReadDecimal(row, PurchaseReturnBalanceService.ReturnedAmountColumn);
        return returnedAmount > 0.01m ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static string ReadText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }

    private static decimal ReadDecimal(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return 0m;
        }

        return decimal.TryParse(row[column]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }
}
