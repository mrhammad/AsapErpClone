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

public partial class FinancialReportsView : UserControl
{
    private FinancialReportService? _service;
    private string _activeReport = string.Empty;
    private DatePicker? _fromDatePicker;
    private DatePicker? _toDatePicker;
    private DatePicker? _asOfDatePicker;
    private StackPanel? _contentHost;
    private Action? _reloadContent;

    public FinancialReportsView()
    {
        InitializeComponent();
    }

    public void Initialize(FinancialReportService service) => _service = service;

    public void ShowHub()
    {
        HubPanel.Visibility = Visibility.Visible;
        DetailPanel.Visibility = Visibility.Collapsed;
        _activeReport = string.Empty;
    }

    private void BackToHub_OnClick(object sender, RoutedEventArgs e) => ShowHub();

    private void OpenProfitLoss_OnClick(object sender, RoutedEventArgs e) =>
        ShowDetail("ProfitLoss", "Profit & Loss Statement");

    private void OpenCashFlow_OnClick(object sender, RoutedEventArgs e) =>
        ShowDetail("CashFlow", "Cash Flow Statement");

    private void OpenExpense_OnClick(object sender, RoutedEventArgs e) =>
        ShowDetail("Expense", "Expense Summary");

    private void OpenTrialBalance_OnClick(object sender, RoutedEventArgs e) =>
        ShowDetail("TrialBalance", "Trial Balance");

    private void ShowDetail(string key, string title)
    {
        _activeReport = key;
        HubPanel.Visibility = Visibility.Collapsed;
        DetailPanel.Visibility = Visibility.Visible;
        DetailTitleText.Text = title;
        DetailContentPanel.Children.Clear();

        var filterBar = CreateFilterBar(key);
        DetailContentPanel.Children.Add(filterBar);

        _contentHost = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        DetailContentPanel.Children.Add(_contentHost);

        _reloadContent = () =>
        {
            _contentHost?.Children.Clear();
            BuildContentForReport(key, ReadFilter(), _contentHost!);
        };

        filterBar.Tag = _reloadContent;
        _reloadContent();
    }

    private Border CreateFilterBar(string reportKey)
    {
        var panel = new WrapPanel();
        _fromDatePicker = null;
        _toDatePicker = null;
        _asOfDatePicker = null;

        if (!reportKey.Equals("TrialBalance", StringComparison.OrdinalIgnoreCase))
        {
            panel.Children.Add(CreateDateField("From Date", out _fromDatePicker));
            panel.Children.Add(CreateDateField("To Date", out _toDatePicker));
            _fromDatePicker!.SelectedDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            _toDatePicker!.SelectedDate = DateTime.Today;
        }
        else
        {
            panel.Children.Add(CreateDateField("As of Date", out _asOfDatePicker));
            _asOfDatePicker!.SelectedDate = DateTime.Today;
        }

        var applyButton = new Button
        {
            Content = "Apply",
            Width = 100,
            Margin = new Thickness(8, 24, 8, 0),
            Style = (Style)FindResource("PrimaryActionButtonStyle")
        };
        applyButton.Click += (_, _) => _reloadContent?.Invoke();
        panel.Children.Add(applyButton);

        var exportButton = new Button { Content = "Export", Width = 100, Margin = new Thickness(0, 24, 8, 0) };
        exportButton.Click += (_, _) => ExportActiveReport();
        panel.Children.Add(exportButton);

        var printButton = new Button { Content = "Print", Width = 100, Margin = new Thickness(0, 24, 0, 0) };
        printButton.Click += (_, _) => PrintActiveReport();
        panel.Children.Add(printButton);

        return new Border
        {
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            Child = panel
        };
    }

    private static FrameworkElement CreateDateField(string label, out DatePicker picker)
    {
        var stack = new StackPanel { Width = 180, Margin = new Thickness(0, 0, 16, 0) };
        stack.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        picker = new DatePicker();
        stack.Children.Add(picker);
        return stack;
    }

