using System.Data;
using System.Windows;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class UpdateDeliveryStatusWindow : Window
{
    private readonly DeliveryStatusLookupService _deliveryStatusLookup;
    private readonly string _invoiceNo;

    public UpdateDeliveryStatusWindow(DataRow invoiceRow, DeliveryStatusLookupService deliveryStatusLookup)
    {
        InitializeComponent();
        _deliveryStatusLookup = deliveryStatusLookup;
        _invoiceNo = ReadRowText(invoiceRow, "invoiceNo");
        var customer = ReadRowText(invoiceRow, "customer");
        var currentStatus = ReadRowText(invoiceRow, "deliveryStatus", _deliveryStatusLookup.ResolveDefaultStatusName());

        InvoiceInfoText.Text = string.IsNullOrWhiteSpace(customer)
            ? $"Invoice: {_invoiceNo}"
            : $"Invoice: {_invoiceNo}    Customer: {customer}";
        CurrentStatusText.Text = string.IsNullOrWhiteSpace(currentStatus) ? "Pending" : currentStatus;
        _deliveryStatusLookup.BindDeliveryStatusComboBox(DeliveryStatusComboBox, currentStatus);
    }

    public bool StatusUpdated { get; private set; }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var selected = DeliveryStatusComboBox.SelectedItem?.ToString()?.Trim() ?? DeliveryStatusComboBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(selected))
        {
            MessageBox.Show(this, "Select a delivery status.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!_deliveryStatusLookup.TryUpdateInvoiceDeliveryStatus(_invoiceNo, selected, out var errorMessage))
        {
            MessageBox.Show(this, errorMessage, "Update Delivery Status", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        StatusUpdated = true;
        DialogResult = true;
        Close();
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static string ReadRowText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }
}
