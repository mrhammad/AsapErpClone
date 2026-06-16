using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services.Reports;

public sealed class AgeingBalanceReportService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ReportLookupService _lookup;

    public AgeingBalanceReportService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        ReportLookupService lookup)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _lookup = lookup;
    }

    public ReportTableResult Build(DateRangeFilter filter, string viewMode)
    {
        filter = ReportFilterHelper.WithResolvedDates(filter);
        var contacts = _lookup.LoadContactDirectory();
        var rows = new List<ReportTableRow>();
        var includeReceivable = !filter.OptionTwo.Equals("Supplier", StringComparison.OrdinalIgnoreCase);
        var includePayable = !filter.OptionTwo.Equals("Customer", StringComparison.OrdinalIgnoreCase);

        if (includeReceivable)
        {
            rows.AddRange(BuildInvoiceRows(
                contacts,
                filter,
                isReceivable: true,
                loadDocuments: LoadSalesDocuments,
                partyColumn: "customer",
                locationColumn: "warehouse",
                numberColumn: "invoiceNo",
                dateColumn: "invoiceDate",
                totalColumn: "invoiceTotal"));
        }

        if (includePayable)
        {
            rows.AddRange(BuildInvoiceRows(
                contacts,
                filter,
                isReceivable: false,
                loadDocuments: LoadPurchaseDocuments,
                partyColumn: "supplier",
                locationColumn: "warehouse",
                numberColumn: "purchaseNo",
                dateColumn: "purchaseDate",
                totalColumn: "grandTotal"));
        }

        if (viewMode.Equals("ByLocation", StringComparison.OrdinalIgnoreCase))
        {
            rows = rows
                .OrderBy(row => row.Col4, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Col2, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Col6, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        else
        {
            rows = rows
                .OrderBy(row => row.Col2, StringComparer.OrdinalIgnoreCase)
                .ThenBy(row => row.Col6, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        rows = ReportDataHelper.ApplySearch(rows, filter.GridSearch);

        return new ReportTableResult
        {
            ListTitle = viewMode.Equals("ByLocation", StringComparison.OrdinalIgnoreCase)
                ? "Ageing Balances by Location"
                : "Ageing Balances (Invoice Detail)",
            FilterSummary = ReportDataHelper.BuildDateFilterSummary(
                filter,
                ("Party Type", filter.OptionTwo),
                ("Location", filter.OptionOne)),
            Columns =
            [
                new() { Header = "#", BindingPath = nameof(ReportTableRow.RowNo), Width = 45 },
                new() { Header = "Party Code", BindingPath = nameof(ReportTableRow.Col2), Width = 90 },
                new() { Header = "Party Name", BindingPath = nameof(ReportTableRow.Col3), IsStarWidth = true },
                new() { Header = "Location", BindingPath = nameof(ReportTableRow.Col4), Width = 120 },
                new() { Header = "Reference", BindingPath = nameof(ReportTableRow.Col5), Width = 120 },
                new() { Header = "Date", BindingPath = nameof(ReportTableRow.Col6), Width = 100 },
                new() { Header = "Type", BindingPath = nameof(ReportTableRow.Col7), Width = 90 },
                new() { Header = "Status", BindingPath = nameof(ReportTableRow.Col8), Width = 90 },
                new() { Header = "Total", BindingPath = nameof(ReportTableRow.Col9), Width = 100 },
                new() { Header = "Paid", BindingPath = nameof(ReportTableRow.Col10), Width = 100 },
                new() { Header = "Balance", BindingPath = nameof(ReportTableRow.Col11), Width = 100 },
                new() { Header = "Age Bucket", BindingPath = nameof(ReportTableRow.Col12), Width = 100 }
            ],
            Rows = rows,
            FooterSummary = $"{rows.Count} line(s) | Balance: {rows.Sum(ParseBalance):N2}"
        };
    }

    private IEnumerable<ReportTableRow> BuildInvoiceRows(
        IReadOnlyDictionary<string, ReportLookupService.ContactInfo> contacts,
        DateRangeFilter filter,
        bool isReceivable,
        Func<IReadOnlyList<DocumentRow>> loadDocuments,
        string partyColumn,
        string locationColumn,
        string numberColumn,
        string dateColumn,
        string totalColumn)
    {
        var today = DateTime.Today;
        var rows = new List<ReportTableRow>();
        var seenOpening = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var document in loadDocuments())
        {
            if (!ReportFilterHelper.MatchesOption(filter.OptionOne, document.Location, "All Locations"))
            {
                continue;
            }

            if (!ReportFilterHelper.MatchesOption(filter.OptionThree, document.Party, "All"))
            {
                continue;
            }

            contacts.TryGetValue(document.Party, out var contact);
            if (!ReportFilterHelper.MatchesOption(filter.OptionTwo, contact?.Type ?? string.Empty, "All"))
            {
                continue;
            }

            if (document.Balance == 0 && !document.IsOpening && !document.IsCreditNote)
            {
                continue;
            }

            if (!document.IsOpening && !ReportFilterHelper.InDateRange(document.Date, filter))
            {
                continue;
            }

            var openingKey = $"{document.Party}|{document.Location}|{isReceivable}";
            if (document.IsOpening)
            {
                if (!seenOpening.Add(openingKey))
                {
                    continue;
                }
            }

            var ageDays = (today - document.Date.Date).Days;
            rows.Add(new ReportTableRow
            {
                Col2 = contact?.Code ?? string.Empty,
                Col3 = document.Party,
                Col4 = document.Location,
                Col5 = document.Reference,
                Col6 = ReportDataHelper.FormatTransactionDateTime(document.Date),
                Col7 = document.IsOpening
                    ? "Opening Balance"
                    : document.IsCreditNote
                        ? "Credit Note"
                        : isReceivable ? "Receivable" : "Payable",
                Col8 = document.Status,
                Col9 = ReportDataHelper.FormatAmount(document.Total),
                Col10 = ReportDataHelper.FormatAmount(document.Paid),
                Col11 = ReportDataHelper.FormatAmount(document.Balance),
                Col12 = document.IsOpening ? "Opening" : ResolveAgeBucket(ageDays)
            });
        }

        return rows;
    }

    private IReadOnlyList<DocumentRow> LoadSalesDocuments()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales");
        var table = _recordStore.Load(schema);
        var rows = table.Rows.Cast<DataRow>()
            .Where(ReportDataHelper.IsPosted)
            .Select(row =>
            {
                var total = ReportDataHelper.ReadDecimal(row, "invoiceTotal");
                var paid = ReportDataHelper.ReadDecimal(row, "paymentAmount");
                var date = ReportDataHelper.ReadDate(row, "invoiceDate") ?? DateTime.Today;
                return new DocumentRow
                {
                    Party = ReportDataHelper.ReadText(row, "customer"),
                    Location = ReportDataHelper.ReadText(row, "warehouse"),
                    Reference = ReportDataHelper.ReadText(row, "invoiceNo"),
                    Date = date,
                    Total = total,
                    Paid = paid,
                    Balance = Math.Max(total - paid, 0),
                    Status = ReportDataHelper.ReadText(row, "paymentStatus", "Unpaid")
                };
            })
            .ToList();

        rows.AddRange(LoadSalesReturnCredits());
        AddOpeningRows(rows, isReceivable: true);
        return rows;
    }

    private IEnumerable<DocumentRow> LoadSalesReturnCredits()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            var amount = ReportDataHelper.ReadDecimal(row, "returnAmount");
            if (amount <= 0)
            {
                continue;
            }

            yield return new DocumentRow
            {
                Party = ReportDataHelper.ReadText(row, "customer"),
                Location = "All Locations",
                Reference = $"{ReportDataHelper.ReadText(row, "returnNo")} (Inv #{ReportDataHelper.ReadText(row, "invoiceNo")})",
                Date = ReportDataHelper.ReadDate(row, "returnDate") ?? DateTime.Today,
                Total = amount,
                Paid = 0,
                Balance = -amount,
                Status = "Credit Note",
                IsCreditNote = true
            };
        }
    }

    private IReadOnlyList<DocumentRow> LoadPurchaseDocuments()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var table = _recordStore.Load(schema);
        var rows = table.Rows.Cast<DataRow>()
            .Where(ReportDataHelper.IsPosted)
            .Select(row =>
            {
                var total = ReportDataHelper.ReadDecimal(row, "grandTotal");
                var paid = ReportDataHelper.ReadDecimal(row, "paymentAmount");
                var date = ReportDataHelper.ReadDate(row, "purchaseDate") ?? DateTime.Today;
                return new DocumentRow
                {
                    Party = ReportDataHelper.ReadText(row, "supplier"),
                    Location = ReportDataHelper.ReadText(row, "warehouse"),
                    Reference = ReportDataHelper.ReadText(row, "purchaseNo"),
                    Date = date,
                    Total = total,
                    Paid = paid,
                    Balance = Math.Max(total - paid, 0),
                    Status = ReportDataHelper.ReadText(row, "paymentStatus", "Unpaid")
                };
            })
            .ToList();

        rows.AddRange(LoadPurchaseReturnCredits());
        AddOpeningRows(rows, isReceivable: false);
        return rows;
    }

    private IEnumerable<DocumentRow> LoadPurchaseReturnCredits()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            var amount = ReportDataHelper.ReadDecimal(row, "returnAmount");
            if (amount <= 0)
            {
                continue;
            }

            yield return new DocumentRow
            {
                Party = ReportDataHelper.ReadText(row, "supplier"),
                Location = "All Locations",
                Reference = ReportDataHelper.ReadText(row, "returnNo"),
                Date = ReportDataHelper.ReadDate(row, "returnDate") ?? DateTime.Today,
                Total = amount,
                Paid = 0,
                Balance = -amount,
                Status = "Return",
                IsCreditNote = true
            };
        }
    }

    private void AddOpeningRows(List<DocumentRow> rows, bool isReceivable)
    {
        var contacts = _lookup.LoadContactDirectory();
        foreach (var contact in contacts.Values)
        {
            var isCustomer = contact.Type.Contains("Customer", StringComparison.OrdinalIgnoreCase);
            var isSupplier = contact.Type.Contains("Supplier", StringComparison.OrdinalIgnoreCase);
            if (isReceivable && !isCustomer)
            {
                continue;
            }

            if (!isReceivable && !isSupplier)
            {
                continue;
            }

            if (contact.Opening == 0)
            {
                continue;
            }

            rows.Add(new DocumentRow
            {
                Party = contact.Name,
                Location = "All Locations",
                Reference = "OPENING",
                Date = new DateTime(2020, 1, 1),
                Total = Math.Abs(contact.Opening),
                Paid = 0,
                Balance = Math.Abs(contact.Opening),
                Status = "Opening",
                IsOpening = true
            });
        }
    }

    private static string ResolveAgeBucket(int ageDays) => ageDays switch
    {
        <= 30 => "0-30 Days",
        <= 60 => "31-60 Days",
        <= 90 => "61-90 Days",
        _ => "90+ Days"
    };

    private static decimal ParseBalance(ReportTableRow row) =>
        decimal.TryParse(row.Col11, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0;

    private sealed class DocumentRow
    {
        public string Party { get; init; } = string.Empty;
        public string Location { get; init; } = string.Empty;
        public string Reference { get; init; } = string.Empty;
        public DateTime Date { get; init; }
        public decimal Total { get; init; }
        public decimal Paid { get; init; }
        public decimal Balance { get; init; }
        public string Status { get; init; } = string.Empty;
        public bool IsOpening { get; init; }
        public bool IsCreditNote { get; init; }
    }
}