    private DateRangeFilter ReadFilter() => new()
    {
        FromDate = _fromDatePicker?.SelectedDate,
        ToDate = _toDatePicker?.SelectedDate,
        OptionThree = _asOfDatePicker?.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ?? DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
    };

    private void BuildContentForReport(string key, DateRangeFilter filter, StackPanel host)
    {
        if (_service is null)
        {
            return;
        }

        switch (key)
        {
            case "ProfitLoss":
                BuildProfitLossPanel(_service.BuildProfitAndLoss(filter), host);
                break;
            case "CashFlow":
                BuildCashFlowPanel(_service.BuildCashFlow(filter), host);
                break;
            case "Expense":
                BuildExpensePanel(_service.BuildExpenseSummary(filter), host);
                break;
            case "TrialBalance":
                BuildTrialBalancePanel(_service.BuildTrialBalanceTable(ParseAsOfDate(filter)), host);
                break;
        }
    }

    private static DateTime ParseAsOfDate(DateRangeFilter filter) =>
        DateTime.TryParse(filter.OptionThree, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
            ? date
            : DateTime.Today;

    private static void BuildProfitLossPanel(ProfitLossReport report, StackPanel host)
    {
        host.Children.Add(CreateSection("Revenue", [
            ("Gross Sales", report.GrossSales),
            ("Less: Sales Discount", -report.SalesDiscount),
            ("Net Sales", report.NetSales)
        ], "#166534"));

        host.Children.Add(CreateSection("Cost of Goods Sold", [
            ("Purchases", report.Purchases),
            ("Less: Purchase Discount", -report.PurchaseDiscount),
            ("Net Purchases (COGS)", report.NetPurchases)
        ], "#B91C1C"));

        host.Children.Add(CreateSummaryCard("Gross Profit", report.GrossProfit, $"Margin: {report.GrossMarginPercent:0.#}%", "#7C3AED"));
        host.Children.Add(CreateSummaryCard("Total Expenses", report.TotalExpenses, report.TotalExpenses <= 0 ? "No expenses" : string.Empty, "#EA580C"));
        host.Children.Add(CreateSummaryCard("Net Profit / Loss", report.NetProfit, string.Empty, report.NetProfit >= 0 ? "#166534" : "#B91C1C"));
    }

    private static void BuildCashFlowPanel(CashFlowReport report, StackPanel host)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition());

        AddCashCard(row, 0, "Cash Inflows", "#166534", [
            ("Sales Collections", report.SalesCollections),
            ("Total Inflows", report.TotalInflows)
        ]);
        AddCashCard(row, 1, "Cash Outflows", "#B91C1C", [
            ("Purchase Payments", report.PurchasePayments),
            ("Expense Payments", report.ExpensePayments),
            ("Total Outflows", report.TotalOutflows)
        ]);
        AddCashCard(row, 2, "Net Cash Flow", "#2563EB", [("Net Cash Flow", report.NetCashFlow)]);
        host.Children.Add(row);

