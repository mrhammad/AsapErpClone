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

public static class LoadFormPrintBuilder
{
    private const string HeaderDark = "#1E293B";
    private const string CategoryBand = "#E2E8F0";
    private const string TotalBand = "#F8FAFC";

    static LoadFormPrintBuilder()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static void GeneratePdf(string filePath, LoadFormPrintModel model)
    {
        var sections = model.CustomerSections.Count > 0
            ? model.CustomerSections
            : BuildFallbackCustomerSections(model);

        Document.Create(container =>
        {
            foreach (var section in sections)
            {
                container.Page(page =>
                {
                    page.Size(PageSizes.A4.Landscape());
                    page.Margin(20);
                    page.DefaultTextStyle(text => text.FontSize(7.5f));
                    page.Content().Element(content => ComposeLoadFormCustomerPage(content, model, section));
                });
            }
        }).GeneratePdf(filePath);
    }

    public static FlowDocument BuildFlowDocument(LoadFormPrintModel model)
    {
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 10,
            PagePadding = new Thickness(36)
        };

        var sections = model.CustomerSections.Count > 0
            ? model.CustomerSections
            : BuildFallbackCustomerSections(model);

        foreach (var section in sections)
        {
            document.Blocks.Add(new Paragraph(new Run($"Load Form [ {model.LoadFormNo} ] - {model.Status}"))
            {
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                TextAlignment = TextAlignment.Center,
                BreakPageBefore = document.Blocks.Count > 0
            });

            var header = new Paragraph();
            header.Inlines.Add(new Run($"Deliveryman: {Display(model.Deliveryman)}    For Date: {model.LoadFormDateDisplay}"));
            header.Inlines.Add(new LineBreak());
            header.Inlines.Add(new Run($"PJP Name: {Display(model.PjpName)}    Order Booker: {Display(model.OrderBooker)}    PJP Date: {model.LoadFormDateDisplay}"));
            header.Inlines.Add(new LineBreak());
            header.Inlines.Add(new Run($"Print Date: {model.PrintDateDisplay}"));

            document.Blocks.Add(header);
            foreach (var invoiceSection in GetInvoiceSections(section))
            {
                document.Blocks.Add(new Paragraph(new Run("Products")) { FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 2) });

                document.Blocks.Add(BuildSimpleTable(
                    [
                        "SKU",
                        "Manufacturer Code",
                        "Issued Units (Piece)",
                        "Issued Free Units",
                        "Issued Boxes",
                        "Issued Cartons",
                        "Returned Units (Piece)",
                        "Returned Boxes",
                        "Returned Cartons",
                        "Sale Units (Piece)"
                    ],
                    invoiceSection.SkuSummary.Select(row => new[]
                    {
                        row.ProductName,
                        row.ManufacturerCode,
                        row.IssuedUnits.ToString("0.##", CultureInfo.InvariantCulture),
                        row.IssuedFreeUnits.ToString("0.##", CultureInfo.InvariantCulture),
                        row.IssuedBoxes.ToString("0.##", CultureInfo.InvariantCulture),
                        row.IssuedCartons.ToString("0.##", CultureInfo.InvariantCulture),
                        row.ReturnedUnits.ToString("0.##", CultureInfo.InvariantCulture),
                        row.ReturnedBoxes.ToString("0.##", CultureInfo.InvariantCulture),
                        row.ReturnedCartons.ToString("0.##", CultureInfo.InvariantCulture),
                        row.SaleUnits.ToString("0.##", CultureInfo.InvariantCulture)
                    })));

                document.Blocks.Add(new Paragraph(new Run("Invoice Details"))
                {
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 12, 0, 4)
                });

