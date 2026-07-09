using System.Data;
using System.Globalization;
using System.Printing;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AsapErpClone.Wpf.Models;
using Microsoft.Win32;

namespace AsapErpClone.Wpf.Services;

public static class StockAdjustmentPrintService
{
    public static ReportTableResult BuildDetailTable(
        IDictionary<string, string?> headerValues,
        IReadOnlyList<StockAdjustmentLine> lines)
    {
        var adjustmentNo = Read(headerValues, "adjustmentNo");
        var summary =
            $"Adjustment No: {adjustmentNo}    Location: {Read(headerValues, "location")}    Type: {Read(headerValues, "adjustmentType")}    Date: {Read(headerValues, "adjustmentDate")}" +
            $"{Environment.NewLine}Reference: {Read(headerValues, "referenceNo")}    Status: {Read(headerValues, "status")}    Posting: {Read(headerValues, "postingStatus")}" +
            $"{Environment.NewLine}Reason: {Read(headerValues, "reason")}";

        var columns = new List<ReportColumnDefinition>
        {
            new() { Header = "#", BindingPath = nameof(ReportTableRow.Col1), Width = 40 },
            new() { Header = "Product", BindingPath = nameof(ReportTableRow.Col2), Width = 180 },
            new() { Header = "SKU", BindingPath = nameof(ReportTableRow.Col3), Width = 100 },
            new() { Header = "Current Qty", BindingPath = nameof(ReportTableRow.Col4), Width = 90 },
            new() { Header = "Adjusted Qty", BindingPath = nameof(ReportTableRow.Col5), Width = 90 },
            new() { Header = "Difference", BindingPath = nameof(ReportTableRow.Col6), Width = 90 },
            new() { Header = "Notes", BindingPath = nameof(ReportTableRow.Col7), Width = 160 }
        };

        var rows = lines
            .OrderBy(line => line.LineNo)
            .Select((line, index) => new ReportTableRow
            {
                RowNo = index + 1,
                Col1 = line.LineNo.ToString(CultureInfo.InvariantCulture),
                Col2 = line.ProductName,
                Col3 = line.Sku,
                Col4 = line.CurrentQuantity.ToString("0.##", CultureInfo.InvariantCulture),
                Col5 = line.AdjustedQuantity.ToString("0.##", CultureInfo.InvariantCulture),
                Col6 = line.Difference.ToString("+0.##;-0.##;0", CultureInfo.InvariantCulture),
                Col7 = line.Notes
            })
            .ToList();

        return new ReportTableResult
        {
            ListTitle = $"Stock Adjustment — {adjustmentNo}",
            FilterSummary = summary,
            Columns = columns,
            Rows = rows,
            FooterSummary = $"{lines.Count} item(s), Total difference {lines.Sum(line => line.Difference):+0.##;-0.##;0}"
        };
    }

    public static ReportTableResult BuildListTable(ModuleSchema schema, DataView view)
    {
        var fields = schema.Fields.Where(field => view.Table.Columns.Contains(field.Key)).ToList();
        var columns = fields
            .Select((field, index) => new ReportColumnDefinition
            {
                Header = field.Label,
                BindingPath = $"Col{index + 1}"
            })
            .ToList();

        var rows = new List<ReportTableRow>();
        var rowNo = 1;
        foreach (DataRowView rowView in view)
        {
            var row = new ReportTableRow { RowNo = rowNo++ };
            for (var index = 0; index < fields.Count; index++)
            {
                var fieldKey = fields[index].Key;
                SetColumn(row, index + 1, rowView.Row[fieldKey]?.ToString()?.Trim() ?? string.Empty);
            }

            rows.Add(row);
        }

        return new ReportTableResult
        {
            ListTitle = schema.Title,
            FilterSummary = $"{rows.Count} record(s)",
            Columns = columns,
            Rows = rows
        };
    }

