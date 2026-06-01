using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class ContactAccountLedgerWindow : Window
{
    private readonly ContactLedgerResult _ledger;

    public ContactAccountLedgerWindow(ContactLedgerResult ledger)
    {
        InitializeComponent();
        _ledger = ledger;
        HeaderText.Text = $"Ledger — {ledger.ContactName}";
        SubHeaderText.Text = $"{ledger.ContactType} · Closing {ledger.ClosingDisplay}";
        Title = $"Ledger - {ledger.ContactName}";
        LedgerGrid.ItemsSource = ledger.Lines;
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
        LedgerExportService.Print(table, HeaderText.Text, this);
    }

    private void ExportTable(ReportTableResult table, bool isPdf)
    {
        try
        {
            LedgerExportService.Export(table, HeaderText.Text, isPdf);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void LedgerGrid_OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.Item is not ContactLedgerLine line)
        {
            return;
        }

        if (line.IsClosingRow)
        {
            e.Row.Background = new SolidColorBrush(Color.FromRgb(254, 243, 199));
            e.Row.FontWeight = FontWeights.Bold;
        }
    }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e) => Close();
}
