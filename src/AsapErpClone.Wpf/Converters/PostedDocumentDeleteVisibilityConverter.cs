using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AsapErpClone.Wpf.Converters;

public sealed class PostedDocumentDeleteVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not DataRowView rowView)
        {
            return Visibility.Visible;
        }

        return IsPostedDocumentRow(rowView.Row) ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static bool IsPostedDocumentRow(DataRow row)
    {
        if (row.Table.Columns.Contains("postingStatus") &&
            ReadText(row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (row.Table.Columns.Contains("journalReference") &&
            !string.IsNullOrWhiteSpace(ReadText(row, "journalReference")))
        {
            return true;
        }

        if (row.Table.Columns.Contains("isPostedLocked") &&
            ReadText(row, "isPostedLocked").Equals("Yes", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    private static string ReadText(DataRow row, string columnName)
    {
        if (!row.Table.Columns.Contains(columnName))
        {
            return string.Empty;
        }

        return row[columnName]?.ToString()?.Trim() ?? string.Empty;
    }
}
