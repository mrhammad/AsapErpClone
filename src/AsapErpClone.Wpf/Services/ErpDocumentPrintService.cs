using System.Globalization;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AsapErpClone.Wpf.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AsapErpClone.Wpf.Services;

public static class ErpDocumentPrintService
{
    private static readonly string[] LineHeaders =
    [
        "#",
        "Product",
        "SKU",
        "Unit",
        "Qty",
        "Rate",
        "GST %",
        "Total"
    ];

    static ErpDocumentPrintService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static void Print(Window owner, ErpDocumentPrintModel model)
    {
        if (model.Lines.Count == 0)
        {
            MessageBox.Show(owner, "Add at least one line item before printing.", "Print", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var document = model.UsesStructuredInvoiceLayout
            ? SalesInvoicePrintBuilder.BuildFlowDocument(model)
            : BuildFlowDocument(model);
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
        dialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, BuildTitle(model));
    }

    public static void ExportPdf(Window owner, ErpDocumentPrintModel model)
    {
        if (model.Lines.Count == 0)
        {
            MessageBox.Show(owner, "Add at least one line item before exporting to PDF.", "Save PDF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save PDF",
            Filter = "PDF files (*.pdf)|*.pdf",
            FileName = BuildDefaultFileName(model)
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        ExportPdf(dialog.FileName, model);
        MessageBox.Show(
            owner,
            $"PDF saved to:\n{dialog.FileName}",
            "Save PDF",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    public static void ExportPdf(string filePath, ErpDocumentPrintModel model)
    {
        if (model.UsesStructuredInvoiceLayout)
        {
            SalesInvoicePrintBuilder.GeneratePdf(filePath, model);
            return;
        }

        var title = BuildTitle(model);
        var generatedAt = DateTime.Now.ToString("dd-MMM-yyyy hh:mm tt", CultureInfo.InvariantCulture);

        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(24);
                page.DefaultTextStyle(text => text.FontSize(9));

                page.Header().Column(column =>
                {
                    column.Item().Text("ASAP ERP").FontSize(10).SemiBold().FontColor(QuestPDF.Helpers.Colors.Grey.Darken2);
                    column.Item().Text(title).FontSize(16).Bold();
                    column.Item().PaddingTop(4).Row(row =>
                    {
                        row.RelativeItem().Text($"{model.PartyLabel}: {Display(model.PartyName)}").SemiBold();
                        row.ConstantItem(220).AlignRight().Text($"Generated: {generatedAt}").FontSize(8).Italic();
                    });

                    if (model.HeaderFields.Count > 0)
                    {
                        column.Item().PaddingTop(6).Grid(grid =>
                        {
                            grid.Columns(4);
                            grid.Spacing(8);
                            foreach (var field in model.HeaderFields)
                            {
                                grid.Item().Text(text =>
                                {
                                    text.Span($"{field.Label}: ").SemiBold();
                                    text.Span(Display(field.Value));
                                });
                            }
                        });
                    }
                });

                page.Content().PaddingTop(10).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        columns.ConstantColumn(24);
                        columns.RelativeColumn(2.2f);
                        columns.RelativeColumn(1.1f);
                        columns.ConstantColumn(42);
                        columns.ConstantColumn(48);
                        columns.ConstantColumn(58);
                        columns.ConstantColumn(42);
                        columns.ConstantColumn(68);
                    });

                    table.Header(header =>
                    {
                        foreach (var headerText in LineHeaders)
                        {
                            header.Cell()
                                .Background(QuestPDF.Helpers.Colors.Grey.Darken3)
                                .Padding(4)
                                .Text(headerText)
                                .FontColor(QuestPDF.Helpers.Colors.White)
                                .SemiBold();
                        }
                    });

                    foreach (var line in model.Lines.OrderBy(item => item.LineNo))
                    {
                        var lineTotal = line.Quantity * line.UnitPrice;
                        AddLineCell(table, line.LineNo.ToString(CultureInfo.InvariantCulture));
                        AddLineCell(table, Display(line.ProductName));
                        AddLineCell(table, Display(line.Sku));
                        AddLineCell(table, Display(line.UnitName));
                        AddLineCell(table, line.Quantity.ToString("0.##", CultureInfo.InvariantCulture));
                        AddLineCell(table, line.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture));
                        AddLineCell(table, line.GstRate.ToString("0.##", CultureInfo.InvariantCulture));
                        AddLineCell(table, lineTotal.ToString("0.00", CultureInfo.InvariantCulture));
                    }
                });

                page.Footer().Column(column =>
                {
                    if (model.AmountLines.Count > 0)
                    {
                        column.Item().PaddingTop(8).AlignRight().Width(220).Table(totalTable =>
                        {
                            totalTable.ColumnsDefinition(columns =>
                            {
                                columns.RelativeColumn();
                                columns.ConstantColumn(90);
                            });

                            foreach (var amountLine in model.AmountLines)
                            {
                                var labelCell = totalTable.Cell().PaddingVertical(2).Text(amountLine.Label);
                                var valueCell = totalTable.Cell().PaddingVertical(2).AlignRight().Text(amountLine.Value);
                                if (amountLine.IsGrandTotal)
                                {
                                    labelCell.SemiBold();
                                    valueCell.SemiBold();
                                }
                            }
                        });
                    }

                    if (!string.IsNullOrWhiteSpace(model.Notes))
                    {
                        column.Item().PaddingTop(8).Text(text =>
                        {
                            text.Span("Notes: ").SemiBold();
                            text.Span(model.Notes.Trim());
                        });
                    }

                    column.Item().PaddingTop(8).AlignRight().Text(text =>
                    {
                        text.Span("Page ");
                        text.CurrentPageNumber();
                        text.Span(" of ");
                        text.TotalPages();
                    });
                });
            });
        }).GeneratePdf(filePath);
    }

    public static FlowDocument BuildFlowDocument(ErpDocumentPrintModel model)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 11
        };

        document.Blocks.Add(new Paragraph(new Run("ASAP ERP"))
        {
            FontSize = 10,
            Foreground = Brushes.Gray,
            Margin = new Thickness(0, 0, 0, 2)
        });

        document.Blocks.Add(new Paragraph(new Run(BuildTitle(model)))
        {
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8)
        });

        document.Blocks.Add(new Paragraph(new Run($"{model.PartyLabel}: {Display(model.PartyName)}"))
        {
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8)
        });

        if (model.HeaderFields.Count > 0)
        {
            var headerParagraph = new Paragraph { Margin = new Thickness(0, 0, 0, 12) };
            foreach (var field in model.HeaderFields)
            {
                headerParagraph.Inlines.Add(new Run($"{field.Label}: ") { FontWeight = FontWeights.SemiBold });
                headerParagraph.Inlines.Add(new Run($"{Display(field.Value)}    "));
            }

            document.Blocks.Add(headerParagraph);
        }

        var table = new Table
        {
            CellSpacing = 0,
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(1)
        };

        foreach (var _ in LineHeaders)
        {
            table.Columns.Add(new TableColumn());
        }

        var headerRow = new TableRow { Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42)) };
        foreach (var header in LineHeaders)
        {
            headerRow.Cells.Add(CreateHeaderCell(header));
        }

        table.RowGroups.Add(new TableRowGroup());
        table.RowGroups[0].Rows.Add(headerRow);

        foreach (var line in model.Lines.OrderBy(item => item.LineNo))
        {
            var lineTotal = line.Quantity * line.UnitPrice;
            var row = new TableRow();
            row.Cells.Add(CreateCell(line.LineNo.ToString(CultureInfo.InvariantCulture)));
            row.Cells.Add(CreateCell(Display(line.ProductName)));
            row.Cells.Add(CreateCell(Display(line.Sku)));
            row.Cells.Add(CreateCell(Display(line.UnitName)));
            row.Cells.Add(CreateCell(line.Quantity.ToString("0.##", CultureInfo.InvariantCulture), TextAlignment.Right));
            row.Cells.Add(CreateCell(line.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture), TextAlignment.Right));
            row.Cells.Add(CreateCell(line.GstRate.ToString("0.##", CultureInfo.InvariantCulture), TextAlignment.Right));
            row.Cells.Add(CreateCell(lineTotal.ToString("0.00", CultureInfo.InvariantCulture), TextAlignment.Right));
            table.RowGroups[0].Rows.Add(row);
        }

        document.Blocks.Add(table);

        if (model.AmountLines.Count > 0)
        {
            var totals = new Paragraph { Margin = new Thickness(0, 12, 0, 0), TextAlignment = TextAlignment.Right };
            foreach (var amountLine in model.AmountLines)
            {
                totals.Inlines.Add(new Run($"{amountLine.Label}: {amountLine.Value}")
                {
                    FontWeight = amountLine.IsGrandTotal ? FontWeights.Bold : FontWeights.SemiBold
                });
                totals.Inlines.Add(new LineBreak());
            }

            document.Blocks.Add(totals);
        }

        if (!string.IsNullOrWhiteSpace(model.Notes))
        {
            document.Blocks.Add(new Paragraph
            {
                Margin = new Thickness(0, 12, 0, 0),
                Inlines =
                {
                    new Run("Notes: ") { FontWeight = FontWeights.SemiBold },
                    new Run(model.Notes.Trim())
                }
            });
        }

        return document;
    }

    public static decimal CalculateLineTax(IReadOnlyList<DocumentLine> lines) =>
        lines.Sum(line => (line.Quantity * line.UnitPrice) * (line.GstRate / 100m));

    private static void AddLineCell(TableDescriptor table, string value) =>
        table.Cell()
            .BorderBottom(0.5f)
            .BorderColor(QuestPDF.Helpers.Colors.Grey.Lighten2)
            .Padding(4)
            .Text(value);

    private static TableCell CreateHeaderCell(string text)
    {
        return new TableCell(new Paragraph(new Run(text))
        {
            Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(4)
        });
    }

    private static TableCell CreateCell(string text, TextAlignment alignment = TextAlignment.Left)
    {
        return new TableCell(new Paragraph(new Run(text))
        {
            Margin = new Thickness(4),
            TextAlignment = alignment
        });
    }

    private static string BuildTitle(ErpDocumentPrintModel model)
    {
        if (string.IsNullOrWhiteSpace(model.DocumentNumber))
        {
            return model.DocumentTitle;
        }

        return $"{model.DocumentTitle} — {model.DocumentNumber}";
    }

    private static string BuildDefaultFileName(ErpDocumentPrintModel model)
    {
        var number = string.IsNullOrWhiteSpace(model.DocumentNumber) ? "document" : model.DocumentNumber;
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            number = number.Replace(invalid, '-');
        }

        return $"{number}.pdf";
    }

    private static string Display(string? value) => string.IsNullOrWhiteSpace(value) ? "—" : value.Trim();
}
