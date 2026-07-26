using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class ProductStockMovementLedgerWindow : Window
{
    private readonly ProductStockMovementLedgerService _ledgerService;
    private readonly LocationLookupService _locationLookup;
    private StockMovementLedgerRequest _request;
    private StockMovementLedgerResult _ledger = new();

    public ProductStockMovementLedgerWindow(
        StockMovementLedgerResult ledger,
        ProductStockMovementLedgerService ledgerService,
        LocationLookupService locationLookup,
        StockMovementLedgerRequest request)
    {
        InitializeComponent();
        _ledgerService = ledgerService;
        _locationLookup = locationLookup;
        _request = request;
        BindWarehouseOptions();
        BindFilters(request);
        RenderLedger(ledger);
    }

    private void BindWarehouseOptions()
    {
        var additional = string.IsNullOrWhiteSpace(_request.Location)
            ? null
            : new[] { _request.Location };
        var options = _locationLookup
            .LoadFilterOptions(
                additionalValues: additional,
                includeAllOption: true,
                allOptionLabel: "All Warehouses")
            .ToList();
        WarehouseCombo.ItemsSource = options;
    }

    private void BindFilters(StockMovementLedgerRequest request)
    {
        FromDatePicker.SelectedDate = request.FromDate;
        ToDatePicker.SelectedDate = request.ToDate;

        var location = string.IsNullOrWhiteSpace(request.Location)
            ? "All Warehouses"
            : request.Location;

        if (WarehouseCombo.Items.Cast<object>().Any(item =>
                string.Equals(item?.ToString(), location, StringComparison.OrdinalIgnoreCase)))
        {
            WarehouseCombo.SelectedItem = location;
        }
        else
        {
            WarehouseCombo.SelectedItem = WarehouseCombo.Items
                .Cast<object>()
                .FirstOrDefault(item =>
                    string.Equals(item?.ToString(), "All Warehouses", StringComparison.OrdinalIgnoreCase));
        }
    }

    private void RenderLedger(StockMovementLedgerResult ledger)
    {
        _ledger = ledger;
        Title = $"Stock Ledger - {ledger.ProductName}";
        ProductTitleText.Text = ledger.ProductName;
        LocationBadgeText.Text = ledger.LocationLabel.ToUpperInvariant();
        StockBadgeText.Text = $"STOCK: {ledger.CurrentStock:0.##}";
        UpdateReconciliationBadge(ledger);
        LedgerSubtitleText.Text =
            $"{ledger.Sku} · {ledger.FromDate:dd MMM, yyyy} – {ledger.ToDate:dd MMM, yyyy}";
        LedgerTableTitleText.Text =
            $"Stock Movement Ledger ({ledger.TransactionCount} transaction(s))";
        LedgerGrid.ItemsSource = ledger.Lines;
        SummaryItemsControl.ItemsSource = ledger.TypeSummaries
            .Where(summary => summary.TransactionCount > 0)
            .ToList();
    }

    private void UpdateReconciliationBadge(StockMovementLedgerResult ledger)
    {
        if (ledger.IsReconciled)
        {
            ReconciliationBadge.Background = new SolidColorBrush(Color.FromRgb(220, 252, 231));
            ReconciliationBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(21, 128, 61));
            ReconciliationBadgeText.Text = "BALANCED";
        }
        else
        {
            ReconciliationBadge.Background = new SolidColorBrush(Color.FromRgb(254, 243, 199));
            ReconciliationBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(180, 83, 9));
            ReconciliationBadgeText.Text = $"DIFF: {ledger.ReconciliationDifferenceDisplay}";
        }

        ReconciliationBadge.ToolTip =
            $"Snapshot stock: {ledger.CurrentStock:0.##}\n" +
            $"Ledger closing: {ledger.TransactionClosingStock:0.##}\n" +
            $"Difference: {ledger.ReconciliationDifferenceDisplay}";
    }

    private void ApplyFiltersButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (FromDatePicker.SelectedDate is null || ToDatePicker.SelectedDate is null)
        {
            MessageBox.Show(this, "Select both From Date and To Date.", "Filters", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (FromDatePicker.SelectedDate > ToDatePicker.SelectedDate)
        {
            MessageBox.Show(this, "From Date cannot be after To Date.", "Filters", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _request = new StockMovementLedgerRequest
        {
            Sku = _request.Sku,
            ProductName = _request.ProductName,
            Location = WarehouseCombo.SelectedItem?.ToString(),
            FromDate = FromDatePicker.SelectedDate.Value,
            ToDate = ToDatePicker.SelectedDate.Value
        };

        try
        {
            RenderLedger(_ledgerService.Build(_request));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Stock Movement Ledger", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ResetFiltersButton_OnClick(object sender, RoutedEventArgs e)
    {
        _request = new StockMovementLedgerRequest
        {
            Sku = _request.Sku,
            ProductName = _request.ProductName,
            Location = _request.Location,
            FromDate = new DateTime(2020, 1, 1),
            ToDate = DateTime.Today
        };
        BindFilters(_request);
        ApplyFiltersButton_OnClick(sender, e);
    }

    private void ExportButton_OnClick(object sender, RoutedEventArgs e)
    {
        var table = LedgerExportService.ToReportTable(_ledger);
        var menu = new ContextMenu();
        var csvItem = new MenuItem { Header = "Export as CSV / Excel" };
        csvItem.Click += (_, _) => ExportTable(table, isPdf: false);
        var pdfItem = new MenuItem { Header = "Export as PDF" };
        pdfItem.Click += (_, _) => ExportTable(table, isPdf: true);
        menu.Items.Add(csvItem);
        menu.Items.Add(pdfItem);
        menu.PlacementTarget = ExportButton;
        menu.IsOpen = true;
    }

    private void PrintButton_OnClick(object sender, RoutedEventArgs e)
    {
        var table = LedgerExportService.ToReportTable(_ledger);
        LedgerExportService.Print(table, $"Stock Ledger — {_ledger.ProductName}", this);
    }

    private void ExportTable(ReportTableResult table, bool isPdf)
    {
        try
        {
            LedgerExportService.Export(table, $"Stock Ledger — {_ledger.ProductName}", isPdf);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void BackButton_OnClick(object sender, RoutedEventArgs e) => Close();

    private void LedgerGrid_OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.Item is not StockMovementLedgerLine line)
        {
            return;
        }

        if (line.IsOpeningRow)
        {
            e.Row.Background = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            e.Row.Foreground = Brushes.White;
            e.Row.FontWeight = FontWeights.Bold;
            return;
        }

        if (line.IsClosingRow)
        {
            e.Row.Background = new SolidColorBrush(Color.FromRgb(237, 233, 254));
            e.Row.FontWeight = FontWeights.Bold;
        }
    }
}
