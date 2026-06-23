using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AsapErpClone.Wpf.Models;

public sealed class LoadFormPendingInvoiceRow : INotifyPropertyChanged
{
    private bool _isSelected;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public string InvoiceNo { get; init; } = string.Empty;

    public string Customer { get; init; } = string.Empty;

    public string StoreName { get; init; } = string.Empty;

    public string InvoiceDate { get; init; } = string.Empty;

    public string DeliveryStatus { get; init; } = string.Empty;

    public string OrderBooker { get; init; } = string.Empty;

    public decimal IssuedUnits { get; init; }

    public decimal InvoiceAmount { get; init; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
