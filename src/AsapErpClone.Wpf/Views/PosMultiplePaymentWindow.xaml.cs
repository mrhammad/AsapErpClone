using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PosMultiplePaymentWindow : Window
{
    private readonly ObservableCollection<PosPaymentRow> _payments = [];
    private readonly string _customerName;
    private readonly string[] _allowedMethods;

    public PosMultiplePaymentWindow(decimal totalDue, string? customerName = null)
    {
        InitializeComponent();
        _customerName = customerName?.Trim() ?? string.Empty;
        _allowedMethods = WalkInCustomerPaymentRules.ResolveAllowedPaymentMethods(_customerName);
        TotalDue = totalDue;
        TotalDueTextBlock.Text = totalDue.ToString("0.00", CultureInfo.InvariantCulture);

        MethodColumn.ItemsSource = _allowedMethods;
        PaymentsGrid.ItemsSource = _payments;
        _payments.Add(new PosPaymentRow { Method = "Cash", Amount = totalDue });
        RefreshTotals();
    }

    public decimal TotalDue { get; }

    public IReadOnlyList<PosPaymentRow> Payments => _payments;

    public string PaymentSummary =>
        string.Join(", ", _payments.Select(row => $"{row.Method} {row.Amount:0.00}"));

    private void AddPaymentButton_OnClick(object sender, RoutedEventArgs e)
    {
        var balance = Math.Max(0, TotalDue - _payments.Sum(row => row.Amount));
        _payments.Add(new PosPaymentRow
        {
            Method = _allowedMethods[0],
            Amount = balance > 0 ? balance : 0
        });
        RefreshTotals();
    }

    private void PaymentsGrid_OnCellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        Dispatcher.BeginInvoke(RefreshTotals, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void RefreshTotals()
    {
        var paid = _payments.Sum(row => row.Amount);
        var balance = TotalDue - paid;
        TotalPaidTextBlock.Text = paid.ToString("0.00", CultureInfo.InvariantCulture);
        BalanceTextBlock.Text = balance.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private void CompleteButton_OnClick(object sender, RoutedEventArgs e)
    {
        var paid = _payments.Sum(row => row.Amount);
        if (paid < TotalDue)
        {
            MessageBox.Show(this, "Total paid must cover the amount payable.", "Multiple Payment", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_payments.Any(row => string.IsNullOrWhiteSpace(row.Method) || row.Amount <= 0))
        {
            MessageBox.Show(this, "Each payment must have a method and amount greater than zero.", "Multiple Payment", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        foreach (var row in _payments)
        {
            var walkInError = WalkInCustomerPaymentRules.TryValidate(_customerName, row.Method);
            if (!string.IsNullOrWhiteSpace(walkInError))
            {
                MessageBox.Show(this, walkInError, "Walk-in Customer", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        this.CloseWithResult(true);
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }
}

public sealed class PosPaymentRow
{
    public string Method { get; set; } = "Cash";

    public decimal Amount { get; set; }
}
