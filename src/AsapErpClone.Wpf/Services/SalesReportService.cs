using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class SalesReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _lineStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public SalesReportService(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<string> LoadCustomerOptions()
    {
        var sales = LoadSalesTable();
        var customers = sales.Rows.Cast<DataRow>()
            .Select(row => ReadRowText(row, "customer"))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        customers.Insert(0, "All Customers");
        return customers;
    }

    public IReadOnlyList<SalesReportRow> BuildReport(SalesReportViewMode viewMode, SalesReportFilter filter)
    {
        var sales = LoadSalesTable();
        var refundedInvoices = LoadRefundedInvoiceNumbers();
        var invoices = sales.Rows.Cast<DataRow>()
            .Select(row => MapInvoiceRow(row, refundedInvoices))
            .Where(row => MatchesFilter(row, filter))
            .ToList();

        var gridSearch = filter.GridSearch?.Trim() ?? string.Empty;

        return viewMode switch
        {
            SalesReportViewMode.ByCustomer => ApplyGridSearch(
                BuildByCustomer(invoices),
                gridSearch),
            SalesReportViewMode.ByProduct => ApplyGridSearch(
                BuildByProduct(invoices, filter),
                gridSearch),
            SalesReportViewMode.Daily => ApplyGridSearch(
                BuildDaily(invoices),
                gridSearch),
            _ => ApplyGridSearch(
                invoices.OrderByDescending(row => row.InvoiceDate).ThenBy(row => row.InvoiceNo, StringComparer.OrdinalIgnoreCase).ToList(),
                gridSearch)
        };
    }

    private List<SalesReportRow> BuildByCustomer(IReadOnlyList<SalesReportRow> invoices)
    {
        return invoices
            .GroupBy(row => row.Customer, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var total = group.Sum(row => row.Total);
                var paid = group.Sum(row => row.Paid);
                return new SalesReportRow
                {
                    GroupKey = group.Key,
                    GroupLabel = group.Key,
                    Customer = group.Key,
                    InvoiceCount = group.Count(),
                    Total = total,
                    Paid = paid,
                    Balance = total - paid,
                    Status = $"{group.Count()} invoice(s)"
                };
            })
            .OrderByDescending(row => row.Total)
            .ThenBy(row => row.Customer, StringComparer.OrdinalIgnoreCase)
            .Select((row, index) =>
            {
                row.RowNo = index + 1;
                return row;
            })
            .ToList();
    }

    private List<SalesReportRow> BuildByProduct(IReadOnlyList<SalesReportRow> invoices, SalesReportFilter filter)
    {
        var allowedInvoices = invoices
            .Select(row => row.InvoiceNo)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var lines = _lineStore.LoadAll("sales-lines.json")
            .Where(line => allowedInvoices.Contains(line.DocumentNo))
            .ToList();

        return lines
            .GroupBy(line => string.IsNullOrWhiteSpace(line.Sku) ? line.ProductName : $"{line.Sku} | {line.ProductName}", StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var quantity = group.Sum(line => line.Quantity);
                var total = group.Sum(line => line.Quantity * line.UnitPrice);
                return new SalesReportRow
                {
                    GroupKey = group.Key,
                    GroupLabel = group.First().ProductName,
                    InvoiceNo = $"{group.Select(line => line.DocumentNo).Distinct(StringComparer.OrdinalIgnoreCase).Count()} invoice(s)",
                    Quantity = quantity,
                    Total = total,
                    Paid = 0,
                    Balance = 0,
                    Status = quantity.ToString("0.##", CultureInfo.InvariantCulture) + " qty"
                };
            })
            .OrderByDescending(row => row.Total)
            .ThenBy(row => row.GroupLabel, StringComparer.OrdinalIgnoreCase)
            .Select((row, index) =>
            {
                row.RowNo = index + 1;
                return row;
            })
            .ToList();
    }

    private List<SalesReportRow> BuildDaily(IReadOnlyList<SalesReportRow> invoices)
    {
        return invoices
            .GroupBy(row => row.InvoiceDate.Date)
            .OrderByDescending(group => group.Key)
            .Select(group =>
            {
                var total = group.Sum(row => row.Total);
                var paid = group.Sum(row => row.Paid);
                return new SalesReportRow
                {
                    GroupKey = group.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    GroupLabel = group.Key.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture),
                    DateDisplay = group.Key.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture),
                    InvoiceCount = group.Count(),
                    Total = total,
                    Paid = paid,
                    Balance = total - paid,
                    Status = $"{group.Count()} invoice(s)"
                };
            })
            .Select((row, index) =>
            {
                row.RowNo = index + 1;
                return row;
            })
            .ToList();
    }

    private static List<SalesReportRow> ApplyGridSearch(List<SalesReportRow> rows, string search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return rows.Select((row, index) =>
            {
                row.RowNo = index + 1;
                return row;
            }).ToList();
        }

        return rows
            .Where(row =>
                row.InvoiceNo.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Customer.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.GroupLabel.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Status.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.DateDisplay.Contains(search, StringComparison.OrdinalIgnoreCase))
            .Select((row, index) =>
            {
                row.RowNo = index + 1;
                return row;
            })
            .ToList();
    }

    private static bool MatchesFilter(SalesReportRow row, SalesReportFilter filter)
    {
        if (!filter.Customer.Equals("All Customers", StringComparison.OrdinalIgnoreCase) &&
            !row.Customer.Equals(filter.Customer, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!filter.PaymentStatus.Equals("All Status", StringComparison.OrdinalIgnoreCase) &&
            !row.Status.Equals(filter.PaymentStatus, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (filter.FromDate.HasValue && row.InvoiceDate.Date < filter.FromDate.Value.Date)
        {
            return false;
        }

        if (filter.ToDate.HasValue && row.InvoiceDate.Date > filter.ToDate.Value.Date)
        {
            return false;
        }

        return true;
    }

    private SalesReportRow MapInvoiceRow(DataRow row, HashSet<string> refundedInvoices)
    {
        var invoiceNo = ReadRowText(row, "invoiceNo");
        var total = ReadDecimal(row, "invoiceTotal");
        var paid = ReadDecimal(row, "paymentAmount");
        var balance = Math.Max(total - paid, 0);
        var paymentStatus = ReadRowText(row, "paymentStatus", "Unpaid");
        var status = refundedInvoices.Contains(invoiceNo)
            ? "Refunded"
            : paymentStatus;

        var invoiceDate = ReadDate(row, "invoiceDate") ?? DateTime.Today;

        return new SalesReportRow
        {
            InvoiceNo = invoiceNo,
            Customer = ReadRowText(row, "customer"),
            InvoiceDate = invoiceDate,
            DateDisplay = invoiceDate.ToString("dd-MMM-yyyy HH:mm:ss", CultureInfo.InvariantCulture),
            Total = total,
            Paid = paid,
            Balance = balance,
            Status = status
        };
    }

    private HashSet<string> LoadRefundedInvoiceNumbers()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        var table = _recordStore.Load(schema);
        return table.Rows.Cast<DataRow>()
            .Select(row => ReadRowText(row, "invoiceNo"))
            .Where(invoiceNo => !string.IsNullOrWhiteSpace(invoiceNo))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private DataTable LoadSalesTable()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        return _recordStore.Load(schema);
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

    private static decimal ReadDecimal(DataRow row, string column)
    {
        var text = ReadRowText(row, column);
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }

    private static DateTime? ReadDate(DataRow row, string column)
    {
        var text = ReadRowText(row, column);
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
            ? date
            : null;
    }
}
