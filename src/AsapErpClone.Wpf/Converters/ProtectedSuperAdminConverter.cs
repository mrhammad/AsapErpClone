using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Converters;

public sealed class ProtectedSuperAdminConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is DataRowView rowView)
        {
            return SystemUserBootstrapService.IsProtectedSuperAdmin(rowView.Row);
        }

        return false;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
