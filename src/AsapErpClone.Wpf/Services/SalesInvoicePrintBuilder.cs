using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using AsapErpClone.Wpf.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using QColors = QuestPDF.Helpers.Colors;

namespace AsapErpClone.Wpf.Services;

public static class SalesInvoicePrintBuilder
{
    private const string Teal = "#0D9488";
    private const string TealDark = "#0F766E";
    private const string HeaderDark = "#1E293B";
    private const string PaidBackground = "#DCFCE7";
    private const string PaidText = "#15803D";
    private const string BalanceBackground = "#FFEDD5";
    private const string BalanceText = "#C2410C";

    private static readonly string[] DefaultTerms =
    [
        "All payments are due within the specified payment terms.",
        "Goods sold are not returnable without prior authorization.",
        "All disputes are subject to local jurisdiction."
    ];

    private static readonly string[] PurchaseTerms =
    [
        "Payment is due within the specified purchase terms.",
        "Received goods must be inspected and any issues reported promptly.",
        "All disputes are subject to local jurisdiction."
    ];

    public static void GeneratePdf(string filePath, ErpDocumentPrintModel model)
    {
        var generatedAt = DateTime.Now.ToString("dd MMM, yyyy hh:mm tt", CultureInfo.InvariantCulture);
        var companyName = Display(model.CompanyName, "Your Company Name");
        var headerTitle = ResolveHeaderTitle(model);
        var partySectionLabel = ResolvePartySectionLabel(model);
        var dateFieldLabel = ResolveDateFieldLabel(model);
        var terms = ResolveTerms(model);

        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(text => text.FontSize(9));

                page.Content().Column(column =>
                {
                    column.Item().Element(container => ComposeHeader(container, model, companyName));
                    column.Item().PaddingTop(12).Element(ComposeBillToSection);
                    column.Item().PaddingTop(10).Element(ComposeLineItemsTable);
                    column.Item().PaddingTop(8).Element(ComposeTotalsSection);
                    column.Item().PaddingTop(10).Element(ComposeTermsAndSignatures);
                    column.Item().PaddingTop(14).Element(container => ComposeFooter(container, companyName, generatedAt));
                });
            });
        }).GeneratePdf(filePath);

        void ComposeHeader(IContainer container, ErpDocumentPrintModel printModel, string company)
        {
            container.Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem().Column(left =>
                    {
                        left.Item().Text(company).FontSize(18).Bold();
                        if (!string.IsNullOrWhiteSpace(printModel.CompanyAddress))
                        {
                            left.Item().PaddingTop(2).Text(printModel.CompanyAddress.Trim()).FontSize(9).FontColor(QColors.Grey.Darken1);
                        }
                    });

                    row.ConstantItem(180).AlignRight().Column(right =>
                    {
                        right.Item().Text(headerTitle).FontSize(20).Bold();
                        right.Item().PaddingTop(2).Text(Display(printModel.DocumentNumber)).FontSize(11).SemiBold();
                    });
                });

                column.Item().PaddingTop(8).LineHorizontal(2).LineColor(Teal);
            });
        }

        void ComposeBillToSection(IContainer container)
        {
            container.Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    left.Item().Text(partySectionLabel).FontSize(9).SemiBold().FontColor(Teal);
                    left.Item().PaddingTop(4).Text(Display(model.PartyName)).FontSize(11).Bold();
                    if (!string.IsNullOrWhiteSpace(model.PartyAccount))
                    {
                        left.Item().PaddingTop(2).Text($"Account: {model.PartyAccount.Trim()}").FontSize(9);
                    }

                    if (!string.IsNullOrWhiteSpace(model.ReferenceNumber))
                    {
                        left.Item().PaddingTop(2).Text($"Reference: {model.ReferenceNumber.Trim()}").FontSize(9);
                    }
                });

                row.ConstantItem(190).AlignRight().Column(right =>
                {
                    AddMetaRow(right, dateFieldLabel, model.InvoiceDateDisplay);
                    AddMetaRow(right, "Due Date", model.DueDateDisplay);
                    AddMetaRow(right, "Payment Terms", model.PaymentTermsDisplay);
                    right.Item().PaddingTop(4).AlignRight().Element(ComposeStatusBadge);
                });
            });
        }

        void ComposeStatusBadge(IContainer container)
        {
            var status = Display(model.PaymentStatus, "Unpaid").ToUpperInvariant();
            var background = status == "PAID" ? "#22C55E" : status == "PARTIAL" ? "#F59E0B" : "#64748B";
            container
                .Background(background)
                .PaddingHorizontal(10)
                .PaddingVertical(3)
                .Text(status)
                .FontSize(8)
                .Bold()
                .FontColor(QColors.White);
        }

        void ComposeLineItemsTable(IContainer container)
        {
            container.Table(table =>
            {
                table.ColumnsDefinition(columns =>
                {
                    columns.ConstantColumn(22);
                    columns.ConstantColumn(52);
                    columns.RelativeColumn(2.4f);
                    columns.ConstantColumn(38);
                    columns.ConstantColumn(42);
                    columns.ConstantColumn(48);
                    columns.ConstantColumn(58);
                    columns.ConstantColumn(54);
                    columns.ConstantColumn(62);
                });

                table.Header(header =>
                {
                    AddHeaderCell(header, "#");
                    AddHeaderCell(header, "HS CODE");
                    AddHeaderCell(header, "PRODUCT");
                    AddHeaderCell(header, "UNIT");
                    AddHeaderCell(header, "QTY");
                    AddHeaderCell(header, "RATE");
                    AddHeaderCell(header, "AMT EXCL GST");
                    AddHeaderCell(header, "GST PAYABLE");
                    AddHeaderCell(header, "AMT INC. GST");
                });

                foreach (var line in model.Lines.OrderBy(item => item.LineNo))
                {
                    var amounts = CalculateLineAmounts(line);
                    AddBodyCell(table, line.LineNo.ToString(CultureInfo.InvariantCulture), alignRight: true);
                    AddBodyCell(table, Display(line.HsCode));
                    table.Cell().BorderBottom(0.5f).BorderColor(QColors.Grey.Lighten2).Padding(4).Column(cell =>
                    {
                        cell.Item().Text(Display(line.ProductName)).SemiBold();
                        if (!string.IsNullOrWhiteSpace(line.Sku))
                        {
                            cell.Item().Text($"SKU: {line.Sku.Trim()}").FontSize(8).FontColor(QColors.Grey.Darken1);
                        }
                    });
                    AddBodyCell(table, Display(line.UnitName, "Pcs"));
                    AddBodyCell(table, line.Quantity.ToString("0.##", CultureInfo.InvariantCulture), alignRight: true);
                    AddBodyCell(table, line.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture), alignRight: true);
                    AddBodyCell(table, amounts.ExclGst.ToString("0.00", CultureInfo.InvariantCulture), alignRight: true);
                    AddBodyCell(table, amounts.GstPayable.ToString("0.00", CultureInfo.InvariantCulture), alignRight: true);
                    AddBodyCell(table, amounts.IncGst.ToString("0.00", CultureInfo.InvariantCulture), alignRight: true);
                }
            });
        }

        void ComposeTotalsSection(IContainer container)
        {
            container.Column(column =>
            {
                column.Item().Row(row =>
                {
                    row.RelativeItem();
                    row.ConstantItem(250).Column(totals =>
                    {
                        AddTotalRow(totals, "Subtotal", model.SubtotalAmount);
                        foreach (var amountLine in model.AmountLines)
                        {
                            if (amountLine.IsGrandTotal ||
                                amountLine.Label.Equals("Subtotal", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            AddTotalRow(totals, amountLine.Label, ParseDecimal(amountLine.Value));
                        }

                        totals.Item().PaddingTop(4).Background(TealDark).Padding(6).Row(grand =>
                        {
                            grand.RelativeItem().Text("Grand Total").FontColor(QColors.White).Bold();
                            grand.ConstantItem(90).AlignRight().Text($"{model.CurrencyCode} {model.GrandTotalAmount:0.00}").FontColor(QColors.White).Bold();
                        });
                        totals.Item().PaddingTop(4).Background(PaidBackground).Padding(6).Row(paid =>
                        {
                            paid.RelativeItem().Text("Paid Amount").FontColor(PaidText).SemiBold();
                            paid.ConstantItem(90).AlignRight().Text(model.PaidAmount.ToString("0.00", CultureInfo.InvariantCulture)).FontColor(PaidText).SemiBold();
                        });
                        totals.Item().PaddingTop(4).Background(BalanceBackground).Padding(6).Row(balance =>
                        {
                            balance.RelativeItem().Text("Balance Due").FontColor(BalanceText).SemiBold();
                            balance.ConstantItem(90).AlignRight().Text($"{model.CurrencyCode} {model.BalanceDueAmount:0.00}").FontColor(BalanceText).SemiBold();
                        });
                    });
                });

                if (!string.IsNullOrWhiteSpace(model.AmountInWords))
                {
                    column.Item().PaddingTop(8).Text(text =>
                    {
                        text.Span("Amount in Words: ").SemiBold();
                        text.Span(model.AmountInWords).Italic();
                    });
                }
            });
        }

        void ComposeTermsAndSignatures(IContainer container)
        {
            container.Column(column =>
            {
                column.Item().Text("Terms & Conditions").SemiBold().FontColor(Teal);
                for (var index = 0; index < terms.Length; index++)
                {
                    column.Item().PaddingTop(2).Text($"{index + 1}. {terms[index]}").FontSize(8);
                }

                if (!string.IsNullOrWhiteSpace(model.Notes))
                {
                    column.Item().PaddingTop(6).Text(text =>
                    {
                        text.Span("Notes: ").SemiBold();
                        text.Span(model.Notes.Trim());
                    });
                }

                column.Item().PaddingTop(18).Row(row =>
                {
                    AddSignatureBlock(row.RelativeItem(), "Prepared By");
                    AddSignatureBlock(row.RelativeItem(), "Checked By");
                    AddSignatureBlock(row.RelativeItem(), "Received By");
                });
            });
        }

        void ComposeFooter(IContainer container, string company, string generatedAt)
        {
            container.Column(column =>
            {
                column.Item().LineHorizontal(1).LineColor(Teal);
                column.Item().PaddingTop(8).AlignCenter().Text("Thank you for your business!").SemiBold();
                column.Item().PaddingTop(4).AlignCenter().Text($"{company} | Generated on {generatedAt}").FontSize(8).FontColor(QColors.Grey.Darken1);
            });
        }
    }

    public static FlowDocument BuildFlowDocument(ErpDocumentPrintModel model)
    {
        var headerTitle = ResolveHeaderTitle(model);
        var partySectionLabel = ResolvePartySectionLabel(model);
        var dateFieldLabel = ResolveDateFieldLabel(model);
        var terms = ResolveTerms(model);

        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 10,
            PagePadding = new Thickness(48)
        };

        var companyName = Display(model.CompanyName, "Your Company Name");
        var headerTable = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 8) };
        headerTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        headerTable.Columns.Add(new TableColumn { Width = new GridLength(180) });
        var headerGroup = new TableRowGroup();
        var headerRow = new TableRow();

        var companyCell = new TableCell { Padding = new Thickness(0) };
        companyCell.Blocks.Add(new Paragraph(new Run(companyName)) { FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0) });
        if (!string.IsNullOrWhiteSpace(model.CompanyAddress))
        {
            companyCell.Blocks.Add(new Paragraph(new Run(model.CompanyAddress.Trim()))
            {
                Foreground = Brushes.Gray,
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        headerRow.Cells.Add(companyCell);

        var invoiceCell = new TableCell { Padding = new Thickness(0) };
        var invoiceTitle = new Paragraph { TextAlignment = TextAlignment.Right, Margin = new Thickness(0) };
        invoiceTitle.Inlines.Add(new Run(headerTitle) { FontSize = 18, FontWeight = FontWeights.Bold });
        invoiceTitle.Inlines.Add(new LineBreak());
        invoiceTitle.Inlines.Add(new Run(Display(model.DocumentNumber)) { FontWeight = FontWeights.SemiBold });
        invoiceCell.Blocks.Add(invoiceTitle);
        headerRow.Cells.Add(invoiceCell);

        headerGroup.Rows.Add(headerRow);
        headerTable.RowGroups.Add(headerGroup);
        document.Blocks.Add(headerTable);

        document.Blocks.Add(new BlockUIContainer(new Border
        {
            Height = 2,
            Background = new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(Teal)!),
            Margin = new Thickness(0, 0, 0, 12)
        }));

        var detailsTable = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 8) };
        detailsTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
        detailsTable.Columns.Add(new TableColumn { Width = new GridLength(220) });
        var detailsGroup = new TableRowGroup();
        var detailsRow = new TableRow();

        var billToCell = new TableCell { Padding = new Thickness(0) };
        billToCell.Blocks.Add(new Paragraph(new Run(partySectionLabel))
        {
            Foreground = new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(Teal)!),
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0)
        });
        billToCell.Blocks.Add(new Paragraph(new Run(Display(model.PartyName)))
        {
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 4, 0, 0)
        });
        if (!string.IsNullOrWhiteSpace(model.PartyAccount))
        {
            billToCell.Blocks.Add(new Paragraph(new Run($"Account: {model.PartyAccount.Trim()}"))
            {
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        if (!string.IsNullOrWhiteSpace(model.ReferenceNumber))
        {
            billToCell.Blocks.Add(new Paragraph(new Run($"Reference: {model.ReferenceNumber.Trim()}"))
            {
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        detailsRow.Cells.Add(billToCell);

        var metaCell = new TableCell { Padding = new Thickness(0) };
        var meta = new Paragraph { TextAlignment = TextAlignment.Right, Margin = new Thickness(0) };
        meta.Inlines.Add(new Run($"{dateFieldLabel}: {model.InvoiceDateDisplay}\n"));
        meta.Inlines.Add(new Run($"Due Date: {model.DueDateDisplay}\n"));
        meta.Inlines.Add(new Run($"Payment Terms: {model.PaymentTermsDisplay}\n"));
        meta.Inlines.Add(new Run($"Status: {Display(model.PaymentStatus).ToUpperInvariant()}") { FontWeight = FontWeights.Bold });
        metaCell.Blocks.Add(meta);
        detailsRow.Cells.Add(metaCell);

        detailsGroup.Rows.Add(detailsRow);
        detailsTable.RowGroups.Add(detailsGroup);
        document.Blocks.Add(detailsTable);

        var table = new Table
        {
            CellSpacing = 0,
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 8, 0, 8)
        };

        foreach (var _ in Enumerable.Range(0, 9))
        {
            table.Columns.Add(new TableColumn());
        }

        var lineHeaderRow = new TableRow { Background = new SolidColorBrush((System.Windows.Media.Color)ColorConverter.ConvertFromString(HeaderDark)!) };
        foreach (var header in new[] { "#", "HS CODE", "PRODUCT", "UNIT", "QTY", "RATE", "AMT EXCL GST", "GST PAYABLE", "AMT INC. GST" })
        {
            lineHeaderRow.Cells.Add(CreateHeaderCell(header));
        }

        table.RowGroups.Add(new TableRowGroup());
        table.RowGroups[0].Rows.Add(lineHeaderRow);

        foreach (var line in model.Lines.OrderBy(item => item.LineNo))
        {
            var amounts = CalculateLineAmounts(line);
            var row = new TableRow();
            row.Cells.Add(CreateCell(line.LineNo.ToString(CultureInfo.InvariantCulture), TextAlignment.Center));
            row.Cells.Add(CreateCell(Display(line.HsCode)));
            row.Cells.Add(CreateCell($"{Display(line.ProductName)}\nSKU: {Display(line.Sku)}"));
            row.Cells.Add(CreateCell(Display(line.UnitName, "Pcs")));
            row.Cells.Add(CreateCell(line.Quantity.ToString("0.##", CultureInfo.InvariantCulture), TextAlignment.Right));
            row.Cells.Add(CreateCell(line.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture), TextAlignment.Right));
            row.Cells.Add(CreateCell(amounts.ExclGst.ToString("0.00", CultureInfo.InvariantCulture), TextAlignment.Right));
            row.Cells.Add(CreateCell(amounts.GstPayable.ToString("0.00", CultureInfo.InvariantCulture), TextAlignment.Right));
            row.Cells.Add(CreateCell(amounts.IncGst.ToString("0.00", CultureInfo.InvariantCulture), TextAlignment.Right));
            table.RowGroups[0].Rows.Add(row);
        }

        document.Blocks.Add(table);

        var totals = new Paragraph { TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 8, 0, 8) };
        totals.Inlines.Add(new Run($"Subtotal: {model.SubtotalAmount:0.00}\n"));
        foreach (var amountLine in model.AmountLines)
        {
            if (amountLine.IsGrandTotal ||
                amountLine.Label.Equals("Subtotal", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            totals.Inlines.Add(new Run($"{amountLine.Label}: {amountLine.Value}\n"));
        }

        totals.Inlines.Add(new Run($"Grand Total: {model.CurrencyCode} {model.GrandTotalAmount:0.00}\n") { FontWeight = FontWeights.Bold });
        totals.Inlines.Add(new Run($"Paid Amount: {model.PaidAmount:0.00}\n"));
        totals.Inlines.Add(new Run($"Balance Due: {model.CurrencyCode} {model.BalanceDueAmount:0.00}\n") { FontWeight = FontWeights.SemiBold });
        if (!string.IsNullOrWhiteSpace(model.AmountInWords))
        {
            totals.Inlines.Add(new LineBreak());
            totals.Inlines.Add(new Run($"Amount in Words: {model.AmountInWords}") { FontStyle = FontStyles.Italic });
        }

        document.Blocks.Add(totals);

        var termsParagraph = new Paragraph { Margin = new Thickness(0, 12, 0, 0) };
        termsParagraph.Inlines.Add(new Run("Terms & Conditions") { FontWeight = FontWeights.SemiBold });
        termsParagraph.Inlines.Add(new LineBreak());
        for (var index = 0; index < terms.Length; index++)
        {
            termsParagraph.Inlines.Add(new Run($"{index + 1}. {terms[index]}"));
            termsParagraph.Inlines.Add(new LineBreak());
        }

        document.Blocks.Add(termsParagraph);

        var signatures = new Paragraph { Margin = new Thickness(0, 24, 0, 0) };
        signatures.Inlines.Add(new Run("Prepared By: ____________________     Checked By: ____________________     Received By: ____________________"));
        document.Blocks.Add(signatures);

        document.Blocks.Add(new Paragraph(new Run("Thank you for your business!"))
        {
            TextAlignment = TextAlignment.Center,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 16, 0, 0)
        });

        return document;
    }

    private static LineAmounts CalculateLineAmounts(DocumentLine line)
    {
        var exclGst = line.Quantity * line.UnitPrice;
        if (line.ItemDiscount > 0)
        {
            exclGst -= line.ItemDiscount;
        }

        if (exclGst < 0)
        {
            exclGst = 0;
        }

        var gstPayable = exclGst * (line.GstRate / 100m);
        return new LineAmounts(exclGst, gstPayable, exclGst + gstPayable);
    }

    private static void AddMetaRow(ColumnDescriptor column, string label, string value)
    {
        column.Item().AlignRight().Text(text =>
        {
            text.Span($"{label}: ").SemiBold();
            text.Span(Display(value));
        });
    }

    private static void AddHeaderCell(TableCellDescriptor header, string text) =>
        header.Cell().Background(HeaderDark).Padding(4).Text(text).FontColor(QColors.White).SemiBold().FontSize(8);

    private static void AddBodyCell(TableDescriptor table, string value, bool alignRight = false)
    {
        var cell = table.Cell().BorderBottom(0.5f).BorderColor(QColors.Grey.Lighten2).Padding(4).Text(value);
        if (alignRight)
        {
            cell.AlignRight();
        }
    }

    private static void AddTotalRow(ColumnDescriptor column, string label, decimal amount)
    {
        column.Item().Row(row =>
        {
            row.RelativeItem().Text(label);
            row.ConstantItem(90).AlignRight().Text(amount.ToString("0.00", CultureInfo.InvariantCulture));
        });
    }

    private static void AddSignatureBlock(IContainer container, string label)
    {
        container.PaddingHorizontal(6).Column(column =>
        {
            column.Item().LineHorizontal(0.75f).LineColor(QColors.Grey.Darken1);
            column.Item().PaddingTop(4).AlignCenter().Text(label).FontSize(8);
        });
    }

    private static TableCell CreateHeaderCell(string text) =>
        new(new Paragraph(new Run(text))
        {
            Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold,
            FontSize = 8,
            Margin = new Thickness(4)
        });

    private static TableCell CreateCell(string text, TextAlignment alignment = TextAlignment.Left) =>
        new(new Paragraph(new Run(text))
        {
            Margin = new Thickness(4),
            TextAlignment = alignment
        });

    private static string Display(string? value, string fallback = "—") =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static decimal ParseDecimal(string? text)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }

    private static string ResolveHeaderTitle(ErpDocumentPrintModel model)
    {
        if (!string.IsNullOrWhiteSpace(model.DocumentHeaderTitle))
        {
            return model.DocumentHeaderTitle.Trim();
        }

        return model.Layout.Equals(ErpDocumentPrintLayouts.PurchaseInvoice, StringComparison.OrdinalIgnoreCase)
            ? "PURCHASE INVOICE"
            : "INVOICE";
    }

    private static string ResolvePartySectionLabel(ErpDocumentPrintModel model)
    {
        if (!string.IsNullOrWhiteSpace(model.PartySectionLabel))
        {
            return model.PartySectionLabel.Trim();
        }

        return model.Layout.Equals(ErpDocumentPrintLayouts.PurchaseInvoice, StringComparison.OrdinalIgnoreCase)
            ? "SUPPLIER"
            : "BILL TO";
    }

    private static string ResolveDateFieldLabel(ErpDocumentPrintModel model)
    {
        if (!string.IsNullOrWhiteSpace(model.DateFieldLabel))
        {
            return model.DateFieldLabel.Trim();
        }

        return model.Layout.Equals(ErpDocumentPrintLayouts.PurchaseInvoice, StringComparison.OrdinalIgnoreCase)
            ? "Purchase Date"
            : "Invoice Date";
    }

    private static string[] ResolveTerms(ErpDocumentPrintModel model) =>
        model.Layout.Equals(ErpDocumentPrintLayouts.PurchaseInvoice, StringComparison.OrdinalIgnoreCase)
            ? PurchaseTerms
            : DefaultTerms;

    private readonly record struct LineAmounts(decimal ExclGst, decimal GstPayable, decimal IncGst);
}
