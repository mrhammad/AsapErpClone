using System.Globalization;
using System.Text;
using AsapErpClone.Wpf.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AsapErpClone.Wpf.Services;

public static class ReportExportService
{
    static ReportExportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static void ExportCsv(
        string filePath,
        string reportTitle,
        SalesReportViewMode viewMode,
        IReadOnlyList<SalesReportRow> rows,
        SalesReportFilter filter)
    {
        var headers = GetHeaders(viewMode);
        var builder = new StringBuilder();
        builder.AppendLine(EscapeCsv(reportTitle));
        builder.AppendLine(EscapeCsv(BuildFilterSummary(filter)));
        builder.AppendLine(string.Join(',', headers.Select(EscapeCsv)));

        foreach (var row in rows)
        {
            builder.AppendLine(string.Join(',', GetRowValues(viewMode, row).Select(EscapeCsv)));
        }

        File.WriteAllText(filePath, builder.ToString(), Encoding.UTF8);
    }

    public static void ExportPdf(
        string filePath,
        string reportTitle,
        SalesReportViewMode viewMode,
        IReadOnlyList<SalesReportRow> rows,
        SalesReportFilter filter)
    {
        var headers = GetHeaders(viewMode);
        var filterSummary = BuildFilterSummary(filter);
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
                    column.Item().Text(reportTitle).FontSize(16).Bold();
                    column.Item().Text(filterSummary).FontSize(9);
                    column.Item().Text($"Generated: {generatedAt}").FontSize(8).Italic();
                });

                page.Content().PaddingTop(8).Table(table =>
                {
                    table.ColumnsDefinition(columns =>
                    {
                        foreach (var _ in headers)
                        {
                            columns.RelativeColumn();
                        }
                    });

                    table.Header(header =>
                    {
                        foreach (var headerText in headers)
                        {
                            header.Cell()
                                .Background(Colors.Grey.Darken3)
                                .Padding(4)
                                .Text(headerText)
                                .FontColor(Colors.White)
                                .SemiBold();
                        }
                    });

                    foreach (var row in rows)
                    {
                        foreach (var value in GetRowValues(viewMode, row))
                        {
                            table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(value);
                        }
                    }
                });

                page.Footer().AlignRight().Text(text =>
                {
                    text.Span("Page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
            });
        }).GeneratePdf(filePath);
    }

    public static string BuildFilterSummaryForDisplay(SalesReportFilter filter) =>
        BuildFilterSummary(filter);

    private static string BuildFilterSummary(SalesReportFilter filter)
    {
        var from = filter.FromDate?.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture) ?? "Any";
        var to = filter.ToDate?.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture) ?? "Any";
        return $"Customer: {filter.Customer} | Status: {filter.PaymentStatus} | From: {from} | To: {to}";
    }

    private static string[] GetHeaders(SalesReportViewMode viewMode) => viewMode switch
    {
        SalesReportViewMode.ByCustomer => ["#", "Customer", "Invoices", "Total", "Paid", "Balance"],
        SalesReportViewMode.ByProduct => ["#", "Product", "Quantity", "Total", "Invoices"],
        SalesReportViewMode.Daily => ["#", "Date", "Invoices", "Total", "Paid", "Balance"],
        _ => ["#", "Invoice No", "Customer", "Date", "Total", "Paid", "Balance", "Status"]
    };

    private static string[] GetRowValues(SalesReportViewMode viewMode, SalesReportRow row) => viewMode switch
    {
        SalesReportViewMode.ByCustomer =>
        [
            row.RowNo.ToString(CultureInfo.InvariantCulture),
            row.Customer,
            row.InvoiceCount.ToString(CultureInfo.InvariantCulture),
            FormatAmount(row.Total),
            FormatAmount(row.Paid),
            FormatAmount(row.Balance)
        ],
        SalesReportViewMode.ByProduct =>
        [
            row.RowNo.ToString(CultureInfo.InvariantCulture),
            row.GroupLabel,
            row.Quantity.ToString("N2", CultureInfo.InvariantCulture),
            FormatAmount(row.Total),
            row.InvoiceNo
        ],
        SalesReportViewMode.Daily =>
        [
            row.RowNo.ToString(CultureInfo.InvariantCulture),
            row.DateDisplay,
            row.InvoiceCount.ToString(CultureInfo.InvariantCulture),
            FormatAmount(row.Total),
            FormatAmount(row.Paid),
            FormatAmount(row.Balance)
        ],
        _ =>
        [
            row.RowNo.ToString(CultureInfo.InvariantCulture),
            row.InvoiceNo,
            row.Customer,
            row.DateDisplay,
            FormatAmount(row.Total),
            FormatAmount(row.Paid),
            FormatAmount(row.Balance),
            row.Status
        ]
    };

    private static string FormatAmount(decimal value) =>
        value.ToString("N2", CultureInfo.InvariantCulture);

    private static string EscapeCsv(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }
}
