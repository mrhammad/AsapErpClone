using System.Globalization;
using System.Windows;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PosHeldSalesWindow : Window
{
    private readonly PosHeldSaleStore _store;
    private readonly List<HeldSaleListItem> _items = [];

    public PosHeldSalesWindow(PosHeldSaleStore store)
    {
        InitializeComponent();
        _store = store;
        Reload();
    }

    public PosHeldSale? SelectedHold { get; private set; }

    private void Reload()
    {
        _items.Clear();
        foreach (var hold in _store.LoadAll())
        {
            var subtotal = hold.Lines.Sum(line => line.Quantity * line.UnitPrice);
            var tax = hold.Lines.Sum(line =>
            {
                var baseAmount = line.Quantity * line.UnitPrice;
                return baseAmount * (line.GstRate / 100m);
            });
            var total = subtotal + tax - hold.Discount + hold.Shipping;
            if (total < 0)
            {
                total = 0;
            }

            _items.Add(new HeldSaleListItem
            {
                Hold = hold,
                HoldId = hold.HoldId,
                HeldAtDisplay = hold.HeldAt.ToString("MM/dd/yyyy HH:mm", CultureInfo.InvariantCulture),
                Customer = string.IsNullOrWhiteSpace(hold.Customer) ? "Walk-In" : hold.Customer,
                ItemCount = hold.Lines.Count.ToString(CultureInfo.InvariantCulture),
                TotalDisplay = total.ToString("0.00", CultureInfo.InvariantCulture)
            });
        }

        HeldSalesGrid.ItemsSource = null;
        HeldSalesGrid.ItemsSource = _items;
    }

    private void RestoreButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (HeldSalesGrid.SelectedItem is not HeldSaleListItem selected)
        {
            MessageBox.Show(this, "Select a held sale to restore.", "Held Sales", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectedHold = selected.Hold;
        DialogResult = true;
        Close();
    }

    private void DeleteButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (HeldSalesGrid.SelectedItem is not HeldSaleListItem selected)
        {
            MessageBox.Show(this, "Select a held sale to delete.", "Held Sales", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (MessageBox.Show(this, $"Delete held sale {selected.HoldId}?", "Held Sales", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _store.Delete(selected.HoldId);
        Reload();
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private sealed class HeldSaleListItem
    {
        public PosHeldSale Hold { get; init; } = null!;

        public string HoldId { get; init; } = string.Empty;

        public string HeldAtDisplay { get; init; } = string.Empty;

        public string Customer { get; init; } = string.Empty;

        public string ItemCount { get; init; } = string.Empty;

        public string TotalDisplay { get; init; } = string.Empty;
    }
}
