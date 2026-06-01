using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace AsapErpClone.Wpf.Models;

public sealed class ProductLocationInventoryRow : INotifyPropertyChanged
{
    private decimal _stock;
    private int _lowStockAlert;
    private string _binLocation = string.Empty;

    public ProductLocationInventoryRow(string location)
    {
        Location = location;
    }

    public string Location { get; }

    public decimal Stock
    {
        get => _stock;
        set => SetField(ref _stock, value);
    }

    public int LowStockAlert
    {
        get => _lowStockAlert;
        set => SetField(ref _lowStockAlert, value);
    }

    public string BinLocation
    {
        get => _binLocation;
        set => SetField(ref _binLocation, value ?? string.Empty);
    }

    public ProductLocationInventoryEntry ToEntry() =>
        new()
        {
            Location = Location,
            Stock = Stock,
            LowStockAlert = LowStockAlert,
            BinLocation = BinLocation
        };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
