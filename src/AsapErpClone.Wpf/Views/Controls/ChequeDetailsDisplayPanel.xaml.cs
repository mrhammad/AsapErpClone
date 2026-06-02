using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Views.Controls;

public partial class ChequeDetailsDisplayPanel : UserControl
{
    public ChequeDetailsDisplayPanel()
    {
        InitializeComponent();
    }

    public void BindPayment(DocumentPaymentRecord? payment)
    {
        if (payment is null || !payment.IsCheque || string.IsNullOrWhiteSpace(payment.ChequeNumber))
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        ChequeNumberText.Text = payment.ChequeNumber;
        BankNameText.Text = string.IsNullOrWhiteSpace(payment.ChequeBankName) ? "—" : payment.ChequeBankName;
        if (payment.ChequeExpectedCreditDate.HasValue)
        {
            ExpectedDateRow.Visibility = Visibility.Visible;
            ExpectedCreditDateText.Text = payment.ChequeExpectedCreditDate.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        }
        else
        {
            ExpectedDateRow.Visibility = Visibility.Collapsed;
        }

        Visibility = Visibility.Visible;
    }
}
