using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;
using Microsoft.Win32;

namespace AsapErpClone.Wpf.Views;

public partial class TabularReportView : UserControl
{
    private TabularReportConfiguration? _configuration;
    private readonly List<ReportTableRow> _allRows = [];
    private string _viewMode = string.Empty;
    private DateRangeFilter _filter = new();
    private int _currentPage = 1;
    private int _pageSize = 25;
    private ComboBox? _datePresetCombo;
    private ComboBox? _optionOneCombo;
    private ComboBox? _optionTwoCombo;
    private ComboBox? _optionThreeCombo;
    private ComboBox? _optionFourCombo;
    private ComboBox? _optionFiveCombo;
    private DatePicker? _fromDatePicker;
    private DatePicker? _toDatePicker;
    private DatePicker? _asOfDatePicker;
    private ReportTableRow? _footerTotalsRow;

    public TabularReportView()
    {
        InitializeComponent();
        PageSizeCombo.ItemsSource = new[] { "10", "25", "50", "100" };
        PageSizeCombo.SelectedItem = "25";
    }

    public void Configure(TabularReportConfiguration configuration)
    {
        _configuration = configuration;
        _viewMode = string.IsNullOrWhiteSpace(configuration.DefaultViewMode) ? "Summary" : configuration.DefaultViewMode;
        _currentPage = 1;
        GridSearchTextBox.Text = string.Empty;
        BuildViewModeButtons();
        BuildQuickActionButtons();
        BuildFilterFields();
        LoadReport();
    }

    public void RefreshReport()
    {
        RefreshDynamicFilterItems();
        LoadReport();
    }

    private void BuildViewModeButtons()
    {
        ViewModePanel.Children.Clear();
        if (_configuration?.ViewModes is not { Count: > 0 })
        {
            ViewModePanel.Visibility = Visibility.Collapsed;
            return;
        }

        ViewModePanel.Visibility = Visibility.Visible;
        foreach (var mode in _configuration.ViewModes)
        {
            var button = new Button
            {
                Content = mode.Label,
                Width = 130,
                Margin = new Thickness(0, 0, 8, 0),
                Tag = mode.Key
            };
            button.Click += ViewModeButton_OnClick;
            ViewModePanel.Children.Add(button);
        }

        HighlightViewButtons();
    }

    private void BuildQuickActionButtons()
    {
        QuickActionPanel.Children.Clear();
        if (_configuration?.QuickActions is not { Count: > 0 })
        {
            QuickActionPanel.Visibility = Visibility.Collapsed;
            return;
        }

        QuickActionPanel.Visibility = Visibility.Visible;
        foreach (var action in _configuration.QuickActions)
        {
            var button = new Button
            {
                Content = action.Label,
                Width = 130,
                Margin = new Thickness(0, 0, 8, 0),
                Tag = action.Key
            };
            button.Click += QuickActionButton_OnClick;
            QuickActionPanel.Children.Add(button);
        }
    }

    private void BuildFilterFields()
    {
        FilterFieldsPanel.Children.Clear();
        _datePresetCombo = null;
        _optionOneCombo = null;
        _optionTwoCombo = null;
        _optionThreeCombo = null;
        _optionFourCombo = null;
        _optionFiveCombo = null;
        _fromDatePicker = null;
        _toDatePicker = null;
        _asOfDatePicker = null;

        if (_configuration is null)
        {
            return;
        }

        if (_configuration.ShowDatePreset)
        {
            AddFilterCombo("Date Range", ReportFilterHelper.DatePresets.ToList(), out _datePresetCombo);
            _datePresetCombo!.SelectedIndex = 0;
        }

        if (_configuration.ShowOptionOne)
        {
            AddFilterCombo(
                _configuration.OptionOneLabel,
                ResolveOptionItems(_configuration.OptionOneItemsProvider, _configuration.OptionOneItems),
                out _optionOneCombo);
        }

        if (_configuration.ShowOptionTwo)
        {
            AddFilterCombo(_configuration.OptionTwoLabel, _configuration.OptionTwoItems, out _optionTwoCombo);
        }

        if (_configuration.ShowOptionThree)
        {
            AddFilterCombo(
                _configuration.OptionThreeLabel,
                ResolveOptionItems(_configuration.OptionThreeItemsProvider, _configuration.OptionThreeItems),
                out _optionThreeCombo);
        }

        if (_configuration.ShowOptionFour)
        {
            AddFilterCombo(
                _configuration.OptionFourLabel,
                ResolveOptionItems(_configuration.OptionFourItemsProvider, _configuration.OptionFourItems),
                out _optionFourCombo);
        }

        if (_configuration.ShowOptionFive)
        {
            AddFilterCombo(_configuration.OptionFiveLabel, _configuration.OptionFiveItems, out _optionFiveCombo);
        }

        if (_configuration.ShowDateRange)
        {
            AddDatePicker("From Date", out _fromDatePicker);
            AddDatePicker("To Date", out _toDatePicker);
        }

        if (_configuration.ShowAsOfDate)
        {
            AddDatePicker("As of Date", out _asOfDatePicker);
            _asOfDatePicker!.SelectedDate = DateTime.Today;
        }
    }

