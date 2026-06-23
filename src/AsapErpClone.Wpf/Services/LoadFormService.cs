using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public static class LoadFormDeliveryStatuses
{
    public const string Pending = "Pending";

    public const string OnLoadForm = "On Load Form";

    public const string Delivered = "Delivered";
}

public sealed class LoadFormService
{
    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _lineStore;
    private readonly LoadFormInvoiceStore _invoiceStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly DeliveryStatusLookupService _deliveryStatusLookup;

    public LoadFormService(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        LoadFormInvoiceStore invoiceStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _invoiceStore = invoiceStore;
        _schemaCatalog = schemaCatalog;
        _deliveryStatusLookup = new DeliveryStatusLookupService(recordStore, schemaCatalog);
    }

    public DataRow? FindContactRow(string customerName)
    {
        if (string.IsNullOrWhiteSpace(customerName))
        {
            return null;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
        var table = _recordStore.Load(schema);
        return table.Rows.Cast<DataRow>()
            .FirstOrDefault(row =>
                ReadRowText(row, "contactName").Equals(customerName, StringComparison.OrdinalIgnoreCase) ||
                ReadRowText(row, "businessName").Equals(customerName, StringComparison.OrdinalIgnoreCase));
    }

    public string GenerateNextLoadFormNo()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("load-forms", "Load Forms");
        var table = _recordStore.Load(schema);
        return GenerateNextDocumentNumber(table, "loadFormNo", "LF");
    }

    public List<LoadFormSummaryOption> GetOpenLoadForms(string? excludeLoadFormNo = null)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("load-forms", "Load Forms");
        var table = _recordStore.Load(schema);
        var options = new List<LoadFormSummaryOption>();

