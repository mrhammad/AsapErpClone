using System.Globalization;
using System.Windows;
using System.Windows.Input;

namespace AsapErpClone.Wpf.Views;

public partial class PosCashPaymentWindow : Window
{
    public PosCashPaymentWindow(decimal totalDue)
    {
        InitializeComponent();
        TotalDue = totalDue;
        TotalDueTextBlock.Text = totalDue.ToString("0.00", CultureInfo.InvariantCulture);
        AmountTenderedTextBox.Text = totalDue.ToString("0.00", CultureInfo.InvariantCulture);
        UpdateChange();
        Loaded += (_, _) =>
        {
            AmountTenderedTextBox.Focus();
            AmountTenderedTextBox.SelectAll();
        };
    }

    public decimal TotalDue { get; }

    public decimal AmountTendered { get; private set; }

    public decimal Change { get; private set; }

    private void AmountTenderedTextBox_OnTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        UpdateChange();

    private void AmountTenderedTextBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TryComplete();
            e.Handled = true;
        }
    }

    private void UpdateChange()
    {
        if (!decimal.TryParse(AmountTenderedTextBox.Text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var tendered))
        {
            tendered = 0;
        }

        Change = tendered - TotalDue;
        ChangeTextBlock.Text = Change.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private void CompleteButton_OnClick(object sender, RoutedEventArgs e) => TryComplete();

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void TryComplete()
    {
        if (!decimal.TryParse(AmountTenderedTextBox.Text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var tendered) ||
            tendered < TotalDue)
        {
            MessageBox.Show(this, "Amount tendered must be at least the total payable.", "Cash Payment", MessageBoxButton.OK, MessageBoxImage.Warning);
            AmountTenderedTextBox.Focus();
            AmountTenderedTextBox.SelectAll();
            return;
        }

        AmountTendered = tendered;
        Change = tendered - TotalDue;
        DialogResult = true;
        Close();
    }
}
