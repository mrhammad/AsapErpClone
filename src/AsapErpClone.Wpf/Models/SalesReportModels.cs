namespace AsapErpClone.Wpf.Models;

public enum SalesReportViewMode
{
    Summary,
    ByCustomer,
    ByProduct,
    Daily
}

public sealed class SalesReportFilter
{
    public string Customer { get; set; } = "All Customers";

    public string PaymentStatus { get; set; } = "All Status";

    public DateTime? FromDate { get; set; }

    public DateTime? ToDate { get; set; }

    public string GridSearch { get; set; } = string.Empty;
}

public sealed class SalesReportRow
{
    public int RowNo { get; set; }

    public string InvoiceNo { get; set; } = string.Empty;

    public string Customer { get; set; } = string.Empty;

    public DateTime InvoiceDate { get; set; }

    public string DateDisplay { get; set; } = string.Empty;

    public string GroupKey { get; set; } = string.Empty;

    public string GroupLabel { get; set; } = string.Empty;

    public int InvoiceCount { get; set; }

    public decimal Quantity { get; set; }

    public decimal Total { get; set; }

    public decimal Paid { get; set; }

    public decimal Balance { get; set; }

    public string Status { get; set; } = string.Empty;
}