        foreach (DataRow row in table.Rows)
        {
            var loadFormNo = ReadRowText(row, "loadFormNo");
            if (string.IsNullOrWhiteSpace(loadFormNo))
            {
                continue;
            }

            if (excludeLoadFormNo is not null &&
                loadFormNo.Equals(excludeLoadFormNo, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var status = ReadRowText(row, "status", "Open");
            if (!status.Equals("Open", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            options.Add(new LoadFormSummaryOption
            {
                LoadFormNo = loadFormNo,
                LoadFormDate = ReadRowText(row, "loadFormDate"),
                CustomerSummary = ReadRowText(row, "customer"),
                InvoiceCount = ReadRowText(row, "invoiceCount", "0"),
                TotalAmount = ReadDecimal(row, "totalAmount")
            });
        }

        return options
            .OrderByDescending(item => item.LoadFormDate, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(item => item.LoadFormNo, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public Dictionary<string, string>? LoadLoadFormHeader(string loadFormNo)
    {
        if (string.IsNullOrWhiteSpace(loadFormNo))
        {
            return null;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("load-forms", "Load Forms");
        var table = _recordStore.Load(schema);
        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(item => ReadRowText(item, "loadFormNo").Equals(loadFormNo, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return null;
        }

        return schema.Fields.ToDictionary(
            field => field.Key,
            field => row.Table.Columns.Contains(field.Key)
                ? row[field.Key]?.ToString() ?? string.Empty
                : string.Empty,
            StringComparer.OrdinalIgnoreCase);
    }

    public List<LoadFormPendingInvoiceRow> GetPendingInvoicesForCustomer(
        string customerName,
        string? currentLoadFormNo,
        IReadOnlyCollection<string> alreadySelectedInvoiceNos)
    {
        if (string.IsNullOrWhiteSpace(customerName))
        {
            return [];
        }

        var assigned = _invoiceStore.LoadAssignedInvoiceNumbers(currentLoadFormNo);
        var selected = alreadySelectedInvoiceNos
            .Where(invoiceNo => !string.IsNullOrWhiteSpace(invoiceNo))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var salesTable = _recordStore.Load(salesSchema);
        var rows = new List<LoadFormPendingInvoiceRow>();

        foreach (DataRow row in salesTable.Rows)
        {
            var invoiceCustomer = ReadRowText(row, "customer");
            if (!invoiceCustomer.Equals(customerName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var invoiceNo = ReadRowText(row, "invoiceNo");
            if (string.IsNullOrWhiteSpace(invoiceNo) ||
                selected.Contains(invoiceNo) ||
                assigned.Contains(invoiceNo))
            {
                continue;
            }

            if (!IsPendingDelivery(row))
            {
                continue;
            }

            if (!IsPostedInvoice(row))
            {
                continue;
            }

            var contactRow = FindContactRow(invoiceCustomer);
            var storeName = contactRow is null
                ? invoiceCustomer
                : FirstNonEmpty(ReadRowText(contactRow, "businessName"), ReadRowText(contactRow, "contactName"));
            var lines = _lineStore.Load("sales-lines.json", invoiceNo);
            rows.Add(new LoadFormPendingInvoiceRow
            {
                InvoiceNo = invoiceNo,
                Customer = invoiceCustomer,
                StoreName = storeName,
                InvoiceDate = ReadRowText(row, "invoiceDate"),
                DeliveryStatus = NormalizeDeliveryStatus(ReadRowText(row, "deliveryStatus")),
                OrderBooker = ReadRowText(row, "salesRep"),
                IssuedUnits = lines.Sum(DocumentLineQuantityHelper.GetBaseQuantity),
                InvoiceAmount = ReadDecimal(row, "invoiceTotal")
            });
        }

        return rows
            .OrderByDescending(item => item.InvoiceDate, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(item => item.InvoiceNo, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public LoadFormInvoiceEntry BuildInvoiceEntry(string invoiceNo)
    {
        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var salesTable = _recordStore.Load(salesSchema);
        var row = salesTable.Rows.Cast<DataRow>()
            .FirstOrDefault(item => ReadRowText(item, "invoiceNo").Equals(invoiceNo, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            throw new InvalidOperationException($"Invoice {invoiceNo} was not found.");
        }

        var lines = _lineStore.Load("sales-lines.json", invoiceNo);
        var issuedUnits = lines.Sum(DocumentLineQuantityHelper.GetBaseQuantity);
        var issuedBoxes = lines.Sum(GetBoxQuantity);
        var issuedCartons = lines.Sum(GetCartonQuantity);
        var contactRow = FindContactRow(ReadRowText(row, "customer"));
        var storeName = contactRow is null
            ? ReadRowText(row, "customer")
            : FirstNonEmpty(ReadRowText(contactRow, "businessName"), ReadRowText(contactRow, "contactName"));

        return new LoadFormInvoiceEntry
        {
            InvoiceNo = invoiceNo,
            Customer = ReadRowText(row, "customer"),
            StoreName = storeName,
            OrderBooker = ReadRowText(row, "salesRep"),
            Status = "Open",
            DeliveryStatus = NormalizeDeliveryStatus(ReadRowText(row, "deliveryStatus")),
            IssuedUnits = issuedUnits,
            IssuedBoxes = issuedBoxes,
            IssuedCartons = issuedCartons,
            IssuedFreeUnits = 0,
            ReturnedUnits = 0,
            ReturnedBoxes = 0,
            ReturnedCartons = 0,
            SalesUnits = issuedUnits,
            SalesBoxes = issuedBoxes,
            SalesCartons = issuedCartons,
            InvoiceAmount = ReadDecimal(row, "invoiceTotal")
        };
    }

    public List<LoadFormSkuSummaryRow> BuildSkuSummary(IEnumerable<string> invoiceNumbers)
    {
        var productLookup = BuildProductLookup();
        var summary = new Dictionary<string, LoadFormSkuSummaryRow>(StringComparer.OrdinalIgnoreCase);

        foreach (var invoiceNo in invoiceNumbers.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var line in _lineStore.Load("sales-lines.json", invoiceNo))
            {
                var key = BuildSkuKey(line);
                if (!summary.TryGetValue(key, out var row))
                {
                    productLookup.TryGetValue(line.Sku, out var product);
                    row = new LoadFormSkuSummaryRow
                    {
                        Category = product?.Category ?? "GENERAL",
                        Sku = line.Sku,
                        ProductName = string.IsNullOrWhiteSpace(line.ProductName) ? line.Sku : line.ProductName,
                        ManufacturerCode = product?.Barcode ?? line.Sku
                    };
                    summary[key] = row;
                }

                row.IssuedUnits += DocumentLineQuantityHelper.GetBaseQuantity(line);
                row.IssuedBoxes += GetBoxQuantity(line);
                row.IssuedCartons += GetCartonQuantity(line);
                row.SaleUnits += DocumentLineQuantityHelper.GetBaseQuantity(line);
                row.SaleBoxes += GetBoxQuantity(line);
                row.SaleCartons += GetCartonQuantity(line);
            }
        }

        return summary.Values
            .OrderBy(item => item.Category, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.ProductName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public LoadFormPrintModel BuildPrintModel(
        IDictionary<string, string?> headerValues,
        IReadOnlyList<LoadFormInvoiceEntry> invoices,
        CompanyProfile company)
    {
        var printInvoices = invoices
            .Select(RefreshInvoiceMetricsForPrint)
            .ToList();
        var customers = invoices
            .Select(item => item.Customer)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var customersSummary = customers.Count == 0
            ? GetValue(headerValues, "customer")
            : string.Join(", ", customers);

        var loadFormNo = GetValue(headerValues, "loadFormNo");
        var loadFormDateDisplay = FormatDisplayDate(GetValue(headerValues, "loadFormDate"));
        var pjpName = GetValue(headerValues, "pjpName");
        var customerSections = BuildCustomerSections(printInvoices);

        return new LoadFormPrintModel
        {
            LoadFormNo = loadFormNo,
            Status = GetValue(headerValues, "status", "Open"),
            Customer = customersSummary,
            CustomersSummary = customersSummary,
            CustomerCode = GetValue(headerValues, "customerCode"),
            CustomerAddress = string.Empty,
            CustomerMobile = string.Empty,
            Deliveryman = GetValue(headerValues, "deliveryman"),
            OrderBooker = GetValue(headerValues, "orderBooker"),
            PjpName = pjpName,
            LoadFormDateDisplay = loadFormDateDisplay,
            PrintDateDisplay = DateTime.Now.ToString("dddd, MMMM dd, yyyy h:mm tt", CultureInfo.InvariantCulture),
            CompanyName = company.CompanyName,
            CompanyAddress = company.Address,
            SkuSummary = BuildSkuSummary(printInvoices.Select(item => item.InvoiceNo)),
            Invoices = printInvoices,
            CustomerSections = customerSections
        };
    }

    private List<LoadFormPrintCustomerSection> BuildCustomerSections(IReadOnlyList<LoadFormInvoiceEntry> invoices)
    {
        return invoices
            .GroupBy(item => item.Customer, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var customerName = group.Key;
                var contactRow = FindContactRow(customerName);
                var invoiceList = group
                    .OrderBy(item => item.InvoiceNo, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                return new LoadFormPrintCustomerSection
                {
                    CustomerName = customerName,
                    CustomerCode = contactRow is null ? string.Empty : ReadRowText(contactRow, "contactCode"),
                    CustomerAddress = FormatContactAddress(contactRow),
                    CustomerMobile = contactRow is null ? string.Empty : ReadRowText(contactRow, "mobile"),
                    SkuSummary = BuildSkuSummary(invoiceList.Select(item => item.InvoiceNo)),
                    Invoices = invoiceList,
                    InvoiceSections = invoiceList
                        .Select(invoice => new LoadFormPrintInvoiceSection
                        {
                            Invoice = invoice,
                            SkuSummary = BuildSkuSummary([invoice.InvoiceNo])
                        })
                        .ToList()
                };
            })
            .ToList();
    }

    private static string FormatContactAddress(DataRow? row)
    {
        if (row is null)
        {
            return string.Empty;
        }

        var parts = new[]
            {
                ReadRowText(row, "billingAddress"),
                ReadRowText(row, "city"),
                ReadRowText(row, "province")
            }
            .Where(part => !string.IsNullOrWhiteSpace(part));
        return string.Join(", ", parts);
    }

    public void SyncInvoiceDeliveryStatuses(
        string loadFormNo,
        IReadOnlyCollection<string> previousInvoiceNos,
        IReadOnlyCollection<string> newInvoiceNos,
        string loadFormStatus)
    {
        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var salesTable = _recordStore.Load(salesSchema);
        EnsureSalesDeliveryColumns(salesTable);

        var previous = previousInvoiceNos
            .Where(invoiceNo => !string.IsNullOrWhiteSpace(invoiceNo))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var current = newInvoiceNos
            .Where(invoiceNo => !string.IsNullOrWhiteSpace(invoiceNo))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = previous.Except(current, StringComparer.OrdinalIgnoreCase).ToList();
        var addedOrKept = current.ToList();
        var isClosed = loadFormStatus.Equals("Closed", StringComparison.OrdinalIgnoreCase);
        var pendingStatus = _deliveryStatusLookup.ResolveSystemStatusName(DeliveryStatusSystemTags.Pending)
            ?? LoadFormDeliveryStatuses.Pending;
        var onLoadFormStatus = _deliveryStatusLookup.ResolveSystemStatusName(DeliveryStatusSystemTags.OnLoadForm)
            ?? LoadFormDeliveryStatuses.OnLoadForm;
        var deliveredStatus = _deliveryStatusLookup.ResolveSystemStatusName(DeliveryStatusSystemTags.Delivered)
            ?? LoadFormDeliveryStatuses.Delivered;
        var targetStatus = isClosed ? deliveredStatus : onLoadFormStatus;

        foreach (var invoiceNo in removed)
        {
            UpdateSalesInvoiceDeliveryRow(salesTable, invoiceNo, pendingStatus, string.Empty);
        }

        foreach (var invoiceNo in addedOrKept)
        {
            UpdateSalesInvoiceDeliveryRow(salesTable, invoiceNo, targetStatus, loadFormNo);
        }

        _recordStore.Save(salesSchema, salesTable);
    }

    public void ResetInvoicesForDeletedLoadForm(string loadFormNo)
    {
        var invoiceNos = _invoiceStore.Load(loadFormNo)
            .Select(entry => entry.InvoiceNo)
            .Where(invoiceNo => !string.IsNullOrWhiteSpace(invoiceNo))
            .ToList();
        if (invoiceNos.Count == 0)
        {
            return;
        }

        SyncInvoiceDeliveryStatuses(loadFormNo, invoiceNos, [], LoadFormDeliveryStatuses.Pending);
    }

    public static string BuildCustomersSummary(IEnumerable<LoadFormInvoiceEntry> invoices)
    {
        return string.Join(", ", invoices
            .Select(item => item.Customer)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
    }

    public static string BuildCustomerCodesSummary(LoadFormService service, IEnumerable<LoadFormInvoiceEntry> invoices)
    {
        return string.Join(", ", invoices
            .Select(item => item.Customer)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name =>
            {
                var row = service.FindContactRow(name);
                return row is null ? string.Empty : ReadRowText(row, "contactCode");
            })
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private static void UpdateSalesInvoiceDeliveryRow(
        DataTable salesTable,
        string invoiceNo,
        string deliveryStatus,
        string loadFormNo)
    {
        var row = salesTable.Rows.Cast<DataRow>()
            .FirstOrDefault(item => ReadRowText(item, "invoiceNo").Equals(invoiceNo, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return;
        }

        row["deliveryStatus"] = deliveryStatus;
        row["loadFormNo"] = loadFormNo;
    }

    private static void EnsureSalesDeliveryColumns(DataTable table)
    {
        if (!table.Columns.Contains("deliveryStatus"))
        {
            table.Columns.Add("deliveryStatus", typeof(string));
        }

        if (!table.Columns.Contains("loadFormNo"))
        {
            table.Columns.Add("loadFormNo", typeof(string));
        }
    }

    private bool IsPendingDelivery(DataRow row)
    {
        var status = NormalizeDeliveryStatus(ReadRowText(row, "deliveryStatus"));
        return _deliveryStatusLookup.IsEligibleForLoadForm(status);
    }

    private static bool IsPostedInvoice(DataRow row)
    {
        var postingStatus = ReadRowText(row, "postingStatus", "Draft");
        if (postingStatus.Equals("Posted", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return row.Table.Columns.Contains("journalReference") &&
               !string.IsNullOrWhiteSpace(ReadRowText(row, "journalReference"));
    }

    private static string NormalizeDeliveryStatus(string value) =>
        string.IsNullOrWhiteSpace(value) ? LoadFormDeliveryStatuses.Pending : value.Trim();

    private LoadFormInvoiceEntry RefreshInvoiceMetricsForPrint(LoadFormInvoiceEntry source)
    {
        var clone = new LoadFormInvoiceEntry
        {
            LoadFormNo = source.LoadFormNo,
            LineNo = source.LineNo,
            InvoiceNo = source.InvoiceNo,
            Customer = source.Customer,
            StoreName = source.StoreName,
            OrderBooker = source.OrderBooker,
            Status = source.Status,
            DeliveryStatus = source.DeliveryStatus,
            IssuedFreeUnits = source.IssuedFreeUnits,
            ReturnedUnits = source.ReturnedUnits,
            ReturnedBoxes = source.ReturnedBoxes,
            ReturnedCartons = source.ReturnedCartons,
            InvoiceAmount = source.InvoiceAmount
        };

        var lines = _lineStore.Load("sales-lines.json", source.InvoiceNo);
        if (lines.Count == 0)
        {
            clone.IssuedUnits = source.IssuedUnits;
            clone.IssuedBoxes = source.IssuedBoxes;
            clone.IssuedCartons = source.IssuedCartons;
            clone.SalesUnits = source.SalesUnits;
            clone.SalesBoxes = source.SalesBoxes;
            clone.SalesCartons = source.SalesCartons;
            return clone;
        }

        clone.IssuedUnits = lines.Sum(DocumentLineQuantityHelper.GetBaseQuantity);
        clone.IssuedBoxes = lines.Sum(GetBoxQuantity);
        clone.IssuedCartons = lines.Sum(GetCartonQuantity);
        clone.SalesUnits = clone.IssuedUnits;
        clone.SalesBoxes = clone.IssuedBoxes;
        clone.SalesCartons = clone.IssuedCartons;
        return clone;
    }

    private Dictionary<string, ProductSummary> BuildProductLookup()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var table = _recordStore.Load(schema);
        var lookup = new Dictionary<string, ProductSummary>(StringComparer.OrdinalIgnoreCase);
        foreach (DataRow row in table.Rows)
        {
            var sku = ReadRowText(row, "sku");
            if (string.IsNullOrWhiteSpace(sku))
            {
                continue;
            }

            lookup[sku] = new ProductSummary
            {
                Category = ReadRowText(row, "category", "GENERAL"),
                Barcode = ReadRowText(row, "barcode")
            };
        }

        return lookup;
    }

    private static string BuildSkuKey(DocumentLine line)
    {
        if (!string.IsNullOrWhiteSpace(line.Sku))
        {
            return line.Sku.Trim();
        }

        return line.ProductName.Trim();
    }

    private static string GenerateNextDocumentNumber(DataTable table, string column, string prefix)
    {
        var max = 0;
        if (!table.Columns.Contains(column))
        {
            return $"{prefix}-{DateTime.Today:yyyy}-{1:0000}";
        }

        foreach (DataRow row in table.Rows)
        {
            var raw = row[column]?.ToString() ?? string.Empty;
            var digits = new string(raw.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            if (int.TryParse(digits, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
            {
                max = Math.Max(max, value);
            }
        }

        return $"{prefix}-{DateTime.Today:yyyy}-{(max + 1):0000}";
    }

    private static string GetValue(IDictionary<string, string?> values, string key, string fallback = "") =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;

    private static string FormatDisplayDate(string value)
    {
        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
        {
            return parsed.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture);
        }

        return string.IsNullOrWhiteSpace(value) ? DateTime.Today.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture) : value;
    }

    private static string ReadRowText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static decimal ReadDecimal(DataRow row, string column, decimal fallback = 0m)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        return decimal.TryParse(row[column]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;

    private static decimal GetBoxQuantity(DocumentLine line) =>
        UnitMatches(line.UnitName, "box") ? line.Quantity : 0m;

    private static decimal GetCartonQuantity(DocumentLine line) =>
        UnitMatches(line.UnitName, "carton", "ctn") ? line.Quantity : 0m;

    private static bool UnitMatches(string? unitName, params string[] keywords)
    {
        if (string.IsNullOrWhiteSpace(unitName))
        {
            return false;
        }

        return keywords.Any(keyword => unitName.Contains(keyword, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class ProductSummary
    {
        public string Category { get; init; } = "GENERAL";

        public string Barcode { get; init; } = string.Empty;
    }

    public sealed class LoadFormSummaryOption
    {
        public string LoadFormNo { get; init; } = string.Empty;

        public string LoadFormDate { get; init; } = string.Empty;

        public string CustomerSummary { get; init; } = string.Empty;

        public string InvoiceCount { get; init; } = "0";

        public decimal TotalAmount { get; init; }

        public string DisplayText =>
            $"{LoadFormNo} | {LoadFormDate} | {InvoiceCount} invoice(s) | {TotalAmount:0.00}";
    }
}