        host.Children.Add(new TextBlock { Text = "Payment Account Balances", FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
        host.Children.Add(CreateDataGrid([
            new ReportColumnDefinition { Header = "Account Name", BindingPath = nameof(ReportTableRow.Col2), IsStarWidth = true },
            new ReportColumnDefinition { Header = "Type", BindingPath = nameof(ReportTableRow.Col3), Width = 120 },
            new ReportColumnDefinition { Header = "Opening Balance", BindingPath = nameof(ReportTableRow.Col4), Width = 130 },
            new ReportColumnDefinition { Header = "Current Balance", BindingPath = nameof(ReportTableRow.Col5), Width = 130 }
        ], report.PaymentAccounts.Select(account => new ReportTableRow
        {
            Col2 = account.AccountName,
            Col3 = account.AccountType,
            Col4 = ReportDataHelper.FormatAmount(account.OpeningBalance),
            Col5 = ReportDataHelper.FormatAmount(account.CurrentBalance)
        }).ToList()));
    }

    private static void BuildExpensePanel(ExpenseSummaryReport report, StackPanel host)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        var left = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        left.Children.Add(new TextBlock { Text = $"Expenses by Category (Total: {ReportDataHelper.FormatAmount(report.TotalExpenses)})", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
        left.Children.Add(CreateDataGrid([
            new() { Header = "Category", BindingPath = nameof(ReportTableRow.Col2), IsStarWidth = true },
            new() { Header = "Count", BindingPath = nameof(ReportTableRow.Col3), Width = 70 },
            new() { Header = "Amount", BindingPath = nameof(ReportTableRow.Col4), Width = 110 },
            new() { Header = "%", BindingPath = nameof(ReportTableRow.Col5), Width = 70 }
        ], report.ByCategory.Select((row, index) => new ReportTableRow
        {
            RowNo = index + 1,
            Col2 = row.Category,
            Col3 = row.Count.ToString(CultureInfo.InvariantCulture),
            Col4 = ReportDataHelper.FormatAmount(row.Amount),
            Col5 = $"{row.Percent:0.#}%"
        }).ToList()));

        var right = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
        right.Children.Add(new TextBlock { Text = "Daily Expenses", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
        right.Children.Add(CreateDataGrid([
            new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col2), Width = 120 },
            new() { Header = "Count", BindingPath = nameof(ReportTableRow.Col3), Width = 70 },
            new() { Header = "Amount", BindingPath = nameof(ReportTableRow.Col4), Width = 110 }
        ], report.ByDay.Select((row, index) => new ReportTableRow
        {
            RowNo = index + 1,
            Col2 = row.DateDisplay,
            Col3 = row.Count.ToString(CultureInfo.InvariantCulture),
            Col4 = ReportDataHelper.FormatAmount(row.Amount)
        }).ToList()));

        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        host.Children.Add(grid);
    }

    private static void BuildTrialBalancePanel(ReportTableResult table, StackPanel host)
    {
        host.Children.Add(new TextBlock
        {
            Text = table.FilterSummary,
            FontWeight = FontWeights.Bold,
            Foreground = table.FilterSummary.Contains("NOT BALANCED", StringComparison.OrdinalIgnoreCase)
                ? Brushes.Firebrick
                : Brushes.ForestGreen,
            Margin = new Thickness(0, 0, 0, 8)
        });
        host.Children.Add(CreateDataGrid(table.Columns, table.Rows.ToList()));
        host.Children.Add(new TextBlock { Text = table.FooterSummary, Margin = new Thickness(0, 8, 0, 0), Foreground = Brushes.Gray });
    }

    private static Border CreateSection(string title, (string Label, decimal Amount)[] lines, string accent)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent)!),
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 0, 4)
        });

        foreach (var line in lines)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new TextBlock { Text = line.Label });
            var amountText = new TextBlock { Text = ReportDataHelper.FormatAmount(Math.Abs(line.Amount)) };
            DockPanel.SetDock(amountText, Dock.Right);
            row.Children.Add(amountText);
            stack.Children.Add(row);
        }

        return new Border
        {
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 8),
            Child = stack
        };
    }

    private static Border CreateSummaryCard(string title, decimal amount, string subtitle, string accent)
    {
        var inner = new StackPanel();
        inner.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent)!),
            Margin = new Thickness(0, 0, 0, 8)
        });

        var body = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        body.Children.Add(new TextBlock
        {
            Text = ReportDataHelper.FormatAmount(amount),
            FontSize = 28,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = amount >= 0 ? Brushes.ForestGreen : Brushes.Firebrick
        });

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            body.Children.Add(new TextBlock { Text = subtitle, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brushes.Gray });
        }

        inner.Children.Add(body);

        return new Border
        {
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accent)!),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 0, 8),
            Child = inner
        };
    }

    private static void AddCashCard(Grid grid, int column, string title, string color, (string Label, decimal Amount)[] lines)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)!),
            Padding = new Thickness(8),
            Margin = new Thickness(4)
        });

        foreach (var line in lines)
        {
            var row = new DockPanel { Margin = new Thickness(8, 2, 8, 2) };
            row.Children.Add(new TextBlock { Text = line.Label });
            var amountText = new TextBlock
            {
                Text = ReportDataHelper.FormatAmount(line.Amount),
                FontWeight = line.Label.StartsWith("Total", StringComparison.OrdinalIgnoreCase) ? FontWeights.Bold : FontWeights.Normal
            };
            DockPanel.SetDock(amountText, Dock.Right);
            row.Children.Add(amountText);
            stack.Children.Add(row);
        }

        var border = new Border
        {
            Margin = new Thickness(4),
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = stack
        };
        Grid.SetColumn(border, column);
        grid.Children.Add(border);
    }

    private static DataGrid CreateDataGrid(IReadOnlyList<ReportColumnDefinition> columns, IReadOnlyList<ReportTableRow> rows)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            IsReadOnly = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            MinHeight = 120,
            Margin = new Thickness(0, 0, 0, 8)
        };

        foreach (var column in columns)
        {
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Header,
                Binding = new System.Windows.Data.Binding(column.BindingPath) { StringFormat = column.StringFormat },
                Width = column.IsStarWidth ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(column.Width)
            });
        }

        grid.ItemsSource = rows;
        DataGridAutoSizeHelper.Apply(grid);
        return grid;
    }

    private void ExportActiveReport()
    {
        if (_service is null)
        {
            return;
        }

        var filter = ReadFilter();
        ReportTableResult? table = _activeReport switch
        {
            "TrialBalance" => _service.BuildTrialBalanceTable(ParseAsOfDate(filter)),
            "Expense" => _service.BuildExpenseCategoryTable(filter),
            _ => null
        };

        if (table is null)
        {
            MessageBox.Show(Window.GetWindow(this), "Use Print for Profit & Loss and Cash Flow. CSV/PDF export is available for Expense Summary and Trial Balance.", "Export", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var menu = new ContextMenu();
        var csv = new MenuItem { Header = "Export as CSV" };
        csv.Click += (_, _) => SaveExport(table, false);
        var pdf = new MenuItem { Header = "Export as PDF" };
        pdf.Click += (_, _) => SaveExport(table, true);
        menu.Items.Add(csv);
        menu.Items.Add(pdf);
        menu.IsOpen = true;
    }

    private void SaveExport(ReportTableResult table, bool pdf)
    {
        var dialog = new SaveFileDialog
        {
            Filter = pdf ? "PDF (*.pdf)|*.pdf" : "CSV (*.csv)|*.csv",
            FileName = $"{DetailTitleText.Text.Replace(' ', '-')}-{DateTime.Now:yyyyMMdd-HHmmss}.{(pdf ? "pdf" : "csv")}"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        if (pdf)
        {
            ReportTableExportService.ExportPdf(dialog.FileName, DetailTitleText.Text, table);
        }
        else
        {
            ReportTableExportService.ExportCsv(dialog.FileName, DetailTitleText.Text, table);
        }
    }

    private void PrintActiveReport()
    {
        var document = new FlowDocument { FontFamily = new FontFamily("Segoe UI"), FontSize = 12 };
        document.Blocks.Add(new Paragraph(new Run(DetailTitleText.Text)) { FontSize = 18, FontWeight = FontWeights.Bold });
        document.Blocks.Add(new Paragraph(new Run(ReadFilter().FromDate?.ToString("dd-MMM-yyyy") ?? "Any") { FontWeight = FontWeights.Bold }));

        var dialog = new PrintDialog();
        if (dialog.ShowDialog() == true)
        {
            document.PageHeight = dialog.PrintableAreaHeight;
            document.PageWidth = dialog.PrintableAreaWidth;
            document.ColumnWidth = dialog.PrintableAreaWidth;
            dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, DetailTitleText.Text);
        }
    }
}
