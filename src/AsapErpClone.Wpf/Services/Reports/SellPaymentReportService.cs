using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services.Reports;

public sealed class SellPaymentReportService
{
    private static readonly Regex PaymentNoteRegex = new(
        @"Payment\s+(?<amount>[\d,]+\.?\d*)\s+(?:approved|recorded)\s+on\s+(?<date>\d{4}-\d{2}-\d{2})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ReportLookupService _lookup;
    private readonly DocumentPaymentStore _paymentStore;

    public SellPaymentReportService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        ReportLookupService lookup,
        DocumentPaymentStore? paymentStore = null)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _lookup = lookup;
        _paymentStore = paymentStore ?? new DocumentPaymentStore();
    }

    public ReportTableResult Build(DateRangeFilter filter)
    {
        filter = ReportFilterHelper.WithResolvedDates(filter);
        var contacts = _lookup.LoadContactDirectory();
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales");
        var salesRows = _recordStore.Load(schema).Rows.Cast<DataRow>()
            .Where(ReportDataHelper.IsPosted)
            .ToDictionary(
                row => ReportDataHelper.ReadText(row, "invoiceNo"),
                row => row,
                StringComparer.OrdinalIgnoreCase);

        var rows = new List<ReportTableRow>();
        var coveredInvoices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var payment in _paymentStore.LoadAll()
                     .Where(item =>
                         item.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase) &&
                         item.DocumentType.Equals(DocumentPaymentStore.SaleDocumentType, StringComparison.OrdinalIgnoreCase)))
        {
            if (!salesRows.TryGetValue(payment.DocumentNo, out var invoiceRow))
            {
                continue;
            }

            var customer = ReportDataHelper.ReadText(invoiceRow, "customer");
            var location = ReportDataHelper.ReadText(invoiceRow, "warehouse");
            contacts.TryGetValue(customer, out var contact);

            if (!ReportFilterHelper.MatchesOption(filter.OptionOne, customer, "All") ||
                !ReportFilterHelper.MatchesOption(filter.OptionTwo, location, "All Locations") ||
                !ReportFilterHelper.MatchesOption(filter.OptionFour, contact?.Manager ?? string.Empty, "All") ||
                !ReportFilterHelper.InDateRange(payment.PaymentDate, filter) ||
                !ReportFilterHelper.MatchesOption(filter.OptionThree, payment.PaymentMethod, "All"))
            {
                continue;
            }

            coveredInvoices.Add(payment.DocumentNo);
            rows.Add(CreatePaymentRow(
                payment.DocumentNo,
                customer,
                contact,
                string.IsNullOrWhiteSpace(payment.DisplayReference) ? payment.PaymentId : payment.DisplayReference,
                payment.PaymentMethod,
                payment.PaymentAccount,
                payment.PaymentDate,
                payment.Amount));
        }

        foreach (DataRow row in salesRows.Values)
        {
            var customer = ReportDataHelper.ReadText(row, "customer");
            var location = ReportDataHelper.ReadText(row, "warehouse");
            var invoiceNo = ReportDataHelper.ReadText(row, "invoiceNo");
            contacts.TryGetValue(customer, out var contact);

            if (!ReportFilterHelper.MatchesOption(filter.OptionOne, customer, "All") ||
                !ReportFilterHelper.MatchesOption(filter.OptionTwo, location, "All Locations") ||
                !ReportFilterHelper.MatchesOption(filter.OptionFour, contact?.Manager ?? string.Empty, "All"))
            {
                continue;
            }

            if (coveredInvoices.Contains(invoiceNo))
            {
                continue;
            }

            var paymentAmount = ReportDataHelper.ReadDecimal(row, "paymentAmount");
            if (paymentAmount > 0)
            {
                var paymentDate = ReportDataHelper.ReadDate(row, "paymentDate") ??
                                  ReportDataHelper.ReadDate(row, "invoiceDate") ?? DateTime.Today;
                if (ReportFilterHelper.InDateRange(paymentDate, filter) &&
                    ReportFilterHelper.MatchesOption(filter.OptionThree, ReportDataHelper.ReadText(row, "paymentMethod"), "All"))
                {
                    rows.Add(CreatePaymentRow(
                        invoiceNo,
                        customer,
                        contact,
                        ReportDataHelper.ReadText(row, "paymentReferenceNo"),
                        ReportDataHelper.ReadText(row, "paymentMethod"),
                        ReportDataHelper.ReadText(row, "paymentAccount"),
                        paymentDate,
                        paymentAmount));
                }
            }

            var notes = ReportDataHelper.ReadText(row, "notes");
            var paymentIndex = 0;
            foreach (var line in notes.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var match = PaymentNoteRegex.Match(line);
                if (!match.Success)
                {
                    continue;
                }

                if (!DateTime.TryParse(match.Groups["date"].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var noteDate))
                {
                    noteDate = DateTime.Today;
                }

                if (!ReportFilterHelper.InDateRange(noteDate, filter))
                {
                    continue;
                }

                var amount = ParseAmount(match.Groups["amount"].Value);
                if (amount <= 0)
                {
                    continue;
                }

                paymentIndex++;
                rows.Add(CreatePaymentRow(
                    invoiceNo,
                    customer,
                    contact,
                    $"Payment #{paymentIndex}",
                    "Recorded",
                    ReportDataHelper.ReadText(row, "paymentAccount"),
                    noteDate,
                    amount));
            }
        }

        rows = rows
            .OrderByDescending(row => row.Col7, StringComparer.OrdinalIgnoreCase)
            .ToList();
        rows = ReportDataHelper.ApplySearch(rows, filter.GridSearch);

        return new ReportTableResult
        {
            ListTitle = "Sell Payment Report",
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(
                filter,
                ("Customer", filter.OptionOne),
                ("Location", filter.OptionTwo),
                ("Payment Method", filter.OptionThree),
                ("Client Manager", filter.OptionFour)),
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 45 },
                new() { Header = "Inv #", BindingPath = nameof(ReportTableRow.Col2), Width = 100 },
                new() { Header = "Customer", BindingPath = nameof(ReportTableRow.Col3), IsStarWidth = true },
                new() { Header = "Client Manager", BindingPath = nameof(ReportTableRow.Col4), Width = 120 },
                new() { Header = "Customer Group", BindingPath = nameof(ReportTableRow.Col5), Width = 110 },
                new() { Header = "Reference No.", BindingPath = nameof(ReportTableRow.Col6), Width = 120 },
                new() { Header = "Payment Method", BindingPath = nameof(ReportTableRow.Col7), Width = 120 },
                new() { Header = "Paid On", BindingPath = nameof(ReportTableRow.Col8), Width = 140 },
                new() { Header = "Amount", BindingPath = nameof(ReportTableRow.Col9), Width = 110 },
                new() { Header = "Action", BindingPath = nameof(ReportTableRow.Col10), Width = 70 }
            ],
            Rows = rows,
            FooterSummary = $"{rows.Count} payment(s) | Total: {rows.Sum(row => ParseAmount(row.Col9)):N2}"
        };
    }

    private static ReportTableRow CreatePaymentRow(
        string invoiceNo,
        string customer,
        ReportLookupService.ContactInfo? contact,
        string reference,
        string method,
        string account,
        DateTime paidOn,
        decimal amount) =>
        new()
        {
            Col2 = invoiceNo,
            Col3 = customer,
            Col4 = contact?.Manager ?? string.Empty,
            Col5 = contact?.Type ?? string.Empty,
            Col6 = string.IsNullOrWhiteSpace(reference) ? invoiceNo : reference,
            Col7 = string.IsNullOrWhiteSpace(method) ? account : method,
            Col8 = paidOn.ToString("dd/MM/yyyy hh:mm tt", CultureInfo.InvariantCulture),
            Col9 = ReportDataHelper.FormatAmount(amount),
            Col10 = "View",
            Tag = invoiceNo
        };

    private static decimal ParseAmount(string text)
    {
        var normalized = text.Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }
}
