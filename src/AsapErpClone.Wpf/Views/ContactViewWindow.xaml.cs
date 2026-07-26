using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class ContactViewWindow : Window
{
    private readonly Dictionary<string, string> _contactValues;
    private readonly ContactLedgerService _ledgerService;

    public ContactViewWindow(
        IDictionary<string, string> contactValues,
        ContactLedgerService ledgerService)
    {
        InitializeComponent();
        _contactValues = new Dictionary<string, string>(contactValues, StringComparer.OrdinalIgnoreCase);
        _ledgerService = ledgerService;
        RenderSummary();
    }

    public bool ContactUpdated { get; private set; }

    public Dictionary<string, string?>? UpdatedValues { get; private set; }

    private void RenderSummary()
    {
        var name = ReadValue("contactName");
        var type = ReadValue("contactType");
        var status = ReadValue("status", "Active");
        ContactNameText.Text = name;
        ContactMetaText.Text = $"{type} · {status} · #{ReadValue("contactCode")}";

        DetailsPanel.Children.Clear();
        AddDetailRow("Business", ReadValue("businessName"));
        AddDetailRow("Mobile", ReadValue("mobile"));
        AddDetailRow("Email", ReadValue("email"));
        AddDetailRow("City", ReadValue("city"));
        AddDetailRow("Opening", FormatCurrency(ResolveOutstandingOpeningDisplay()));
        AddDetailRow("Advance", FormatCurrency(ReadValue("advance")));
        AddDetailRow("Closing", FormatCurrency(ReadValue("closing")));
        AddDetailRow("Credit Limit", FormatCurrency(ReadValue("creditLimit")));
        AddDetailRow("Payment Terms", $"{ReadValue("paymentTermDays", "0")} days");
        AddDetailRow("Manager", ReadValue("clientManager", ReadValue("manager")));
    }

    private void AddDetailRow(string label, string value)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var labelBlock = new TextBlock
        {
            Text = label,
            Foreground = System.Windows.Media.Brushes.Gray,
            FontWeight = FontWeights.SemiBold
        };
        Grid.SetColumn(labelBlock, 0);

        var valueBlock = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(value) ? "—" : value,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetColumn(valueBlock, 1);

        grid.Children.Add(labelBlock);
        grid.Children.Add(valueBlock);
        DetailsPanel.Children.Add(grid);
    }

    private void ViewLedgerButton_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var ledger = _ledgerService.Build(_contactValues);
            var window = new ContactAccountLedgerWindow(ledger) { Owner = this };
            ModelessDialogRunner.Show(window);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Contact Ledger", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void EditContactButton_OnClick(object sender, RoutedEventArgs e)
    {
        var wizard = new ContactWizardWindow(isEditMode: true, _contactValues) { Owner = this };
        if (ModelessDialogRunner.Show(wizard) != true)
        {
            return;
        }

        UpdatedValues = wizard.Values;
        ContactUpdated = true;
        foreach (var pair in wizard.Values)
        {
            if (pair.Value is not null)
            {
                _contactValues[pair.Key] = pair.Value;
            }
        }

        RenderSummary();
    }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(true);
    }

    private string ResolveOutstandingOpeningDisplay()
    {
        var paymentStore = new DocumentPaymentStore();
        var openingService = new ContactOpeningBalanceService(paymentStore);
        var values = _contactValues.ToDictionary(
            pair => pair.Key,
            pair => (string?)pair.Value,
            StringComparer.OrdinalIgnoreCase);
        if (!ContactOpeningBalanceService.SupportsOpeningPayment(ReadValue("contactType")))
        {
            return ReadValue("opening", "0");
        }

        return openingService.GetOutstandingOpening(values)
            .ToString("0.00", CultureInfo.InvariantCulture);
    }

    private string ReadValue(string key, string fallback = "") =>
        _contactValues.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

    private static string FormatCurrency(string raw)
    {
        return decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount)
            ? amount.ToString("N2", CultureInfo.InvariantCulture)
            : raw;
    }
}
