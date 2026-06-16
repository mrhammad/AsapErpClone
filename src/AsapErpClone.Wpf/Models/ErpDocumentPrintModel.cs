namespace AsapErpClone.Wpf.Models;

public sealed class ErpDocumentPrintModel
{
    public string DocumentTitle { get; init; } = string.Empty;

    public string DocumentNumber { get; init; } = string.Empty;

    public string PartyLabel { get; init; } = "Party";

    public string PartyName { get; init; } = string.Empty;

    public IReadOnlyList<ErpDocumentPrintField> HeaderFields { get; init; } = [];

    public IReadOnlyList<DocumentLine> Lines { get; init; } = [];

    public IReadOnlyList<ErpDocumentPrintAmountLine> AmountLines { get; init; } = [];

    public string Notes { get; init; } = string.Empty;
}

public sealed class ErpDocumentPrintField
{
    public string Label { get; init; } = string.Empty;

    public string Value { get; init; } = string.Empty;
}

public sealed class ErpDocumentPrintAmountLine
{
    public string Label { get; init; } = string.Empty;

    public string Value { get; init; } = string.Empty;

    public bool IsGrandTotal { get; init; }
}
