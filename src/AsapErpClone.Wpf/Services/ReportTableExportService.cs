using System.Globalization;
using System.Text;
using AsapErpClone.Wpf.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace AsapErpClone.Wpf.Services;

public static class ReportTableExportService
{
    static ReportTableExportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static void ExportCsv(string filePath, string title, ReportTableResult table)
    {
        var builder = new StringBuilder();
        builder.AppendLine(Escape(title));
        builder.AppendLine(Escape(table.FilterSummary));
        builder.AppendLine(string.Join(',', table.Columns.Select(column => Escape(column.Header))));

        foreach (var row in table.Rows)
        {
            builder.AppendLine(string.Join(',', table.Columns.Select(column => Escape(FormatCell(row, column)))));
        }

        File.WriteAllText(filePath, builder.ToString(), Encoding.UTF8);
    }

    public static void ExportPdf(string filePath, string title, ReportTableResult table)
    {
        var headers = table.Columns.Select(column => column.Header).ToArray();
        var generatedAt = DateTime.Now.ToString("dd-MMM-yyyy hh:mm tt", CultureInfo.InvariantCulture);

        Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(headers.Length > 6 ? PageSizes.A4.Landscape() : PageSizes.A4);
                page.Margin(24);
                page.DefaultTextStyle(text => text.FontSize(9));

                page.Header().Column(column =>
                {
                    column.Item().Text(title).FontSize(16).Bold();
                    column.Item().Text(table.FilterSummary).FontSize(9);
                    column.Item().Text($"Generated: {generatedAt}").FontSize(8).Italic();
                });

                page.Content().PaddingTop(8).Table(tableBuilder =>
                {
                    tableBuilder.ColumnsDefinition(columns =>
                    {
                        foreach (var _ in headers)
                        {
                            columns.RelativeColumn();
                        }
                    });

                    tableBuilder.Header(header =>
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

                    foreach (var row in table.Rows)
                    {
                        foreach (var column in table.Columns)
                        {
                            tableBuilder.Cell()
                                .BorderBottom(0.5f)
                                .BorderColor(Colors.Grey.Lighten2)
                                .Padding(4)
                                .Text(FormatCell(row, column));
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

    private static string FormatCell(ReportTableRow row, ReportColumnDefinition column)
    {
        var raw = row.GetValue(column.BindingPath);
        if (column.StringFormat == "N2" && decimal.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount))
        {
            return amount.ToString("N2", CultureInfo.InvariantCulture);
        }

        return raw;
    }

    private static string Escape(string value)
    {
        if (value.Contains('"') || value.Contains(',') || value.Contains('\n') || value.Contains('\r'))
        {
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
        }

        return value;
    }
}
