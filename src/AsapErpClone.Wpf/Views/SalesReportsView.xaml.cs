using System.Collections.ObjectModel;
using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;
using Microsoft.Win32;

namespace AsapErpClone.Wpf.Views;

public partial class SalesReportsView : UserControl
{
    private SalesReportService? _reportService;
    private readonly ObservableCollection<SalesReportRow> _allRows = [];
    private readonly List<SalesReportRow> _filteredRows = [];
    private SalesReportViewMode _viewMode = SalesReportViewMode.Summary;
    private SalesReportFilter _filter = new();
    private int _currentPage = 1;
    private int _pageSize = 25;
    private bool _isInitialized;

    public SalesReportsView()
    {
        InitializeComponent();
        Loaded += (_, _) => EnsureInitialized();
    }

    public void Initialize(JsonRecordStore recordStore, DocumentLineStore lineStore, ModuleSchemaCatalog schemaCatalog)
    {
        _reportService = new SalesReportService(recordStore, lineStore, schemaCatalog);
        EnsureInitialized();
    }

    public void RefreshReport()
    {
        EnsureInitialized();
        LoadReport();
    }

    private void EnsureInitialized()
    {
        if (_isInitialized || _reportService is null)
        {
            return;
        }

        _isInitialized = true;
        PaymentStatusFilterCombo.ItemsSource = new[]
        {
            "All Status",
            "Unpaid",
            "Partial",
            "Paid",
            "Refunded"
        };
        PaymentStatusFilterCombo.SelectedIndex = 0;

        PageSizeCombo.ItemsSource = new[] { "10", "25", "50", "100" };
        PageSizeCombo.SelectedItem = "25";

        CustomerFilterCombo.ItemsSource = _reportService.LoadCustomerOptions();
        CustomerFilterCombo.SelectedIndex = 0;

        SetViewMode(SalesReportViewMode.Summary);
        LoadReport();
    }

