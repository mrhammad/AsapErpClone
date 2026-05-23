namespace AsapErpClone.Wpf.Models;

public sealed class ReportColumnDefinition
{
    public string Header { get; init; } = string.Empty;

    public string BindingPath { get; init; } = string.Empty;

    public string? StringFormat { get; init; }

    public double Width { get; init; } = double.NaN;

    public bool IsStarWidth { get; init; }
}

public sealed class ReportTableRow
{
    public int RowNo { get; set; }

    public string Col1 { get; set; } = string.Empty;

    public string Col2 { get; set; } = string.Empty;

    public string Col3 { get; set; } = string.Empty;

    public string Col4 { get; set; } = string.Empty;

    public string Col5 { get; set; } = string.Empty;

    public string Col6 { get; set; } = string.Empty;

    public string Col7 { get; set; } = string.Empty;

    public string Col8 { get; set; } = string.Empty;

    public string Col9 { get; set; } = string.Empty;

    public object? Tag { get; set; }

    public string GetValue(string bindingPath) => bindingPath switch
    {
        nameof(RowNo) => RowNo.ToString(),
        nameof(Col1) => Col1,
        nameof(Col2) => Col2,
        nameof(Col3) => Col3,
        nameof(Col4) => Col4,
        nameof(Col5) => Col5,
        nameof(Col6) => Col6,
        nameof(Col7) => Col7,
        nameof(Col8) => Col8,
        nameof(Col9) => Col9,
        _ => string.Empty
    };
}

public sealed class ReportTableResult
{
    public string ListTitle { get; init; } = "Report List";

    public string FilterSummary { get; init; } = string.Empty;

    public IReadOnlyList<ReportColumnDefinition> Columns { get; init; } = [];

    public IReadOnlyList<ReportTableRow> Rows { get; init; } = [];

    public string FooterSummary { get; init; } = string.Empty;
}

public sealed class DateRangeFilter
{
    public DateTime? FromDate { get; set; }

    public DateTime? ToDate { get; set; }

    public string GridSearch { get; set; } = string.Empty;

    public string OptionOne { get; set; } = "All";

    public string OptionTwo { get; set; } = "All";

    public string OptionThree { get; set; } = "All";
}