    private void RefreshDynamicFilterItems()
    {
        if (_configuration is null)
        {
            return;
        }

        RefreshComboItems(_optionOneCombo, _configuration.OptionOneItemsProvider, _configuration.OptionOneItems);
        RefreshComboItems(_optionThreeCombo, _configuration.OptionThreeItemsProvider, _configuration.OptionThreeItems);
        RefreshComboItems(_optionFourCombo, _configuration.OptionFourItemsProvider, _configuration.OptionFourItems);
    }

    private static void RefreshComboItems(
        ComboBox? comboBox,
        Func<IReadOnlyList<string>>? provider,
        IReadOnlyList<string> fallbackItems)
    {
        if (comboBox is null || provider is null)
        {
            return;
        }

        var selected = comboBox.SelectedItem?.ToString();
        var items = provider();
        comboBox.ItemsSource = items;

        if (!string.IsNullOrWhiteSpace(selected))
        {
            var match = items.FirstOrDefault(item =>
                item.Equals(selected, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                comboBox.SelectedItem = match;
                return;
            }
        }

        comboBox.SelectedIndex = items.Count > 0 ? 0 : -1;
    }

    private static IReadOnlyList<string> ResolveOptionItems(
        Func<IReadOnlyList<string>>? provider,
        IReadOnlyList<string> fallbackItems) =>
        provider?.Invoke() ?? fallbackItems;

    private void AddFilterCombo(string label, IReadOnlyList<string> items, out ComboBox comboBox)
    {
        var panel = new StackPanel
        {
            MinWidth = 150,
            Width = 200,
            MaxWidth = 320,
            Margin = new Thickness(0, 0, 16, 8)
        };
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        comboBox = new ComboBox
        {
            MinHeight = 34,
            MinWidth = 140,
            MaxWidth = 300,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = items
        };
        if (items.Count > 0)
        {
            comboBox.SelectedIndex = 0;
        }

        panel.Children.Add(comboBox);
        FilterFieldsPanel.Children.Add(panel);
    }

    private void AddDatePicker(string label, out DatePicker datePicker)
    {
        var panel = new StackPanel { Width = 180, Margin = new Thickness(0, 0, 16, 8) };
        panel.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        datePicker = new DatePicker();
        panel.Children.Add(datePicker);
        FilterFieldsPanel.Children.Add(panel);
    }

    private void ViewModeButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string mode })
        {
            _viewMode = mode;
            HighlightViewButtons();
            LoadReport();
        }
    }

    private void QuickActionButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string mode })
        {
            _viewMode = mode;
            HighlightViewButtons();
            LoadReport();
        }
    }

    private void HighlightViewButtons()
    {
        foreach (var child in ViewModePanel.Children.OfType<Button>())
        {
            var active = string.Equals(child.Tag?.ToString(), _viewMode, StringComparison.OrdinalIgnoreCase);
            if (active)
            {
                child.Background = new SolidColorBrush(Color.FromRgb(37, 99, 235));
                child.Foreground = Brushes.White;
                child.BorderBrush = new SolidColorBrush(Color.FromRgb(29, 78, 216));
            }
            else
            {
                child.ClearValue(BackgroundProperty);
                child.ClearValue(ForegroundProperty);
                child.ClearValue(BorderBrushProperty);
            }
        }

        foreach (var child in QuickActionPanel.Children.OfType<Button>())
        {
            var active = string.Equals(child.Tag?.ToString(), _viewMode, StringComparison.OrdinalIgnoreCase);
            child.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
        }
    }

    private void ApplyFiltersButton_OnClick(object sender, RoutedEventArgs e)
    {
        _currentPage = 1;
        LoadReport();
    }

    private void ResetFiltersButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_optionOneCombo is not null)
        {
            _optionOneCombo.SelectedIndex = 0;
        }

        if (_optionTwoCombo is not null)
        {
            _optionTwoCombo.SelectedIndex = 0;
        }

        if (_optionThreeCombo is not null)
        {
            _optionThreeCombo.SelectedIndex = 0;
        }

        if (_optionFourCombo is not null)
        {
            _optionFourCombo.SelectedIndex = 0;
        }

        if (_optionFiveCombo is not null)
        {
            _optionFiveCombo.SelectedIndex = 0;
        }

        if (_datePresetCombo is not null)
        {
            _datePresetCombo.SelectedIndex = 0;
        }

        _fromDatePicker?.SetValue(DatePicker.SelectedDateProperty, null);
        _toDatePicker?.SetValue(DatePicker.SelectedDateProperty, null);
        _asOfDatePicker!.SelectedDate = DateTime.Today;
        GridSearchTextBox.Text = string.Empty;
        _currentPage = 1;
        LoadReport();
    }

    private void GridSearchTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_configuration is null)
        {
            return;
        }

        _filter.GridSearch = GridSearchTextBox.Text;
        _currentPage = 1;
        BindCurrentPage();
    }

    private void PageSizeCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PageSizeCombo.SelectedItem is string pageSizeText &&
            int.TryParse(pageSizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pageSize))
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
        var table = BuildFullTable();
        if (table.Rows.Count == 0)
        {
            MessageBox.Show(Window.GetWindow(this), "No data to export.", _configuration?.ReportTitle ?? "Report", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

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

    private void ExportTable(ReportTableResult table, bool isPdf)
    {
        var dialog = new SaveFileDialog
        {
            Title = isPdf ? "Export PDF" : "Export CSV",
            Filter = isPdf ? "PDF files (*.pdf)|*.pdf" : "CSV files (*.csv)|*.csv",
            FileName = $"{_configuration?.ReportTitle?.Replace(' ', '-') ?? "report"}-{DateTime.Now:yyyyMMdd-HHmmss}.{(isPdf ? "pdf" : "csv")}"
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            if (isPdf)
            {
                ReportTableExportService.ExportPdf(dialog.FileName, _configuration?.ReportTitle ?? "Report", table);
            }
            else
            {
                ReportTableExportService.ExportCsv(dialog.FileName, _configuration?.ReportTitle ?? "Report", table);
            }

            MessageBox.Show(Window.GetWindow(this), $"Exported to:\n{dialog.FileName}", "Export", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "Export Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PrintButton_OnClick(object sender, RoutedEventArgs e)
    {
        var table = BuildFullTable();
        if (table.Rows.Count == 0)
        {
            MessageBox.Show(Window.GetWindow(this), "No data to print.", _configuration?.ReportTitle ?? "Report", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var document = BuildPrintDocument(table);
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        document.PageHeight = dialog.PrintableAreaHeight;
        document.PageWidth = dialog.PrintableAreaWidth;
        document.PagePadding = new Thickness(48);
        document.ColumnWidth = dialog.PrintableAreaWidth;
        dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, _configuration?.ReportTitle ?? "Report");
    }

    private void ReportGrid_OnMouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ReportGrid.SelectedItem is not ReportTableRow row || _configuration?.OnRowActivate is null)
        {
            return;
        }

        _configuration.OnRowActivate(row, ReadFilter());
    }

    private void LoadReport()
    {
        if (_configuration is null)
        {
            return;
        }

        _filter = ReadFilter();
        var table = _configuration.BuildReport(_filter, _viewMode);
        ListTitleText.Text = table.ListTitle;
        ConfigureGridColumnsInstance(table.Columns);
        _allRows.Clear();
        _allRows.AddRange(table.Rows);
        _footerTotalsRow = table.FooterTotalsRow;
        ReportSummaryText.Text = table.FooterSummary;
        if (table.SummaryCards.Count > 0)
        {
            SummaryCardsPanel.Visibility = Visibility.Visible;
            SummaryCardsPanel.ItemsSource = table.SummaryCards;
        }
        else
        {
            SummaryCardsPanel.Visibility = Visibility.Collapsed;
            SummaryCardsPanel.ItemsSource = null;
        }

        BindCurrentPage();
    }

    private void ReportGrid_OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.Item is not ReportTableRow row)
        {
            return;
        }

        if (row.IsGroupHeader)
        {
            e.Row.Background = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            e.Row.FontWeight = FontWeights.Bold;
        }
        else if (row.IsFooterTotalRow)
        {
            e.Row.Background = new SolidColorBrush(Color.FromRgb(254, 243, 199));
            e.Row.FontWeight = FontWeights.Bold;
        }
    }

    private ReportTableResult BuildFullTable()
    {
        if (_configuration is null)
        {
            return new ReportTableResult();
        }

        return _configuration.BuildReport(ReadFilter(), _viewMode);
    }

    private DateRangeFilter ReadFilter()
    {
        var filter = new DateRangeFilter
        {
            DatePreset = _datePresetCombo?.SelectedItem?.ToString() ?? "Custom",
            FromDate = _fromDatePicker?.SelectedDate,
            ToDate = _toDatePicker?.SelectedDate,
            GridSearch = GridSearchTextBox.Text,
            OptionOne = _optionOneCombo?.SelectedItem?.ToString() ?? "All",
            OptionTwo = _optionTwoCombo?.SelectedItem?.ToString() ?? "All",
            OptionThree = _optionThreeCombo?.SelectedItem?.ToString() ?? "All",
            OptionFour = _optionFourCombo?.SelectedItem?.ToString() ?? "All",
            OptionFive = _optionFiveCombo?.SelectedItem?.ToString() ?? "All"
        };

        if (_configuration?.ShowAsOfDate == true)
        {
            filter.OptionThree = _asOfDatePicker?.SelectedDate?.ToString("yyyy-MM-dd") ?? string.Empty;
        }

        return ReportFilterHelper.WithResolvedDates(filter);
    }

    private void BindCurrentPage()
    {
        var search = _filter.GridSearch?.Trim() ?? string.Empty;
        var rows = string.IsNullOrWhiteSpace(search)
            ? _allRows
            : ReportDataHelper.ApplySearch(_allRows, search);

        var totalPages = Math.Max(1, (int)Math.Ceiling(rows.Count / (double)_pageSize));
        if (_currentPage > totalPages)
        {
            _currentPage = totalPages;
        }

        var pageRows = rows
            .Skip((_currentPage - 1) * _pageSize)
            .Take(_pageSize)
            .ToList();

        if (_footerTotalsRow is not null && _currentPage == totalPages)
        {
            pageRows.Add(_footerTotalsRow);
        }

        ReportGrid.ItemsSource = pageRows;

        PageInfoText.Text = $"Page {_currentPage} of {totalPages}";
        PreviousPageButton.IsEnabled = _currentPage > 1;
        NextPageButton.IsEnabled = _currentPage < totalPages;
    }

    private int GetTotalPages()
    {
        var count = string.IsNullOrWhiteSpace(_filter.GridSearch)
            ? _allRows.Count
            : ReportDataHelper.ApplySearch(_allRows, _filter.GridSearch).Count;
        return Math.Max(1, (int)Math.Ceiling(count / (double)_pageSize));
    }

    private void ConfigureGridColumnsInstance(IReadOnlyList<ReportColumnDefinition> columns)
    {
        ReportGrid.Columns.Clear();
        foreach (var column in columns)
        {
            ReportGrid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Header,
                Binding = new Binding(column.BindingPath)
                {
                    StringFormat = column.StringFormat
                },
                Width = column.IsStarWidth
                    ? new DataGridLength(1, DataGridLengthUnitType.Star)
                    : double.IsNaN(column.Width)
                        ? DataGridLength.Auto
                        : new DataGridLength(column.Width)
            });
        }

        DataGridAutoSizeHelper.ScheduleApply(ReportGrid);
    }

    private FlowDocument BuildPrintDocument(ReportTableResult table)
    {
        var document = new FlowDocument { FontFamily = new FontFamily("Segoe UI"), FontSize = 12 };
        document.Blocks.Add(new Paragraph(new Run(_configuration?.ReportTitle ?? "Report"))
        {
            FontSize = 18,
            FontWeight = FontWeights.Bold
        });
        document.Blocks.Add(new Paragraph(new Run(table.FilterSummary)) { Foreground = Brushes.DimGray });

        var grid = new Table { CellSpacing = 0 };
        foreach (var _ in table.Columns)
        {
            grid.Columns.Add(new TableColumn());
        }

        var headerGroup = new TableRowGroup();
        var headerRow = new TableRow { Background = Brushes.Black, Foreground = Brushes.White, FontWeight = FontWeights.Bold };
        foreach (var column in table.Columns)
        {
            headerRow.Cells.Add(new TableCell(new Paragraph(new Run(column.Header))) { Padding = new Thickness(6) });
        }

        headerGroup.Rows.Add(headerRow);
        grid.RowGroups.Add(headerGroup);

        var body = new TableRowGroup();
        foreach (var row in table.Rows)
        {
            var tableRow = new TableRow();
            foreach (var column in table.Columns)
            {
                tableRow.Cells.Add(new TableCell(new Paragraph(new Run(row.GetValue(column.BindingPath)))) { Padding = new Thickness(6) });
            }

            body.Rows.Add(tableRow);
        }

        grid.RowGroups.Add(body);
        document.Blocks.Add(grid);
        return document;
    }
}

