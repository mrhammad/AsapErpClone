using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PaymentAccountDetailsWindow : Window
{
    private readonly Dictionary<string, string> _accountValues;
    private readonly PaymentAccountLedgerService _ledgerService;
    private PaymentAccountLedgerResult _ledger;

    public PaymentAccountDetailsWindow(
        IDictionary<string, string> accountValues,
        PaymentAccountLedgerService ledgerService)
    {
        InitializeComponent();
        _accountValues = new Dictionary<string, string>(accountValues, StringComparer.OrdinalIgnoreCase);
        _ledgerService = ledgerService;
        _ledger = _ledgerService.Build(_accountValues);
        RenderAccountDetails();
        BindTransactions();
    }

    public bool AccountUpdated { get; private set; }

    public IReadOnlyDictionary<string, string> AccountValues => _accountValues;

    private void RenderAccountDetails()
    {
        var accountName = ReadValue("accountName");
        Title = $"Payment Account — {accountName}";
        AccountNameText.Text = accountName;
        AccountNumberText.Text = DisplayOrNa(ReadValue("accountNumber"));
        BankNameText.Text = DisplayOrNa(ReadValue("bankName"));
        BranchNameText.Text = DisplayOrNa(ReadValue("branchName"));
        LinkedAccountText.Text = DisplayOrNa(ReadValue("linkedAccount"));
        NotesText.Text = string.IsNullOrWhiteSpace(ReadValue("notes")) ? "—" : ReadValue("notes");

        OpeningBalanceText.Text = _ledger.OpeningBalance.ToString("N2", CultureInfo.InvariantCulture);
        CurrentBalanceText.Text = _ledger.CurrentBalance.ToString("N2", CultureInfo.InvariantCulture);

        var status = ReadValue("status", "Inactive");
        StatusText.Text = status.ToUpperInvariant();
        if (status.Contains("Inactive", StringComparison.OrdinalIgnoreCase))
        {
            StatusBadge.Background = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            StatusBadge.BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225));
            StatusText.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
        }
    }

    private void BindTransactions()
    {
        var lines = _ledger.Lines.OrderByDescending(line => line.OccurredAt).ToList();
        TransactionsGrid.ItemsSource = lines;
        TransactionCountText.Text = $"{lines.Count} transaction(s)";
    }

    private void RefreshLedger()
    {
        _ledger = _ledgerService.Build(_accountValues);
        CurrentBalanceText.Text = _ledger.CurrentBalance.ToString("N2", CultureInfo.InvariantCulture);
        BindTransactions();
    }

    private void EditButton_OnClick(object sender, RoutedEventArgs e)
    {
        var wizard = new PaymentAccountWizardWindow(
            isEditMode: true,
            isViewMode: false,
            initialValues: _accountValues) { Owner = this };

        if (ModelessDialogRunner.Show(wizard) == true)
        {
            foreach (var pair in wizard.Values)
            {
                if (pair.Value is not null)
                {
                    _accountValues[pair.Key] = pair.Value;
                }
            }

            AccountUpdated = true;
            RefreshLedger();
            RenderAccountDetails();
        }
    }

    private void BackButton_OnClick(object sender, RoutedEventArgs e) => Close();

    private void ViewLedgerButton_OnClick(object sender, RoutedEventArgs e)
    {
        TransactionsGrid.Focus();
        if (TransactionsGrid.Items.Count > 0)
        {
            TransactionsGrid.ScrollIntoView(TransactionsGrid.Items[0]);
        }
    }

    private void RecordDepositButton_OnClick(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            this,
            "Record Deposit will be available in a future update.",
            "Payment Account",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void TransferFundsButton_OnClick(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            this,
            "Transfer Funds will be available in a future update.",
            "Payment Account",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void TransactionsGrid_OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.Item is PaymentAccountLedgerLine line && !line.AffectsBalance)
        {
            e.Row.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
        }
    }

    private string ReadValue(string key, string fallback = "") =>
        _accountValues.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : fallback;

    private static string DisplayOrNa(string value) =>
        string.IsNullOrWhiteSpace(value) ? "N/A" : value;
}
