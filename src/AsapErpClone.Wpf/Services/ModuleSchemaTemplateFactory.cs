using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public static class ModuleSchemaTemplateFactory
{
    public static ModuleSchema Create(string moduleId, string title)
    {
        if (moduleId.Equals("contacts", StringComparison.OrdinalIgnoreCase))
        {
            return Contacts(moduleId, title);
        }

        if (moduleId.StartsWith("purchase", StringComparison.OrdinalIgnoreCase))
        {
            return Purchase(moduleId, title);
        }

        if (moduleId.StartsWith("sales", StringComparison.OrdinalIgnoreCase))
        {
            return Sales(moduleId, title);
        }

        if (moduleId.StartsWith("product", StringComparison.OrdinalIgnoreCase))
        {
            return Product(moduleId, title);
        }

        if (moduleId.StartsWith("stock", StringComparison.OrdinalIgnoreCase))
        {
            return Stock(moduleId, title);
        }

        if (moduleId.Equals("finance-payment-supervision", StringComparison.OrdinalIgnoreCase))
        {
            return PaymentSupervision(moduleId, title);
        }

        if (moduleId.Equals("accounting-tax-schedules", StringComparison.OrdinalIgnoreCase))
        {
            return TaxSchedules(moduleId, title);
        }

        if (moduleId.StartsWith("finance", StringComparison.OrdinalIgnoreCase))
        {
            return Finance(moduleId, title);
        }

        if (moduleId.StartsWith("accounting", StringComparison.OrdinalIgnoreCase))
        {
            return Accounting(moduleId, title);
        }

        if (moduleId.StartsWith("reports", StringComparison.OrdinalIgnoreCase))
        {
            return Reports(moduleId, title);
        }

        if (moduleId.StartsWith("admin", StringComparison.OrdinalIgnoreCase))
        {
            return Administration(moduleId, title);
        }

        if (moduleId.Contains("dashboard", StringComparison.OrdinalIgnoreCase))
        {
            return Dashboard(moduleId, title);
        }

        return Generic(moduleId, title);
    }

    private static ModuleSchema Contacts(string moduleId, string title) => new()
    {
        Id = moduleId,
        Title = title,
        Description = "Contact list with quick filters and KPI counters.",
        StorageFile = "contacts.json",
        Fields =
        [
            new FieldSchema { Key = "contactCode", Label = "#" },
            new FieldSchema { Key = "contactType", Label = "Type", Type = "enum", Options = ["Customer", "Supplier", "Customer & Supplier", "Other"], Required = true },
            new FieldSchema { Key = "title", Label = "Title", Type = "enum", Options = ["Mr", "Ms", "Mrs", "Dr", "M/S"] },
            new FieldSchema { Key = "firstName", Label = "First Name", Required = true },
            new FieldSchema { Key = "lastName", Label = "Last Name" },
            new FieldSchema { Key = "contactName", Label = "Name", Required = true },
            new FieldSchema { Key = "businessType", Label = "Business Type", Type = "enum", Options = ["Individual", "Business"], DefaultValue = "Individual" },
            new FieldSchema { Key = "mobile", Label = "Mobile" },
            new FieldSchema { Key = "phone", Label = "Phone" },
            new FieldSchema { Key = "email", Label = "Email" },
            new FieldSchema { Key = "accountNumber", Label = "Account Number" },
            new FieldSchema { Key = "website", Label = "Website" },
            new FieldSchema { Key = "billingAddress", Label = "Billing Address", Type = "textarea" },
            new FieldSchema { Key = "city", Label = "City" },
            new FieldSchema { Key = "province", Label = "Province" },
            new FieldSchema { Key = "postalCode", Label = "Postal Code" },
            new FieldSchema { Key = "country", Label = "Country", DefaultValue = "Pakistan" },
            new FieldSchema { Key = "cnic", Label = "CNIC" },
            new FieldSchema { Key = "ntnNumber", Label = "NTN Number" },
            new FieldSchema { Key = "gstNumber", Label = "GST Number" },
            new FieldSchema { Key = "isTaxFiler", Label = "Is Tax Filer", Type = "bool", DefaultValue = "true" },
            new FieldSchema { Key = "opening", Label = "Opening", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "paymentTermDays", Label = "Payment Term (Days)", Type = "number", DefaultValue = "0" },
            new FieldSchema { Key = "creditLimit", Label = "Credit Limit", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "discountPercent", Label = "Discount (%)", Type = "number", DefaultValue = "0" },
            new FieldSchema { Key = "clientManager", Label = "Client Manager" },
            new FieldSchema { Key = "manager", Label = "Manager", DefaultValue = "All Managers" },
            new FieldSchema { Key = "advance", Label = "Advance", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "closing", Label = "Closing", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "filer", Label = "Filer", Type = "enum", Options = ["Filer", "Non-Filer"], DefaultValue = "Filer" },
            new FieldSchema { Key = "balance", Label = "Balance", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Active", "Inactive"], DefaultValue = "Active" },
            new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
        ],
        SearchFields = ["contactCode", "contactName", "firstName", "lastName", "mobile", "phone", "email"],
        FilterFields = ["contactType", "businessType", "manager", "status"],
        SummaryMetrics =
        [
            new SummaryMetric { Key = "total", Label = "Total", Type = "count" },
            new SummaryMetric { Key = "customers", Label = "Customers", Type = "count", Field = "contactType", Equals = "Customer" },
            new SummaryMetric { Key = "suppliers", Label = "Suppliers", Type = "count", Field = "contactType", Equals = "Supplier" },
            new SummaryMetric { Key = "active", Label = "Active", Type = "count", Field = "status", Equals = "Active" },
            new SummaryMetric { Key = "receivable", Label = "Receivable", Type = "sum_positive", Field = "balance" }
        ]
    };

    private static ModuleSchema Purchase(string moduleId, string title) => new()
    {
        Id = moduleId,
        Title = title,
        Description = "Manage purchasing transactions, returns, and vendor commitments.",
        StorageFile = moduleId.Contains("order", StringComparison.OrdinalIgnoreCase)
            ? "purchase-orders.json"
            : moduleId.Contains("return", StringComparison.OrdinalIgnoreCase)
                ? "purchase-returns.json"
                : "purchases.json",
        Fields =
        [
            new FieldSchema { Key = "purchaseNo", Label = "Purchase No", Required = true },
            new FieldSchema { Key = "referenceInvoiceNo", Label = "Reference / Invoice No" },
            new FieldSchema { Key = "purchaseDate", Label = "Date", Type = "date", Required = true },
            new FieldSchema { Key = "termDays", Label = "Terms (Days)", Type = "number", DefaultValue = "0" },
            new FieldSchema { Key = "supplier", Label = "Supplier", Required = true },
            new FieldSchema { Key = "purchaseOrderNo", Label = "Purchase Order No" },
            new FieldSchema { Key = "warehouse", Label = "Warehouse" },
            new FieldSchema { Key = "subtotal", Label = "Subtotal", Type = "currency" },
            new FieldSchema { Key = "taxPercent", Label = "Tax %", Type = "number", DefaultValue = "0" },
            new FieldSchema { Key = "taxAmount", Label = "Tax Amount", Type = "currency" },
            new FieldSchema { Key = "discount", Label = "Discount", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "shippingCharges", Label = "Shipping Charges", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "customDuty", Label = "Custom Duty", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "additionalCustomDuty", Label = "Additional Custom Duty", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "regulatoryDuty", Label = "Regulatory Duty", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "salesTax", Label = "Sales Tax", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "additionalSalesTax", Label = "Additional Sales Tax", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "incomeTax", Label = "Income Tax", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "quantity", Label = "Quantity", Type = "number", DefaultValue = "1" },
            new FieldSchema { Key = "grandTotal", Label = "Grand Total", Type = "currency", Required = true },
            new FieldSchema { Key = "lineItemsCount", Label = "Line Items", Type = "number" },
            new FieldSchema { Key = "addPayment", Label = "Add Payment with Invoice", Type = "bool", DefaultValue = "false" },
            new FieldSchema { Key = "paymentAmount", Label = "Payment Amount", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "paymentMethod", Label = "Payment Method" },
            new FieldSchema { Key = "paymentAccount", Label = "Payment Account" },
            new FieldSchema { Key = "paymentReferenceNo", Label = "Payment Reference No" },
            new FieldSchema { Key = "paymentDate", Label = "Payment Date", Type = "date" },
            new FieldSchema { Key = "advancePaymentId", Label = "Advance Payment Id" },
            new FieldSchema { Key = "paymentStatus", Label = "Payment Status", Type = "enum", Options = ["Unpaid", "Partial", "Paid"], DefaultValue = "Unpaid" },
            new FieldSchema { Key = "postingStatus", Label = "Posting Status", Type = "enum", Options = ["Draft", "Posted"], DefaultValue = "Draft" },
            new FieldSchema { Key = "journalReference", Label = "Journal Ref" }
        ],
        SearchFields = ["purchaseNo", "supplier", "warehouse", "journalReference"],
        FilterFields = ["supplier", "warehouse", "paymentStatus", "postingStatus"],
        SummaryMetrics =
        [
            new SummaryMetric { Key = "total", Label = "Total", Type = "count" },
            new SummaryMetric { Key = "draft", Label = "Draft", Type = "count", Field = "postingStatus", Equals = "Draft" },
            new SummaryMetric { Key = "posted", Label = "Posted", Type = "count", Field = "postingStatus", Equals = "Posted" },
            new SummaryMetric { Key = "value", Label = "Value", Type = "sum", Field = "grandTotal" }
        ]
    };

    private static ModuleSchema Sales(string moduleId, string title) => new()
    {
        Id = moduleId,
        Title = title,
        Description = "Manage sales invoices, orders, and customer returns.",
        StorageFile = moduleId.Contains("order", StringComparison.OrdinalIgnoreCase)
            ? "sales-orders.json"
            : moduleId.Contains("return", StringComparison.OrdinalIgnoreCase)
                ? "sales-returns.json"
                : "sales.json",
        Fields =
        [
            new FieldSchema { Key = "invoiceNo", Label = "Invoice No", Required = true },
            new FieldSchema { Key = "socPoNo", Label = "Customer PO No." },
            new FieldSchema { Key = "salesOrderNo", Label = "Sales Order No." },
            new FieldSchema { Key = "invoiceDate", Label = "Date", Type = "date", Required = true },
            new FieldSchema { Key = "termDays", Label = "Terms (Days)", Type = "number", DefaultValue = "0" },
            new FieldSchema { Key = "customer", Label = "Customer", Required = true },
            new FieldSchema { Key = "warehouse", Label = "Warehouse" },
            new FieldSchema { Key = "subtotal", Label = "Subtotal", Type = "currency" },
            new FieldSchema { Key = "taxPercent", Label = "Tax %", Type = "number", DefaultValue = "0" },
            new FieldSchema { Key = "taxAmount", Label = "Tax Amount", Type = "currency" },
            new FieldSchema { Key = "discount", Label = "Discount", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "shippingCharges", Label = "Shipping Charges", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "quantity", Label = "Quantity", Type = "number", DefaultValue = "1" },
            new FieldSchema { Key = "costAmount", Label = "Cost Amount", Type = "currency" },
            new FieldSchema { Key = "invoiceTotal", Label = "Invoice Total", Type = "currency", Required = true },
            new FieldSchema { Key = "lineItemsCount", Label = "Line Items", Type = "number" },
            new FieldSchema { Key = "addPayment", Label = "Add Payment with Invoice", Type = "bool", DefaultValue = "false" },
            new FieldSchema { Key = "paymentAmount", Label = "Payment Amount", Type = "currency", DefaultValue = "0" },
            new FieldSchema { Key = "paymentMethod", Label = "Payment Method" },
            new FieldSchema { Key = "paymentAccount", Label = "Payment Account" },
            new FieldSchema { Key = "paymentReferenceNo", Label = "Payment Reference No" },
            new FieldSchema { Key = "paymentDate", Label = "Payment Date", Type = "date" },
            new FieldSchema { Key = "advancePaymentId", Label = "Advance Payment Id" },
            new FieldSchema { Key = "paymentStatus", Label = "Payment Status", Type = "enum", Options = ["Unpaid", "Partial", "Paid"], DefaultValue = "Unpaid" },
            new FieldSchema { Key = "postingStatus", Label = "Posting Status", Type = "enum", Options = ["Draft", "Posted"], DefaultValue = "Draft" },
            new FieldSchema { Key = "journalReference", Label = "Journal Ref" }
        ],
        SearchFields = ["invoiceNo", "customer", "warehouse", "journalReference"],
        FilterFields = ["customer", "warehouse", "paymentStatus", "postingStatus"],
        SummaryMetrics =
        [
            new SummaryMetric { Key = "total", Label = "Total", Type = "count" },
            new SummaryMetric { Key = "draft", Label = "Draft", Type = "count", Field = "postingStatus", Equals = "Draft" },
            new SummaryMetric { Key = "posted", Label = "Posted", Type = "count", Field = "postingStatus", Equals = "Posted" },
            new SummaryMetric { Key = "value", Label = "Value", Type = "sum", Field = "invoiceTotal" }
        ]
    };

    private static ModuleSchema Product(string moduleId, string title) => new()
    {
        Id = moduleId,
        Title = title,
        Description = "Product catalog and pricing administration.",
        StorageFile = "products.json",
        Fields =
        [
            new FieldSchema { Key = "sku", Label = "SKU", Required = true },
            new FieldSchema { Key = "name", Label = "Product Name", Required = true },
            new FieldSchema { Key = "category", Label = "Category" },
            new FieldSchema { Key = "brand", Label = "Brand" },
            new FieldSchema { Key = "unit", Label = "Unit" },
            new FieldSchema { Key = "costPrice", Label = "Cost Price", Type = "currency" },
            new FieldSchema { Key = "salePrice", Label = "Sale Price", Type = "currency" },
            new FieldSchema { Key = "stock", Label = "Stock", Type = "number" },
            new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Active", "Inactive"], DefaultValue = "Active" }
        ],
        SearchFields = ["sku", "name", "category", "brand"],
        FilterFields = ["category", "brand", "unit", "status"],
        SummaryMetrics =
        [
            new SummaryMetric { Key = "total", Label = "Total", Type = "count" },
            new SummaryMetric { Key = "active", Label = "Active", Type = "count", Field = "status", Equals = "Active" },
            new SummaryMetric { Key = "stock", Label = "Stock", Type = "sum", Field = "stock" }
        ]
    };

    private static ModuleSchema Stock(string moduleId, string title) => new()
    {
        Id = moduleId,
        Title = title,
        Description = "Track inventory levels, locations, and movement.",
        StorageFile = moduleId.Equals("stock-adjustments", StringComparison.OrdinalIgnoreCase)
            ? "stock-adjustments.json"
            : moduleId.Equals("stock-transfers", StringComparison.OrdinalIgnoreCase)
                ? "stock-transfers.json"
                : moduleId.Equals("stock-locations", StringComparison.OrdinalIgnoreCase)
                    ? "stock-locations.json"
                    : "stock-levels.json",
        Fields =
        moduleId.Equals("stock-adjustments", StringComparison.OrdinalIgnoreCase)
            ?
            [
                new FieldSchema { Key = "adjustmentNo", Label = "Adjustment No", Required = true },
                new FieldSchema { Key = "adjustmentDate", Label = "Date", Type = "date", Required = true },
                new FieldSchema { Key = "location", Label = "Location", Required = true },
                new FieldSchema { Key = "adjustmentType", Label = "Type", Required = true },
                new FieldSchema { Key = "referenceNo", Label = "Reference No" },
                new FieldSchema { Key = "sku", Label = "SKU" },
                new FieldSchema { Key = "productName", Label = "Product" },
                new FieldSchema { Key = "currentQty", Label = "Current Qty", Type = "number" },
                new FieldSchema { Key = "adjustedQty", Label = "Adjusted Qty", Type = "number" },
                new FieldSchema { Key = "differenceQty", Label = "Difference", Type = "number" },
                new FieldSchema { Key = "lineItemsCount", Label = "Items", Type = "number" },
                new FieldSchema { Key = "totalAdjustment", Label = "Total Adjustment", Type = "number" },
                new FieldSchema { Key = "postingStatus", Label = "Posting Status", Type = "enum", Options = ["Draft", "Posted"], DefaultValue = "Posted" },
                new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Draft", "Completed", "Cancelled"], DefaultValue = "Completed" },
                new FieldSchema { Key = "reason", Label = "Reason", Type = "textarea" },
                new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
            ]
            : moduleId.Equals("stock-transfers", StringComparison.OrdinalIgnoreCase)
                ?
                [
                    new FieldSchema { Key = "transferNo", Label = "Transfer No", Required = true },
                    new FieldSchema { Key = "transferDate", Label = "Date", Type = "date", Required = true },
                    new FieldSchema { Key = "expectedDate", Label = "Expected Date", Type = "date" },
                    new FieldSchema { Key = "fromLocation", Label = "From Location", Required = true },
                    new FieldSchema { Key = "toLocation", Label = "To Location", Required = true },
                    new FieldSchema { Key = "shippingCharges", Label = "Shipping Charges", Type = "currency", DefaultValue = "0" },
                    new FieldSchema { Key = "sku", Label = "SKU" },
                    new FieldSchema { Key = "productName", Label = "Product" },
                    new FieldSchema { Key = "availableQty", Label = "Available Qty", Type = "number" },
                    new FieldSchema { Key = "transferQty", Label = "Transfer Qty", Type = "number" },
                    new FieldSchema { Key = "lineItemsCount", Label = "Items", Type = "number" },
                    new FieldSchema { Key = "postingStatus", Label = "Posting Status", Type = "enum", Options = ["Draft", "Posted"], DefaultValue = "Posted" },
                    new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Draft", "Completed", "Cancelled"], DefaultValue = "Completed" },
                    new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
                ]
                : moduleId.Equals("stock-locations", StringComparison.OrdinalIgnoreCase)
                    ?
                    [
                        new FieldSchema { Key = "locationCode", Label = "Code", Required = true },
                        new FieldSchema { Key = "locationName", Label = "Location Name", Required = true },
                        new FieldSchema { Key = "manager", Label = "Manager" },
                        new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Active", "Inactive"], DefaultValue = "Active" },
                        new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
                    ]
                    :
                    [
                        new FieldSchema { Key = "sku", Label = "SKU", Required = true },
                        new FieldSchema { Key = "productName", Label = "Product Name", Required = true },
                        new FieldSchema { Key = "category", Label = "Category" },
                        new FieldSchema { Key = "unit", Label = "Unit" },
                        new FieldSchema { Key = "location", Label = "Location", Required = true },
                        new FieldSchema { Key = "quantity", Label = "Quantity", Type = "number", Required = true },
                        new FieldSchema { Key = "costPrice", Label = "Cost Price", Type = "currency", DefaultValue = "0" },
                        new FieldSchema { Key = "value", Label = "Value", Type = "currency", DefaultValue = "0" },
                        new FieldSchema { Key = "minimumLevel", Label = "Minimum Level", Type = "number", DefaultValue = "0" },
                        new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Normal", "Low", "Out of Stock"], DefaultValue = "Normal" },
                        new FieldSchema { Key = "lastUpdated", Label = "Last Updated", Type = "date" }
                    ],
        SearchFields = moduleId.Equals("stock-adjustments", StringComparison.OrdinalIgnoreCase)
            ? ["adjustmentNo", "referenceNo", "productName", "sku"]
            : moduleId.Equals("stock-transfers", StringComparison.OrdinalIgnoreCase)
                ? ["transferNo", "productName", "sku"]
                : ["sku", "productName", "location"],
        FilterFields = moduleId.Equals("stock-adjustments", StringComparison.OrdinalIgnoreCase)
            ? ["location", "adjustmentType", "postingStatus", "status"]
            : moduleId.Equals("stock-transfers", StringComparison.OrdinalIgnoreCase)
                ? ["fromLocation", "toLocation", "postingStatus", "status"]
                : ["location", "status"],
        SummaryMetrics = moduleId.Equals("stock-adjustments", StringComparison.OrdinalIgnoreCase)
            ?
            [
                new SummaryMetric { Key = "total", Label = "Total", Type = "count" },
                new SummaryMetric { Key = "posted", Label = "Posted", Type = "count", Field = "postingStatus", Equals = "Posted" },
                new SummaryMetric { Key = "qty", Label = "Adjusted Qty", Type = "sum", Field = "totalAdjustment" }
            ]
            : moduleId.Equals("stock-transfers", StringComparison.OrdinalIgnoreCase)
                ?
                [
                    new SummaryMetric { Key = "total", Label = "Total", Type = "count" },
                    new SummaryMetric { Key = "posted", Label = "Posted", Type = "count", Field = "postingStatus", Equals = "Posted" },
                    new SummaryMetric { Key = "qty", Label = "Transfer Qty", Type = "sum", Field = "transferQty" }
                ]
                :
                [
                    new SummaryMetric { Key = "items", Label = "Items", Type = "count" },
                    new SummaryMetric { Key = "qty", Label = "Total Qty", Type = "sum", Field = "quantity" },
                    new SummaryMetric { Key = "low", Label = "Low Stock", Type = "count", Field = "status", Equals = "Low" }
                ]
    };

    private static ModuleSchema TaxSchedules(string moduleId, string title) => new()
    {
        Id = moduleId,
        Title = title,
        Description = "Configure GST and ADT rates by schedule.",
        StorageFile = "tax-schedules.json",
        Fields = []
    };

    private static ModuleSchema PaymentSupervision(string moduleId, string title) => new()
    {
        Id = moduleId,
        Title = title,
        Description = "Review, approve, or reject pending sale and purchase payments.",
        StorageFile = "document-payments.json",
        Fields = []
    };

    private static ModuleSchema Finance(string moduleId, string title)
    {
        var file = moduleId.Contains("expense", StringComparison.OrdinalIgnoreCase)
            ? "expenses.json"
            : moduleId.Contains("loan", StringComparison.OrdinalIgnoreCase)
                ? "loans.json"
                : moduleId.Contains("advance", StringComparison.OrdinalIgnoreCase)
                    ? "advance-payments.json"
                    : moduleId.Contains("batch", StringComparison.OrdinalIgnoreCase)
                        ? "batch-payments.json"
                        : "payments.json";

        return new ModuleSchema
        {
            Id = moduleId,
            Title = title,
            Description = "Handle operational payments, expenses, advances, and loans.",
            StorageFile = file,
            Fields =
            [
                new FieldSchema { Key = "referenceNo", Label = "Reference No", Required = true },
                new FieldSchema { Key = "date", Label = "Date", Type = "date", Required = true },
                new FieldSchema { Key = "party", Label = "Contact / Party" },
                new FieldSchema { Key = "category", Label = "Category" },
                new FieldSchema { Key = "paymentMethod", Label = "Payment Method", Type = "enum", Options = ["Cash", "Bank", "Card", "Mobile Wallet"], DefaultValue = "Cash" },
                new FieldSchema { Key = "amount", Label = "Amount", Type = "currency", Required = true },
                new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Draft", "Approved", "Paid", "Closed"], DefaultValue = "Draft" },
                new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
            ],
            SearchFields = ["referenceNo", "party", "category"],
            FilterFields = ["category", "paymentMethod", "status"],
            SummaryMetrics =
            [
                new SummaryMetric { Key = "total", Label = "Total", Type = "count" },
                new SummaryMetric { Key = "amount", Label = "Amount", Type = "sum", Field = "amount" },
                new SummaryMetric { Key = "paid", Label = "Paid", Type = "count", Field = "status", Equals = "Paid" }
            ]
        };
    }

    private static ModuleSchema Accounting(string moduleId, string title)
    {
        var reportMode = moduleId.Contains("reports", StringComparison.OrdinalIgnoreCase);
        if (reportMode)
        {
            return new ModuleSchema
            {
                Id = moduleId,
                Title = title,
                Description = "Accounting report runs and snapshots.",
                StorageFile = "accounting-reports.json",
                Fields =
                [
                    new FieldSchema { Key = "reportName", Label = "Report", Required = true },
                    new FieldSchema { Key = "fromDate", Label = "From Date", Type = "date" },
                    new FieldSchema { Key = "toDate", Label = "To Date", Type = "date" },
                    new FieldSchema { Key = "generatedOn", Label = "Generated On", Type = "datetime" },
                    new FieldSchema { Key = "generatedBy", Label = "Generated By" },
                    new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
                ],
                SearchFields = ["reportName", "generatedBy"],
                FilterFields = ["reportName"],
                SummaryMetrics =
                [
                    new SummaryMetric { Key = "total", Label = "Runs", Type = "count" }
                ]
            };
        }

        var file = moduleId.Contains("voucher", StringComparison.OrdinalIgnoreCase)
            ? "journal-vouchers.json"
            : moduleId.Contains("account-transfer", StringComparison.OrdinalIgnoreCase)
                ? "account-transfers.json"
                : moduleId.Contains("account-deposit", StringComparison.OrdinalIgnoreCase)
                    ? "account-deposits.json"
                    : moduleId.Contains("fiscal", StringComparison.OrdinalIgnoreCase)
                        ? "fiscal-years.json"
                        : moduleId.Contains("tax", StringComparison.OrdinalIgnoreCase)
                            ? "tax-schedules.json"
                            : moduleId.Contains("payment-account", StringComparison.OrdinalIgnoreCase)
                                ? "payment-accounts.json"
                                : moduleId.Contains("chart", StringComparison.OrdinalIgnoreCase)
                                    ? "chart-of-accounts.json"
                                    : "accounting.json";

        return new ModuleSchema
        {
            Id = moduleId,
            Title = title,
            Description = "General ledger setup and accounting operations.",
            StorageFile = file,
            Fields =
            [
                new FieldSchema { Key = "referenceNo", Label = "Reference No", Required = true },
                new FieldSchema { Key = "date", Label = "Date", Type = "date", Required = true },
                new FieldSchema { Key = "debitAccount", Label = "Debit Account" },
                new FieldSchema { Key = "creditAccount", Label = "Credit Account" },
                new FieldSchema { Key = "amount", Label = "Amount", Type = "currency", Required = true },
                new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Draft", "Posted", "Closed"], DefaultValue = "Draft" },
                new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
            ],
            SearchFields = ["referenceNo", "debitAccount", "creditAccount"],
            FilterFields = ["status"],
            SummaryMetrics =
            [
                new SummaryMetric { Key = "total", Label = "Total", Type = "count" },
                new SummaryMetric { Key = "amount", Label = "Amount", Type = "sum", Field = "amount" },
                new SummaryMetric { Key = "posted", Label = "Posted", Type = "count", Field = "status", Equals = "Posted" }
            ]
        };
    }

    private static ModuleSchema Reports(string moduleId, string title) => new()
    {
        Id = moduleId,
        Title = title,
        Description = "Operational report criteria and saved outputs.",
        StorageFile = $"{moduleId}.json",
        Fields =
        [
            new FieldSchema { Key = "reportName", Label = "Report Name", Required = true },
            new FieldSchema { Key = "fromDate", Label = "From Date", Type = "date" },
            new FieldSchema { Key = "toDate", Label = "To Date", Type = "date" },
            new FieldSchema { Key = "groupBy", Label = "Group By", Type = "enum", Options = ["Summary", "Customer", "Supplier", "Product", "Date"], DefaultValue = "Summary" },
            new FieldSchema { Key = "totalValue", Label = "Total Value", Type = "currency" },
            new FieldSchema { Key = "generatedOn", Label = "Generated On", Type = "datetime" },
            new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
        ],
        SearchFields = ["reportName", "groupBy"],
        FilterFields = ["groupBy"],
        SummaryMetrics =
        [
            new SummaryMetric { Key = "total", Label = "Total", Type = "count" },
            new SummaryMetric { Key = "value", Label = "Value", Type = "sum", Field = "totalValue" }
        ]
    };

    private static ModuleSchema Administration(string moduleId, string title)
    {
        var file = moduleId.Contains("user", StringComparison.OrdinalIgnoreCase)
            ? "admin-users.json"
            : moduleId.Contains("role", StringComparison.OrdinalIgnoreCase)
                ? "admin-roles.json"
                : moduleId.Contains("permission", StringComparison.OrdinalIgnoreCase)
                    ? "admin-permissions.json"
                    : moduleId.Contains("company", StringComparison.OrdinalIgnoreCase)
                        ? "admin-company-settings.json"
                        : moduleId.Contains("prefix", StringComparison.OrdinalIgnoreCase)
                            ? "admin-prefix-setup.json"
                            : moduleId.Contains("notification", StringComparison.OrdinalIgnoreCase)
                                ? "admin-notifications.json"
                                : moduleId.Contains("invoice-template", StringComparison.OrdinalIgnoreCase)
                                    ? "admin-invoice-templates.json"
                                    : moduleId.Contains("backup", StringComparison.OrdinalIgnoreCase)
                                        ? "admin-backups.json"
                                        : moduleId.Contains("log", StringComparison.OrdinalIgnoreCase)
                                            ? "admin-logs.json"
                                            : "admin-settings.json";

        return new ModuleSchema
        {
            Id = moduleId,
            Title = title,
            Description = "System administration settings and user governance.",
            StorageFile = file,
            Fields =
            [
                new FieldSchema { Key = "code", Label = "Code", Required = true },
                new FieldSchema { Key = "name", Label = "Name", Required = true },
                new FieldSchema { Key = "category", Label = "Category" },
                new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Active", "Inactive"], DefaultValue = "Active" },
                new FieldSchema { Key = "updatedOn", Label = "Updated On", Type = "datetime" },
                new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
            ],
            SearchFields = ["code", "name", "category"],
            FilterFields = ["category", "status"],
            SummaryMetrics =
            [
                new SummaryMetric { Key = "total", Label = "Total", Type = "count" },
                new SummaryMetric { Key = "active", Label = "Active", Type = "count", Field = "status", Equals = "Active" }
            ]
        };
    }

    private static ModuleSchema Dashboard(string moduleId, string title) => new()
    {
        Id = moduleId,
        Title = title,
        Description = "Store periodic KPI snapshots for management overview.",
        StorageFile = "dashboard.json",
        Fields =
        [
            new FieldSchema { Key = "snapshotDate", Label = "Snapshot Date", Type = "date", Required = true },
            new FieldSchema { Key = "sales", Label = "Sales", Type = "currency" },
            new FieldSchema { Key = "purchases", Label = "Purchases", Type = "currency" },
            new FieldSchema { Key = "receivable", Label = "Receivable", Type = "currency" },
            new FieldSchema { Key = "payable", Label = "Payable", Type = "currency" },
            new FieldSchema { Key = "stockValue", Label = "Stock Value", Type = "currency" },
            new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
        ],
        SearchFields = ["snapshotDate"],
        FilterFields = ["snapshotDate"],
        SummaryMetrics =
        [
            new SummaryMetric { Key = "snapshots", Label = "Snapshots", Type = "count" },
            new SummaryMetric { Key = "sales", Label = "Sales", Type = "sum", Field = "sales" },
            new SummaryMetric { Key = "purchases", Label = "Purchases", Type = "sum", Field = "purchases" }
        ]
    };

    private static ModuleSchema Generic(string moduleId, string title) => new()
    {
        Id = moduleId,
        Title = title,
        Description = "General module data management screen.",
        StorageFile = $"{moduleId}.json",
        Fields =
        [
            new FieldSchema { Key = "code", Label = "Code", Required = true },
            new FieldSchema { Key = "name", Label = "Name", Required = true },
            new FieldSchema { Key = "status", Label = "Status", Type = "enum", Options = ["Active", "Inactive"], DefaultValue = "Active" },
            new FieldSchema { Key = "notes", Label = "Notes", Type = "textarea" }
        ],
        SearchFields = ["code", "name"],
        FilterFields = ["status"],
        SummaryMetrics =
        [
            new SummaryMetric { Key = "total", Label = "Total", Type = "count" }
        ]
    };
}
