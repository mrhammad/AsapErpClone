using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public static class LedgerExportService
{
    public static ReportTableResult ToReportTable(ContactLedgerResult ledger)
    {
        var columns = new[]
        {
            new ReportColumnDefinition { Header = "DATE & TIME", BindingPath = nameof(ReportTableRow.Col1), Width = 190 },
            new ReportColumnDefinition { Header = "TYPE", BindingPath = nameof(ReportTableRow.Col2), Width = 120 },
            new ReportColumnDefinition { Header = "REFERENCE", BindingPath = nameof(ReportTableRow.Col3), IsStarWidth = true },
            new ReportColumnDefinition { Header = "DEBIT (DR)", BindingPath = nameof(ReportTableRow.Col4), Width = 110 },
            new ReportColumnDefinition { Header = "CREDIT (CR)", BindingPath = nameof(ReportTableRow.Col5), Width = 110 },
            new ReportColumnDefinition { Header = "BALANCE", BindingPath = nameof(ReportTableRow.Col6), Width = 120 }
        };

        var rows = ledger.Lines.Select((line, index) => new ReportTableRow
        {
            RowNo = index + 1,
            Col1 = line.DateTimeDisplay,
            Col2 = line.Type,
            Col3 = line.Reference,
            Col4 = line.DebitDisplay,
            Col5 = line.CreditDisplay,
            Col6 = line.BalanceDisplay,
            IsFooterTotalRow = line.IsClosingRow
        }).ToList();

        return new ReportTableResult
        {
            ListTitle = $"Ledger — {ledger.ContactName}",
            FilterSummary = $"{ledger.ContactType} · Closing {ledger.ClosingDisplay}",
            Columns = columns,
            Rows = rows
        };
    }

    public static ReportTableResult ToReportTable(StockMovementLedgerResult ledger)
    {
        var columns = new[]
        {
            new ReportColumnDefinition { Header = "DATE & TIME", BindingPath = nameof(ReportTableRow.Col1), Width = 190 },
            new ReportColumnDefinition { Header = "TYPE", BindingPath = nameof(ReportTableRow.Col2), Width = 140 },
            new ReportColumnDefinition { Header = "REFERENCE", BindingPath = nameof(ReportTableRow.Col3), Width = 130 },
            new ReportColumnDefinition { Header = "PARTY / NOTES", BindingPath = nameof(ReportTableRow.Col4), IsStarWidth = true },
            new ReportColumnDefinition { Header = "QTY IN", BindingPath = nameof(ReportTableRow.Col5), Width = 80 },
            new ReportColumnDefinition { Header = "QTY OUT", BindingPath = nameof(ReportTableRow.Col6), Width = 80 },
            new ReportColumnDefinition { Header = "BALANCE", BindingPath = nameof(ReportTableRow.Col7), Width = 80 },
            new ReportColumnDefinition { Header = "CREATED BY", BindingPath = nameof(ReportTableRow.Col8), Width = 100 }
        };

        var rows = ledger.Lines.Select((line, index) => new ReportTableRow
        {
            RowNo = index + 1,
            Col1 = line.DateDisplay,
            Col2 = line.Type,
            Col3 = line.Reference,
            Col4 = line.PartyNotes,
            Col5 = line.QtyInDisplay,
            Col6 = line.QtyOutDisplay,
            Col7 = line.BalanceDisplay,
            Col8 = line.CreatedByDisplay,
            IsFooterTotalRow = line.IsClosingRow,
            IsGroupHeader = line.IsOpeningRow
        }).ToList();

        var filterSummary =
            $"{ledger.Sku} · {ledger.LocationLabel} · {ledger.FromDate:dd MMM, yyyy} – {ledger.ToDate:dd MMM, yyyy} · Stock: {ledger.CurrentStock:0.##}";

        return new ReportTableResult
        {
            ListTitle = $"Stock Movement Ledger — {ledger.ProductName}",
            FilterSummary = filterSummary,
            Columns = columns,
            Rows = rows,
            SummaryCards = ledger.TypeSummaries
                .Where(summary => summary.TransactionCount > 0)
                .Select(summary => new ReportSummaryCard
                {
                    Label = summary.Label,
                    Value = $"{summary.NetDisplay} ({summary.TransactionCount} txn)"
                })
                .ToList()
        };
    }

    public static void Export(ReportTableResult table, string title, bool isPdf)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = isPdf ? "Export PDF" : "Export CSV",
            Filter = isPdf ? "PDF files (*.pdf)|*.pdf" : "CSV files (*.csv)|*.csv",
            FileName = BuildDefaultFileName(title, isPdf)
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (isPdf)
        {
            ReportTableExportService.ExportPdf(dialog.FileName, title, table);
        }
        else
        {
            ReportTableExportService.ExportCsv(dialog.FileName, title, table);
        }

        MessageBox.Show(
            $"Exported to:\n{dialog.FileName}",
            "Export",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    public static void Print(ReportTableResult table, string title, Window owner)
    {
        var document = BuildPrintDocument(table, title);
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
        dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, title);
    }

    public static FlowDocument BuildPrintDocument(ReportTableResult table, string title)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 11
        };

        document.Blocks.Add(new Paragraph(new Run(title))
        {
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 4)
        });

        if (!string.IsNullOrWhiteSpace(table.FilterSummary))
        {
            document.Blocks.Add(new Paragraph(new Run(table.FilterSummary))
            {
                Foreground = Brushes.DimGray,
                Margin = new Thickness(0, 0, 0, 8)
            });
        }

        document.Blocks.Add(new Paragraph(new Run($"Generated: {DateTime.Now:dd-MMM-yyyy hh:mm tt}"))
        {
            FontSize = 10,
            Foreground = Brushes.Gray,
            Margin = new Thickness(0, 0, 0, 12)
        });

        if (table.SummaryCards.Count > 0)
        {
            var summaryText = string.Join("   |   ",
                table.SummaryCards.Select(card => $"{card.Label}: {card.Value}"));
            document.Blocks.Add(new Paragraph(new Run(summaryText))
            {
                FontSize = 10,
                Margin = new Thickness(0, 0, 0, 12)
            });
        }

        var grid = new Table { CellSpacing = 0, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0.5) };
        foreach (var _ in table.Columns)
        {
            grid.Columns.Add(new TableColumn());
        }

        var headerGroup = new TableRowGroup();
        var headerRow = new TableRow
        {
            Background = new SolidColorBrush(Color.FromRgb(30, 58, 138)),
            Foreground = Brushes.White,
            FontWeight = FontWeights.Bold
        };

        foreach (var column in table.Columns)
        {
            headerRow.Cells.Add(new TableCell(new Paragraph(new Run(column.Header)))
            {
                Padding = new Thickness(6, 4, 6, 4)
            });
        }

        headerGroup.Rows.Add(headerRow);
        grid.RowGroups.Add(headerGroup);

        var body = new TableRowGroup();
        foreach (var row in table.Rows)
        {
            var tableRow = new TableRow();
            if (row.IsGroupHeader)
            {
                tableRow.Background = new SolidColorBrush(Color.FromRgb(30, 41, 59));
                tableRow.Foreground = Brushes.White;
                tableRow.FontWeight = FontWeights.Bold;
            }
            else if (row.IsFooterTotalRow)
            {
                tableRow.Background = new SolidColorBrush(Color.FromRgb(254, 243, 199));
                tableRow.FontWeight = FontWeights.Bold;
            }

            foreach (var column in table.Columns)
            {
                tableRow.Cells.Add(new TableCell(new Paragraph(new Run(row.GetValue(column.BindingPath))))
                {
                    Padding = new Thickness(6, 4, 6, 4)
                });
            }

            body.Rows.Add(tableRow);
        }

        grid.RowGroups.Add(body);
        document.Blocks.Add(grid);
        return document;
    }

    private static string BuildDefaultFileName(string title, bool isPdf)
    {
        var safe = string.Join("_", title.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries))
            .Replace(' ', '_');
        if (safe.Length > 60)
        {
            safe = safe[..60];
        }

        var extension = isPdf ? "pdf" : "csv";
        return $"{safe}_{DateTime.Now:yyyyMMdd_HHmmss}.{extension}";
    }
}
