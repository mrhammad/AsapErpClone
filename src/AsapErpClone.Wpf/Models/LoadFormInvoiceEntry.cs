namespace AsapErpClone.Wpf.Models;

public sealed class LoadFormInvoiceEntry
{
    public string LoadFormNo { get; set; } = string.Empty;

    public int LineNo { get; set; }

    public string InvoiceNo { get; set; } = string.Empty;

    public string Customer { get; set; } = string.Empty;

    public string StoreName { get; set; } = string.Empty;

    public string OrderBooker { get; set; } = string.Empty;

    public string Status { get; set; } = "Open";

    public string DeliveryStatus { get; set; } = "Pending";

    public decimal IssuedUnits { get; set; }

    public decimal IssuedBoxes { get; set; }

    public decimal IssuedCartons { get; set; }

    public decimal IssuedFreeUnits { get; set; }

    public decimal ReturnedUnits { get; set; }

    public decimal ReturnedBoxes { get; set; }

    public decimal ReturnedCartons { get; set; }

    public decimal SalesUnits { get; set; }

    public decimal SalesBoxes { get; set; }

    public decimal SalesCartons { get; set; }

    public decimal InvoiceAmount { get; set; }
}

public sealed class LoadFormSkuSummaryRow
{
    public string Category { get; set; } = string.Empty;

    public string Sku { get; set; } = string.Empty;

    public string ProductName { get; set; } = string.Empty;

    public string ManufacturerCode { get; set; } = string.Empty;

    public decimal IssuedUnits { get; set; }

    public decimal IssuedBoxes { get; set; }

    public decimal IssuedCartons { get; set; }

    public decimal IssuedFreeUnits { get; set; }

    public decimal ReturnedUnits { get; set; }

    public decimal ReturnedBoxes { get; set; }

    public decimal ReturnedCartons { get; set; }

    public decimal SaleUnits { get; set; }

    public decimal SaleBoxes { get; set; }

    public decimal SaleCartons { get; set; }
}

public sealed class LoadFormPrintCustomerSection
{
    public string CustomerName { get; init; } = string.Empty;

    public string StoreName { get; init; } = string.Empty;

    public string CustomerCode { get; init; } = string.Empty;

    public string CustomerAddress { get; init; } = string.Empty;

    public string CustomerMobile { get; init; } = string.Empty;

    public IReadOnlyList<LoadFormSkuSummaryRow> SkuSummary { get; init; } = [];

    public IReadOnlyList<LoadFormInvoiceEntry> Invoices { get; init; } = [];

    public IReadOnlyList<LoadFormPrintInvoiceSection> InvoiceSections { get; init; } = [];
}

public sealed class LoadFormPrintInvoiceSection
{
    public LoadFormInvoiceEntry Invoice { get; init; } = new();

    public IReadOnlyList<LoadFormSkuSummaryRow> SkuSummary { get; init; } = [];
}

public sealed class LoadFormPrintModel
{
    public string LoadFormNo { get; init; } = string.Empty;

    public string Status { get; init; } = "Open";

    public string Customer { get; init; } = string.Empty;

    public string CustomersSummary { get; init; } = string.Empty;

    public string CustomerCode { get; init; } = string.Empty;

    public string CustomerAddress { get; init; } = string.Empty;

    public string CustomerMobile { get; init; } = string.Empty;

    public string Deliveryman { get; init; } = string.Empty;

    public string OrderBooker { get; init; } = string.Empty;

    public string PjpName { get; init; } = string.Empty;

    public string LoadFormDateDisplay { get; init; } = string.Empty;

    public string PrintDateDisplay { get; init; } = string.Empty;

    public string CompanyName { get; init; } = string.Empty;

    public string CompanyAddress { get; init; } = string.Empty;

    public IReadOnlyList<LoadFormSkuSummaryRow> SkuSummary { get; init; } = [];

    public IReadOnlyList<LoadFormInvoiceEntry> Invoices { get; init; } = [];

    public IReadOnlyList<LoadFormPrintCustomerSection> CustomerSections { get; init; } = [];
}
