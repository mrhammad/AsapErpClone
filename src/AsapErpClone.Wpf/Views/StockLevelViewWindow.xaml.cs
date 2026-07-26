using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class StockLevelViewWindow : Window
{
    private readonly Dictionary<string, string> _rowValues;
    private readonly ProductStockMovementLedgerService _ledgerService;
    private readonly LocationLookupService _locationLookup;

    public StockLevelViewWindow(
        IDictionary<string, string> rowValues,
        ProductStockMovementLedgerService ledgerService,
        LocationLookupService locationLookup)
    {
        InitializeComponent();
        _rowValues = new Dictionary<string, string>(rowValues, StringComparer.OrdinalIgnoreCase);
        _ledgerService = ledgerService;
        _locationLookup = locationLookup;
        RenderSummary();
    }

    private void RenderSummary()
    {
        var productName = ReadValue("productName");
        var sku = ReadValue("sku");
        var location = ReadValue("location");
        ProductNameText.Text = productName;
        ProductMetaText.Text = $"{sku} · {location} · Stock {FormatQty(ReadValue("quantity"))}";

        DetailsPanel.Children.Clear();
        AddDetailRow("SKU", sku);
        AddDetailRow("Location", location);
        AddDetailRow("Category", ReadValue("category"));
        AddDetailRow("Unit", ReadValue("unit"));
        AddDetailRow("Quantity", FormatQty(ReadValue("quantity")));
        AddDetailRow("Cost Price", FormatCurrency(ReadValue("costPrice")));
        AddDetailRow("Value", FormatCurrency(ReadValue("value")));
        AddDetailRow("Minimum Level", FormatQty(ReadValue("minimumLevel")));
        AddDetailRow("Status", ReadValue("status", "Normal"));
        AddDetailRow("Last Updated", ReadValue("lastUpdated"));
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
            var rowLocation = ReadValue("location");
            var location = _locationLookup.CanonicalizeLocation(rowLocation);
            if (string.IsNullOrWhiteSpace(location))
            {
                location = "All Warehouses";
            }

            var request = new StockMovementLedgerRequest
            {
                Sku = ReadValue("sku"),
                ProductName = ReadValue("productName"),
                Location = location,
                FromDate = new DateTime(2020, 1, 1),
                ToDate = DateTime.Today
            };

            var ledger = _ledgerService.Build(request);
            var window = new ProductStockMovementLedgerWindow(
                ledger,
                _ledgerService,
                _locationLookup,
                request) { Owner = this };
            ModelessDialogRunner.Show(window);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Stock Movement Ledger", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e) => Close();

    private string ReadValue(string key, string fallback = "") =>
        _rowValues.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

    private static string FormatCurrency(string raw) =>
        decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount)
            ? amount.ToString("N2", CultureInfo.InvariantCulture)
            : raw;

    private static string FormatQty(string raw) =>
        decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var qty)
            ? qty.ToString("0.##", CultureInfo.InvariantCulture)
            : raw;
}