public sealed class TabularReportConfiguration
{
    public string ReportTitle { get; init; } = "Report";

    public string DefaultViewMode { get; init; } = "Summary";

    public IReadOnlyList<(string Key, string Label)> ViewModes { get; init; } = [];

    public IReadOnlyList<(string Key, string Label)> QuickActions { get; init; } = [];

    public bool ShowOptionOne { get; init; }

    public string OptionOneLabel { get; init; } = "Option";

    public IReadOnlyList<string> OptionOneItems { get; init; } = [];

    public Func<IReadOnlyList<string>>? OptionOneItemsProvider { get; init; }

    public bool ShowOptionTwo { get; init; }

    public string OptionTwoLabel { get; init; } = "Option";

    public IReadOnlyList<string> OptionTwoItems { get; init; } = [];

    public bool ShowDateRange { get; init; }

    public bool ShowDatePreset { get; init; } = true;

    public bool ShowAsOfDate { get; init; }

    public bool ShowOptionThree { get; init; }

    public string OptionThreeLabel { get; init; } = "Option";

    public IReadOnlyList<string> OptionThreeItems { get; init; } = [];

    public Func<IReadOnlyList<string>>? OptionThreeItemsProvider { get; init; }

    public bool ShowOptionFour { get; init; }

    public string OptionFourLabel { get; init; } = "Option";

    public IReadOnlyList<string> OptionFourItems { get; init; } = [];

    public Func<IReadOnlyList<string>>? OptionFourItemsProvider { get; init; }

    public bool ShowOptionFive { get; init; }

    public string OptionFiveLabel { get; init; } = "Option";

    public IReadOnlyList<string> OptionFiveItems { get; init; } = [];

    public Func<DateRangeFilter, string, ReportTableResult> BuildReport { get; init; } =
        (_, _) => new ReportTableResult();

    public Action<ReportTableRow, DateRangeFilter>? OnRowActivate { get; init; }
}