                var invoice = invoiceSection.Invoice;
                document.Blocks.Add(BuildSimpleTable(
                    ["Invoice Number", "Store Name / Owner Name", "Order Booker", "Status", "Issued Units", "Issued Free Units", "Total Issued Units", "Returned (- Extra ) Units", "Sales", "Amount"],
                    new[]
                    {
                        new[]
                        {
                            invoice.InvoiceNo,
                            FormatStoreLabel(invoice),
                            invoice.OrderBooker,
                            invoice.Status,
                            FormatUnits(invoice.IssuedUnits),
                            FormatUnitsOrDash(invoice.IssuedFreeUnits),
                            FormatUnits(invoice.IssuedUnits),
                            FormatUnitsOrDash(invoice.ReturnedUnits),
                            FormatUnits(invoice.SalesUnits),
                            FormatAmount(invoice.InvoiceAmount)
                        },
                        new[]
                        {
                            string.Empty,
                            string.Empty,
                            string.Empty,
                            "Total",
                            FormatUnits(invoice.IssuedUnits),
                            FormatUnitsOrDash(invoice.IssuedFreeUnits),
                            FormatUnits(invoice.IssuedUnits),
                            FormatUnitsOrDash(invoice.ReturnedUnits),
                            FormatUnits(invoice.SalesUnits),
                            FormatAmount(invoice.InvoiceAmount)
                        }
                    }));
            }
        }

        return document;
    }

    private static IReadOnlyList<LoadFormPrintCustomerSection> BuildFallbackCustomerSections(LoadFormPrintModel model) =>
    [
        new LoadFormPrintCustomerSection
        {
            CustomerName = model.Customer,
            CustomerCode = model.CustomerCode,
            CustomerAddress = model.CustomerAddress,
            CustomerMobile = model.CustomerMobile,
            SkuSummary = model.SkuSummary,
            Invoices = model.Invoices,
            InvoiceSections =
            [
                new LoadFormPrintInvoiceSection
                {
                    Invoice = model.Invoices.FirstOrDefault() ?? new LoadFormInvoiceEntry(),
                    SkuSummary = model.SkuSummary
                }
            ]
        }
    ];

    private static void ComposeLoadFormCustomerPage(
        IContainer container,
        LoadFormPrintModel model,
        LoadFormPrintCustomerSection section)
    {
        container.Column(column =>
        {
            column.Item().Text($"Load Form [ {model.LoadFormNo} ] - {model.Status}")
                .FontSize(14)
                .Bold()
                .AlignCenter();

            column.Item().PaddingTop(6).Row(row =>
            {
                row.RelativeItem().Column(left =>
                {
                    left.Item().Text(text =>
                    {
                        text.Span("Deliveryman: ").SemiBold();
                        text.Span(Display(model.Deliveryman));
                    });
                    left.Item().Text(text =>
                    {
                        text.Span("PJP Name: ").SemiBold();
                        text.Span(Display(model.PjpName));
                    });
                    left.Item().Text(text =>
                    {
                        text.Span("Order Booker: ").SemiBold();
                        text.Span(Display(model.OrderBooker));
                    });
                });

                row.RelativeItem().Column(center =>
                {
                    center.Item().Text(text =>
                    {
                        text.Span("PJP Date: ").SemiBold();
                        text.Span(model.LoadFormDateDisplay);
                    });
                    center.Item().Text(text =>
                    {
                        text.Span("For Date: ").SemiBold();
                        text.Span(model.LoadFormDateDisplay);
                    });
                    if (!string.IsNullOrWhiteSpace(section.CustomerMobile))
                    {
                        center.Item().Text(text =>
                        {
                            text.Span("Contact No: ").SemiBold();
                            text.Span(section.CustomerMobile);
                        });
                    }
                });

                row.RelativeItem().AlignRight().Column(right =>
                {
                    right.Item().Text(text =>
                    {
                        text.Span("For Date: ").SemiBold();
                        text.Span(model.LoadFormDateDisplay);
                    });
                    right.Item().Text(text =>
                    {
                        text.Span("Print Date: ").SemiBold();
                        text.Span(model.PrintDateDisplay);
                    });
                    right.Item().Text(Display(model.CompanyName)).SemiBold();
                });
            });

            foreach (var invoiceSection in GetInvoiceSections(section))
            {
                column.Item().PaddingTop(8).Text("Products").SemiBold();
                column.Item().PaddingTop(4).Element(content => ComposeSkuTable(content, invoiceSection.SkuSummary));
                column.Item().PaddingTop(8).Text("Invoice Details").SemiBold();
                column.Item().PaddingTop(4).Element(content => ComposeInvoiceTable(content, [invoiceSection.Invoice]));
            }

            column.Item().PaddingTop(16).Row(row =>
            {
                AddSignature(row.RelativeItem(), "Deliveryman Signature");
                AddSignature(row.RelativeItem(), "Stock Keeper Signature");
            });
        });
    }

    private static void ComposeSkuTable(IContainer container, IReadOnlyList<LoadFormSkuSummaryRow> rows)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.RelativeColumn(2.6f);
                columns.ConstantColumn(72);
                columns.ConstantColumn(58);
                columns.ConstantColumn(58);
                columns.ConstantColumn(58);
                columns.ConstantColumn(58);
                columns.ConstantColumn(58);
                columns.ConstantColumn(58);
                columns.ConstantColumn(58);
                columns.ConstantColumn(58);
            });

            table.Header(header =>
            {
                AddHeader(header, "SKU");
                AddHeader(header, "SKU Manufacturer Code");
                AddHeader(header, "Issued Units (Piece)");
                AddHeader(header, "Issued Free Units");
                AddHeader(header, "Issued Boxes");
                AddHeader(header, "Issued Cartons");
                AddHeader(header, "Returned Units (Piece)");
                AddHeader(header, "Returned Boxes");
                AddHeader(header, "Returned Cartons");
                AddHeader(header, "Sale Units (Piece)");
            });

            var currentCategory = string.Empty;
            foreach (var row in rows)
            {
                var category = string.IsNullOrWhiteSpace(row.Category) ? "GENERAL" : row.Category;
                if (!category.Equals(currentCategory, StringComparison.OrdinalIgnoreCase))
                {
                    currentCategory = category;
                    table.Cell().ColumnSpan(10).Background(CategoryBand).Padding(4)
                        .Text(currentCategory.ToUpperInvariant()).Bold();
                }

                AddCell(table, FormatSkuLabel(row));
                AddCell(table, row.ManufacturerCode);
                AddCell(table, row.IssuedUnits.ToString("0.##", CultureInfo.InvariantCulture), true);
                AddCell(table, row.IssuedFreeUnits.ToString("0.##", CultureInfo.InvariantCulture), true);
                AddCell(table, row.IssuedBoxes.ToString("0.##", CultureInfo.InvariantCulture), true);
                AddCell(table, row.IssuedCartons.ToString("0.##", CultureInfo.InvariantCulture), true);
                AddCell(table, row.ReturnedUnits.ToString("0.##", CultureInfo.InvariantCulture), true);
                AddCell(table, row.ReturnedBoxes.ToString("0.##", CultureInfo.InvariantCulture), true);
                AddCell(table, row.ReturnedCartons.ToString("0.##", CultureInfo.InvariantCulture), true);
                AddCell(table, row.SaleUnits.ToString("0.##", CultureInfo.InvariantCulture), true);
            }

            if (rows.Count > 0)
            {
                table.Cell().Background(TotalBand).Padding(4).Text("Total").Bold();
                table.Cell().Background(TotalBand).Padding(4).Text(string.Empty);
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(rows.Sum(item => item.IssuedUnits).ToString("0.##", CultureInfo.InvariantCulture)).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(rows.Sum(item => item.IssuedFreeUnits).ToString("0.##", CultureInfo.InvariantCulture)).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(rows.Sum(item => item.IssuedBoxes).ToString("0.##", CultureInfo.InvariantCulture)).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(rows.Sum(item => item.IssuedCartons).ToString("0.##", CultureInfo.InvariantCulture)).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(rows.Sum(item => item.ReturnedUnits).ToString("0.##", CultureInfo.InvariantCulture)).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(rows.Sum(item => item.ReturnedBoxes).ToString("0.##", CultureInfo.InvariantCulture)).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(rows.Sum(item => item.ReturnedCartons).ToString("0.##", CultureInfo.InvariantCulture)).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(rows.Sum(item => item.SaleUnits).ToString("0.##", CultureInfo.InvariantCulture)).Bold();
            }
        });
    }

    private static IReadOnlyList<LoadFormPrintInvoiceSection> GetInvoiceSections(LoadFormPrintCustomerSection section)
    {
        if (section.InvoiceSections.Count > 0)
        {
            return section.InvoiceSections;
        }

        if (section.Invoices.Count == 1)
        {
            return
            [
                new LoadFormPrintInvoiceSection
                {
                    Invoice = section.Invoices[0],
                    SkuSummary = section.SkuSummary
                }
            ];
        }

        return section.Invoices
            .Select(invoice => new LoadFormPrintInvoiceSection
            {
                Invoice = invoice,
                SkuSummary = section.SkuSummary
            })
            .ToList();
    }

    private static void ComposeInvoiceTable(IContainer container, IReadOnlyList<LoadFormInvoiceEntry> invoices)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(72);
                columns.RelativeColumn(2.2f);
                columns.RelativeColumn(1.2f);
                columns.ConstantColumn(52);
                columns.ConstantColumn(58);
                columns.ConstantColumn(58);
                columns.ConstantColumn(58);
                columns.ConstantColumn(58);
                columns.ConstantColumn(58);
                columns.ConstantColumn(72);
            });

            table.Header(header =>
            {
                AddHeader(header, "Invoice Number");
                AddHeader(header, "Store Name / Owner Name");
                AddHeader(header, "Order Booker");
                AddHeader(header, "Status");
                AddHeader(header, "Issued Units");
                AddHeader(header, "Issued Free Units");
                AddHeader(header, "Total Issued Units");
                AddHeader(header, "Returned (- Extra ) Units");
                AddHeader(header, "Sales");
                AddHeader(header, "Amount");
            });

            foreach (var invoice in invoices)
            {
                AddCell(table, invoice.InvoiceNo);
                AddCell(table, FormatStoreLabel(invoice));
                AddCell(table, invoice.OrderBooker);
                AddCell(table, invoice.Status);
                AddCell(table, FormatUnits(invoice.IssuedUnits), true);
                AddCell(table, FormatUnitsOrDash(invoice.IssuedFreeUnits), true);
                AddCell(table, FormatUnits(invoice.IssuedUnits), true);
                AddCell(table, FormatUnitsOrDash(invoice.ReturnedUnits), true);
                AddCell(table, FormatUnits(invoice.SalesUnits), true);
                AddCell(table, FormatAmount(invoice.InvoiceAmount), true);
            }

            if (invoices.Count > 0)
            {
                table.Cell().Background(TotalBand).Padding(4).Text(string.Empty);
                table.Cell().Background(TotalBand).Padding(4).Text(string.Empty);
                table.Cell().Background(TotalBand).Padding(4).Text(string.Empty);
                table.Cell().Background(TotalBand).Padding(4).Text("Total").Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(FormatUnits(invoices.Sum(item => item.IssuedUnits))).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(FormatUnitsOrDash(invoices.Sum(item => item.IssuedFreeUnits))).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(FormatUnits(invoices.Sum(item => item.IssuedUnits))).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(FormatUnitsOrDash(invoices.Sum(item => item.ReturnedUnits))).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(FormatUnits(invoices.Sum(item => item.SalesUnits))).Bold();
                table.Cell().Background(TotalBand).Padding(4).AlignRight()
                    .Text(FormatAmount(invoices.Sum(item => item.InvoiceAmount))).Bold();
            }
        });
    }

    private static Table BuildSimpleTable(string[] headers, IEnumerable<string[]> rows)
    {
        var table = new Table { CellSpacing = 0, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1) };
        foreach (var _ in headers)
        {
            table.Columns.Add(new TableColumn());
        }

        var group = new TableRowGroup();
        var headerRow = new TableRow();
        foreach (var header in headers)
        {
            headerRow.Cells.Add(new TableCell(new Paragraph(new Run(header)) { FontWeight = FontWeights.SemiBold, Margin = new Thickness(4) }));
        }

        group.Rows.Add(headerRow);
        foreach (var rowValues in rows)
        {
            var row = new TableRow();
            foreach (var value in rowValues)
            {
                row.Cells.Add(new TableCell(new Paragraph(new Run(value ?? string.Empty)) { Margin = new Thickness(4) }));
            }

            group.Rows.Add(row);
        }

        table.RowGroups.Add(group);
        return table;
    }

    private static void AddHeader(TableCellDescriptor header, string text) =>
        header.Cell().Background(HeaderDark).Padding(4).Text(text).FontColor(QColors.White).SemiBold().FontSize(7);

    private static void AddCell(TableDescriptor table, string value, bool alignRight = false)
    {
        var cell = table.Cell().BorderBottom(0.5f).BorderColor(QColors.Grey.Lighten2).Padding(4).Text(Display(value));
        if (alignRight)
        {
            cell.AlignRight();
        }
    }

    private static void AddSignature(IContainer container, string label)
    {
        container.PaddingHorizontal(12).Column(column =>
        {
            column.Item().LineHorizontal(0.75f);
            column.Item().PaddingTop(4).AlignCenter().Text(label).FontSize(8);
        });
    }

    private static void AddSignatureBox(IContainer container, string label, string printedName)
    {
        container.PaddingHorizontal(6).Border(1).BorderColor(QColors.Grey.Lighten1).Padding(8).MinHeight(70).Column(column =>
        {
            column.Item().AlignCenter().Text(label).SemiBold().FontSize(8);
            if (!string.IsNullOrWhiteSpace(printedName))
            {
                column.Item().PaddingTop(24).AlignCenter().Text(printedName).FontSize(8);
            }
        });
    }

    private static void AddMetaRow(ColumnDescriptor column, string label, string value)
    {
        column.Item().PaddingBottom(2).Text(text =>
        {
            text.Span($"{label}: ").SemiBold();
            text.Span(Display(value));
        });
    }

    private static void AddTotalRow(ColumnDescriptor column, string label, decimal amount)
    {
        column.Item().PaddingBottom(2).Row(row =>
        {
            row.RelativeItem().Text(label);
            row.ConstantItem(90).AlignRight().Text(amount.ToString("0.00", CultureInfo.InvariantCulture));
        });
    }

    private static string FormatCustomerLabel(LoadFormPrintCustomerSection section)
    {
        if (string.IsNullOrWhiteSpace(section.CustomerCode))
        {
            return Display(section.CustomerName);
        }

        return $"{Display(section.CustomerName)} [ {section.CustomerCode} ]";
    }

    private static string FormatStoreLabel(LoadFormInvoiceEntry invoice)
    {
        if (string.IsNullOrWhiteSpace(invoice.StoreName))
        {
            return Display(invoice.Customer);
        }

        if (invoice.StoreName.Equals(invoice.Customer, StringComparison.OrdinalIgnoreCase))
        {
            return Display(invoice.StoreName);
        }

        return $"{Display(invoice.StoreName)} / {Display(invoice.Customer)}";
    }

    private static string FormatSkuLabel(LoadFormSkuSummaryRow row)
    {
        if (string.IsNullOrWhiteSpace(row.Sku))
        {
            return row.ProductName;
        }

        return string.IsNullOrWhiteSpace(row.ProductName)
            ? row.Sku
            : $"{row.ProductName} [ {row.Sku} ]";
    }

    private static string FormatUnits(decimal value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string FormatUnitsOrDash(decimal value) =>
        value == 0 ? "-" : FormatUnits(value);

    private static string FormatAmount(decimal value) =>
        value.ToString("#,##0.##", CultureInfo.InvariantCulture);

    private static string Display(string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value.Trim();
}