    private void ViewModeButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag)
        {
            return;
        }

        if (!Enum.TryParse<SalesReportViewMode>(tag, ignoreCase: true, out var mode))
        {
            return;
        }

        SetViewMode(mode);
        LoadReport();
    }

    private void SetViewMode(SalesReportViewMode mode)
    {
        _viewMode = mode;
        HighlightViewButton(SummaryViewButton, mode == SalesReportViewMode.Summary);
        HighlightViewButton(ByCustomerViewButton, mode == SalesReportViewMode.ByCustomer);
        HighlightViewButton(ByProductViewButton, mode == SalesReportViewMode.ByProduct);
        HighlightViewButton(DailyViewButton, mode == SalesReportViewMode.Daily);
        ConfigureGridColumns();
    }

    private static void HighlightViewButton(Button button, bool active)
    {
        if (active)
        {
            button.Background = new SolidColorBrush(Color.FromRgb(37, 99, 235));
            button.Foreground = Brushes.White;
            button.BorderBrush = new SolidColorBrush(Color.FromRgb(29, 78, 216));
            return;
        }

        button.ClearValue(BackgroundProperty);
        button.ClearValue(ForegroundProperty);
        button.ClearValue(BorderBrushProperty);
    }

    private void ApplyFiltersButton_OnClick(object sender, RoutedEventArgs e)
    {
        _filter = ReadFilter();
        _currentPage = 1;
        LoadReport();
    }

    private void ResetFiltersButton_OnClick(object sender, RoutedEventArgs e)
    {
        CustomerFilterCombo.SelectedIndex = 0;
        PaymentStatusFilterCombo.SelectedIndex = 0;
        FromDatePicker.SelectedDate = null;
        ToDatePicker.SelectedDate = null;
        GridSearchTextBox.Text = string.Empty;
        _filter = new SalesReportFilter();
        _currentPage = 1;
        LoadReport();
    }

    private void GridSearchTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        _filter.GridSearch = GridSearchTextBox.Text;
        _currentPage = 1;
        LoadReport();
    }

    private void PageSizeCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || PageSizeCombo.SelectedItem is not string pageSizeText)
        {
            return;
        }

        if (int.TryParse(pageSizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pageSize))
        {
            _pageSize = pageSize;
            _currentPage = 1;
            BindCurrentPage();
        }
    }

    private void PreviousPageButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_currentPage > 1)
        {
            _currentPage--;
            BindCurrentPage();
        }
    }

    private void NextPageButton_OnClick(object sender, RoutedEventArgs e)
    {
        var totalPages = GetTotalPages();
        if (_currentPage < totalPages)
        {
            _currentPage++;
            BindCurrentPage();
        }
    }

    private void ToggleFiltersButton_OnClick(object sender, RoutedEventArgs e)
    {
        var show = FiltersPanel.Visibility != Visibility.Visible;
        FiltersPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ToggleFiltersButton.Content = show ? "Hide" : "Show";
    }

    private void ExportButton_OnClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        var csvItem = new MenuItem { Header = "Export as CSV" };
        csvItem.Click += (_, _) => ExportReport(isPdf: false);
        var pdfItem = new MenuItem { Header = "Export as PDF" };
        pdfItem.Click += (_, _) => ExportReport(isPdf: true);
        menu.Items.Add(csvItem);
        menu.Items.Add(pdfItem);
        menu.PlacementTarget = ExportButton;
        menu.IsOpen = true;
    }

    private void ExportReport(bool isPdf)
    {
        if (_reportService is null)
        {
            return;
        }

        var rows = GetExportRows();
        if (rows.Count == 0)
        {
            MessageBox.Show(Window.GetWindow(this), "No data to export for the current filters.", "Sales Reports", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = isPdf ? "Export Sales Report (PDF)" : "Export Sales Report (CSV)",
            Filter = isPdf ? "PDF files (*.pdf)|*.pdf" : "CSV files (*.csv)|*.csv",
            FileName = $"sales-report-{DateTime.Now:yyyyMMdd-HHmmss}.{(isPdf ? "pdf" : "csv")}"
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            var title = GetReportTitle();
            var filter = ReadFilter();
            if (isPdf)
            {
                ReportExportService.ExportPdf(dialog.FileName, title, _viewMode, rows, filter);
            }
            else
            {
                ReportExportService.ExportCsv(dialog.FileName, title, _viewMode, rows, filter);
            }

            MessageBox.Show(Window.GetWindow(this), $"Report exported to:\n{dialog.FileName}", "Sales Reports", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PrintButton_OnClick(object sender, RoutedEventArgs e)
    {
        var rows = GetExportRows();
        if (rows.Count == 0)
        {
            MessageBox.Show(Window.GetWindow(this), "No data to print for the current filters.", "Sales Reports", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var document = BuildPrintDocument(rows);
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        document.PageHeight = dialog.PrintableAreaHeight;
        document.PageWidth = dialog.PrintableAreaWidth;
        document.PagePadding = new Thickness(48);
        document.ColumnGap = 0;
        document.ColumnWidth = dialog.PrintableAreaWidth;
        dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, GetReportTitle());
    }

    private FlowDocument BuildPrintDocument(IReadOnlyList<SalesReportRow> rows)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12
        };

        document.Blocks.Add(new Paragraph(new Run(GetReportTitle())) { FontSize = 18, FontWeight = FontWeights.Bold });
        document.Blocks.Add(new Paragraph(new Run(ReportExportService.BuildFilterSummaryForDisplay(ReadFilter()))) { FontSize = 11, Foreground = Brushes.DimGray });

        var table = new Table { CellSpacing = 0 };
        var headers = GetColumnDefinitions().Select(column => column.Header).ToArray();
        table.Columns.Add(new TableColumn());
        for (var index = 1; index < headers.Length; index++)
        {
            table.Columns.Add(new TableColumn());
        }

        var headerRowGroup = new TableRowGroup();
        var headerRow = new TableRow { Background = Brushes.Black, Foreground = Brushes.White, FontWeight = FontWeights.Bold };
        foreach (var header in headers)
        {
            headerRow.Cells.Add(new TableCell(new Paragraph(new Run(header))) { Padding = new Thickness(6) });
        }

        headerRowGroup.Rows.Add(headerRow);
        table.RowGroups.Add(headerRowGroup);

        var bodyGroup = new TableRowGroup();
        foreach (var row in rows)
        {
            var tableRow = new TableRow();
            foreach (var value in GetColumnDefinitions().Select(column => column.ValueSelector(row)))
            {
                tableRow.Cells.Add(new TableCell(new Paragraph(new Run(value))) { Padding = new Thickness(6) });
            }

            bodyGroup.Rows.Add(tableRow);
        }

        table.RowGroups.Add(bodyGroup);
        document.Blocks.Add(table);
        return document;
    }

    private void LoadReport()
    {
        if (_reportService is null)
        {
            return;
        }

        _filter = ReadFilter();
        _allRows.Clear();
        foreach (var row in _reportService.BuildReport(_viewMode, _filter))
        {
            _allRows.Add(row);
        }

        _filteredRows.Clear();
        _filteredRows.AddRange(_allRows);
        BindCurrentPage();
    }

    private SalesReportFilter ReadFilter() => new()
    {
        Customer = CustomerFilterCombo.SelectedItem?.ToString() ?? "All Customers",
        PaymentStatus = PaymentStatusFilterCombo.SelectedItem?.ToString() ?? "All Status",
        FromDate = FromDatePicker.SelectedDate,
        ToDate = ToDatePicker.SelectedDate,
        GridSearch = GridSearchTextBox.Text
    };

    private List<SalesReportRow> GetExportRows() =>
        _reportService?.BuildReport(_viewMode, ReadFilter()).ToList() ?? [];

    private void BindCurrentPage()
    {
        var totalPages = GetTotalPages();
        if (_currentPage > totalPages)
        {
            _currentPage = totalPages;
        }

        if (_currentPage < 1)
        {
            _currentPage = 1;
        }

        var pageRows = _filteredRows
            .Skip((_currentPage - 1) * _pageSize)
            .Take(_pageSize)
            .ToList();

        ReportGrid.ItemsSource = pageRows;
        var totalAmount = _filteredRows.Sum(row => row.Total);
        ReportSummaryText.Text = $"{_filteredRows.Count} record(s) | Total: {totalAmount:N2}";
        PageInfoText.Text = $"Page {_currentPage} of {totalPages}";
        PreviousPageButton.IsEnabled = _currentPage > 1;
        NextPageButton.IsEnabled = _currentPage < totalPages;
    }

    private int GetTotalPages()
    {
        if (_filteredRows.Count == 0)
        {
            return 1;
        }

        return (int)Math.Ceiling(_filteredRows.Count / (double)_pageSize);
    }

    private string GetReportTitle() => _viewMode switch
    {
        SalesReportViewMode.ByCustomer => "Sales Reports - By Customer",
        SalesReportViewMode.ByProduct => "Sales Reports - By Product",
        SalesReportViewMode.Daily => "Sales Reports - Daily",
        _ => "Sales Reports - Summary"
    };

    private void ConfigureGridColumns()
    {
        ReportGrid.Columns.Clear();
        foreach (var column in GetColumnDefinitions())
        {
            ReportGrid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Header,
                Binding = new System.Windows.Data.Binding(column.BindingPath)
                {
                    StringFormat = column.StringFormat
                },
                Width = column.Width
            });
        }

        DataGridAutoSizeHelper.ScheduleApply(ReportGrid);
    }

    private IReadOnlyList<ReportColumnDefinition> GetColumnDefinitions() => _viewMode switch
    {
        SalesReportViewMode.ByCustomer =>
        [
            new("#", nameof(SalesReportRow.RowNo), 50),
            new("Customer", nameof(SalesReportRow.Customer), new DataGridLength(1, DataGridLengthUnitType.Star)),
            new("Invoices", nameof(SalesReportRow.InvoiceCount), 90),
            new("Total", nameof(SalesReportRow.Total), 110, "N2"),
            new("Paid", nameof(SalesReportRow.Paid), 110, "N2"),
            new("Balance", nameof(SalesReportRow.Balance), 110, "N2")
        ],
        SalesReportViewMode.ByProduct =>
        [
            new("#", nameof(SalesReportRow.RowNo), 50),
            new("Product", nameof(SalesReportRow.GroupLabel), new DataGridLength(1, DataGridLengthUnitType.Star)),
            new("Quantity", nameof(SalesReportRow.Quantity), 100, "N2"),
            new("Total", nameof(SalesReportRow.Total), 110, "N2"),
            new("Invoices", nameof(SalesReportRow.InvoiceNo), 120)
        ],
        SalesReportViewMode.Daily =>
        [
            new("#", nameof(SalesReportRow.RowNo), 50),
            new("Date", nameof(SalesReportRow.DateDisplay), 120),
            new("Invoices", nameof(SalesReportRow.InvoiceCount), 90),
            new("Total", nameof(SalesReportRow.Total), 110, "N2"),
            new("Paid", nameof(SalesReportRow.Paid), 110, "N2"),
            new("Balance", nameof(SalesReportRow.Balance), 110, "N2")
        ],
        _ =>
        [
            new("#", nameof(SalesReportRow.RowNo), 50),
            new("Invoice No", nameof(SalesReportRow.InvoiceNo), 140),
            new("Customer", nameof(SalesReportRow.Customer), new DataGridLength(1, DataGridLengthUnitType.Star)),
            new("Date", nameof(SalesReportRow.DateDisplay), 120),
            new("Total", nameof(SalesReportRow.Total), 110, "N2"),
            new("Paid", nameof(SalesReportRow.Paid), 110, "N2"),
            new("Balance", nameof(SalesReportRow.Balance), 110, "N2"),
            new("Status", nameof(SalesReportRow.Status), 100)
        ]
    };

    private sealed record ReportColumnDefinition(
        string Header,
        string BindingPath,
        DataGridLength Width,
        string? StringFormat = null)
    {
        public ReportColumnDefinition(string header, string bindingPath, double width, string? stringFormat = null)
            : this(header, bindingPath, new DataGridLength(width), stringFormat)
        {
        }

        public Func<SalesReportRow, string> ValueSelector => row =>
        {
            var property = typeof(SalesReportRow).GetProperty(BindingPath);
            var value = property?.GetValue(row);
            return value switch
            {
                decimal decimalValue when StringFormat == "N2" => decimalValue.ToString("N2", CultureInfo.InvariantCulture),
                null => string.Empty,
                _ => value.ToString() ?? string.Empty
            };
        };
    }
}
