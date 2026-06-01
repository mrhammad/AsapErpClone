using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace AsapErpClone.Wpf.Views;

public partial class PosMultiplePaymentWindow : Window
{
    private static readonly string[] PaymentMethods = ["Cash", "Card", "Bank Transfer", "Cheque"];

    private readonly ObservableCollection<PosPaymentRow> _payments = [];

    public PosMultiplePaymentWindow(decimal totalDue)
    {
        InitializeComponent();
        TotalDue = totalDue;
        TotalDueTextBlock.Text = totalDue.ToString("0.00", CultureInfo.InvariantCulture);

        MethodColumn.ItemsSource = PaymentMethods;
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
            Method = "Card",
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

        DialogResult = true;
        Close();
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}

public sealed class PosPaymentRow
{
    public string Method { get; set; } = "Cash";

    public decimal Amount { get; set; }
}