    public static void Print(Window owner, ReportTableResult table)
    {
        if (table.Rows.Count == 0)
        {
            MessageBox.Show(owner, "No data to print.", "Print", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var document = BuildFlowDocument(table);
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
        dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, table.ListTitle);
    }

    public static void ExportPdf(Window owner, ReportTableResult table, string defaultFileName)
    {
        if (table.Rows.Count == 0)
        {
            MessageBox.Show(owner, "No data to export.", "Save PDF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Save PDF",
            Filter = "PDF files (*.pdf)|*.pdf",
            FileName = defaultFileName
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        ReportTableExportService.ExportPdf(dialog.FileName, table.ListTitle, table);
        MessageBox.Show(owner, "PDF saved successfully.", "Save PDF", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    public static void ExportExcel(Window owner, ReportTableResult table, string defaultFileName)
    {
        if (table.Rows.Count == 0)
        {
            MessageBox.Show(owner, "No data to export.", "Export Excel", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export Excel",
            Filter = "Excel CSV (*.csv)|*.csv|All files (*.*)|*.*",
            FileName = defaultFileName
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        ReportTableExportService.ExportCsv(dialog.FileName, table.ListTitle, table);
        MessageBox.Show(owner, "Excel file saved successfully.", "Export Excel", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static FlowDocument BuildFlowDocument(ReportTableResult table)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12
        };

        document.Blocks.Add(new Paragraph(new Run(table.ListTitle))
        {
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8)
        });

        if (!string.IsNullOrWhiteSpace(table.FilterSummary))
        {
            document.Blocks.Add(new Paragraph(new Run(table.FilterSummary))
            {
                Foreground = Brushes.DimGray,
                Margin = new Thickness(0, 0, 0, 12)
            });
        }

        var grid = new Table { CellSpacing = 0 };
        foreach (var _ in table.Columns)
        {
            grid.Columns.Add(new TableColumn());
        }

        var headerGroup = new TableRowGroup();
        var headerRow = new TableRow
        {
            Background = Brushes.Black,
            Foreground = Brushes.White,
            FontWeight = FontWeights.Bold
        };
        foreach (var column in table.Columns)
        {
            headerRow.Cells.Add(new TableCell(new Paragraph(new Run(column.Header))) { Padding = new Thickness(6) });
        }

        headerGroup.Rows.Add(headerRow);
        grid.RowGroups.Add(headerGroup);

        var bodyGroup = new TableRowGroup();
        foreach (var row in table.Rows)
        {
            var tableRow = new TableRow();
            foreach (var column in table.Columns)
            {
                tableRow.Cells.Add(new TableCell(new Paragraph(new Run(row.GetValue(column.BindingPath))))
                {
                    Padding = new Thickness(6)
                });
            }

            bodyGroup.Rows.Add(tableRow);
        }

        grid.RowGroups.Add(bodyGroup);
        document.Blocks.Add(grid);

        if (!string.IsNullOrWhiteSpace(table.FooterSummary))
        {
            document.Blocks.Add(new Paragraph(new Run(table.FooterSummary))
            {
                Margin = new Thickness(0, 12, 0, 0),
                FontWeight = FontWeights.SemiBold
            });
        }

        return document;
    }

    private static void SetColumn(ReportTableRow row, int columnIndex, string value)
    {
        switch (columnIndex)
        {
            case 1: row.Col1 = value; break;
            case 2: row.Col2 = value; break;
            case 3: row.Col3 = value; break;
            case 4: row.Col4 = value; break;
            case 5: row.Col5 = value; break;
            case 6: row.Col6 = value; break;
            case 7: row.Col7 = value; break;
            case 8: row.Col8 = value; break;
            case 9: row.Col9 = value; break;
            case 10: row.Col10 = value; break;
            case 11: row.Col11 = value; break;
            case 12: row.Col12 = value; break;
            case 13: row.Col13 = value; break;
            case 14: row.Col14 = value; break;
            case 15: row.Col15 = value; break;
            case 16: row.Col16 = value; break;
        }
    }

    private static string Read(IDictionary<string, string?> values, string key) =>
        values.TryGetValue(key, out var value) ? value?.Trim() ?? string.Empty : string.Empty;
}
