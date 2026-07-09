using System.Windows;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class LedgerWindow : Window
{
    public LedgerWindow(string partyLabel, string partyName, IReadOnlyList<ReportTableRow> rows, IReadOnlyList<ReportColumnDefinition> columns)
    {
        InitializeComponent();
        Title = $"{partyLabel} Ledger - {partyName}";
        TitleText.Text = $"{partyLabel}: {partyName}";

        LedgerGrid.Columns.Clear();
        foreach (var column in columns.Where(column => !column.Header.Equals("Action", StringComparison.OrdinalIgnoreCase)))
        {
            LedgerGrid.Columns.Add(new System.Windows.Controls.DataGridTextColumn
            {
                Header = column.Header,
                Binding = new System.Windows.Data.Binding(column.BindingPath)
                {
                    StringFormat = column.StringFormat
                },
                Width = column.IsStarWidth
                    ? new System.Windows.Controls.DataGridLength(1, System.Windows.Controls.DataGridLengthUnitType.Star)
                    : new System.Windows.Controls.DataGridLength(column.Width)
            });
        }

        LedgerGrid.ItemsSource = rows;
        DataGridAutoSizeHelper.ScheduleApply(LedgerGrid);
    }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e) => Close();
}
