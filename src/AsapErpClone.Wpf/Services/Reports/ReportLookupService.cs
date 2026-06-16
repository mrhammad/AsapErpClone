using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services.Reports;

public sealed class ReportLookupService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly LocationLookupService _locationLookup;

    public ReportLookupService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _locationLookup = new LocationLookupService(recordStore, schemaCatalog);
    }

    public IReadOnlyList<string> LoadLocations() =>
        _locationLookup.LoadFilterOptions(includeAllOption: true, allOptionLabel: "All Locations");

    public IReadOnlyList<string> LoadContactTypeOptions() =>
        ["All", "Customer", "Supplier", "Customer & Supplier"];

    public IReadOnlyList<string> LoadCustomers() => LoadContacts(includeCustomer: true, includeSupplier: false);

    public IReadOnlyList<string> LoadSuppliers() => LoadContacts(includeCustomer: false, includeSupplier: true);

    public IReadOnlyList<string> LoadContactsAll()
    {
        var names = LoadContacts(includeCustomer: true, includeSupplier: true);
        names.Insert(0, "All");
        return names;
    }

    public IReadOnlyList<string> LoadClientManagers()
    {
        var lookup = new SalesPersonLookupService(_recordStore, _schemaCatalog);
        var managers = lookup.LoadActiveSalesPersonNames().ToList();

        var table = _recordStore.Load(_schemaCatalog.GetSchemaOrDefault("contacts", "Contacts"));
        foreach (DataRow row in table.Rows)
        {
            var manager = NormalizeClientManager(
                ReportDataHelper.ReadText(row, "clientManager"),
                ReportDataHelper.ReadText(row, "manager"));
            if (string.IsNullOrWhiteSpace(manager))
            {
                continue;
            }

            if (!managers.Any(name => name.Equals(manager, StringComparison.OrdinalIgnoreCase)))
            {
                managers.Add(manager);
            }
        }

        managers = managers
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        managers.Insert(0, "All");
        return managers;
    }

    public IReadOnlyList<string> LoadSalesRepresentatives()
    {
        var lookup = new SalesPersonLookupService(_recordStore, _schemaCatalog);
        var names = lookup.LoadActiveSalesPersonNames().ToList();

        var salesTable = _recordStore.Load(_schemaCatalog.GetSchemaOrDefault("sales-list", "Sales"));
        foreach (DataRow row in salesTable.Rows)
        {
            if (!ReportDataHelper.IsPosted(row))
            {
                continue;
            }

            var salesRep = ReportDataHelper.ReadText(row, "salesRep");
            if (string.IsNullOrWhiteSpace(salesRep))
            {
                continue;
            }

            if (!names.Any(name => name.Equals(salesRep, StringComparison.OrdinalIgnoreCase)))
            {
                names.Add(salesRep);
            }
        }

        names = names
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        names.Insert(0, "All");
        return names;
    }

    public IReadOnlyList<string> LoadCategories()
    {
        var table = _recordStore.Load(_schemaCatalog.GetSchemaOrDefault("products-list", "Products"));
        var values = table.Rows.Cast<DataRow>()
            .Select(row => ReportDataHelper.ReadText(row, "category"))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToList();
        values.Insert(0, "All Categories");
        return values;
    }

    public IReadOnlyList<string> LoadBrands()
    {
        var table = _recordStore.Load(_schemaCatalog.GetSchemaOrDefault("products-list", "Products"));
        var values = table.Rows.Cast<DataRow>()
            .Select(row => ReportDataHelper.ReadText(row, "brand"))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToList();
        values.Insert(0, "All Brands");
        return values;
    }

    public IReadOnlyList<string> LoadUnits()
    {
        var table = _recordStore.Load(_schemaCatalog.GetSchemaOrDefault("products-list", "Products"));
        var values = table.Rows.Cast<DataRow>()
            .Select(row => ReportDataHelper.ReadText(row, "unit"))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
            .ToList();
        values.Insert(0, "All Units");
        return values;
    }

    public IReadOnlyList<string> LoadPaymentMethods() =>
        ["All", "Cash", "Bank", "Cheque", "Card", "Credit"];

    public IReadOnlyList<string> LoadPaymentAccounts()
    {
        var lookup = new PaymentAccountLookupService(_recordStore, _schemaCatalog);
        var accounts = lookup.LoadReportFilterAccountNames().ToList();
        accounts.Insert(0, "All");
        return accounts;
    }

    public IReadOnlyList<string> LoadUsers()
    {
        var table = _recordStore.Load(_schemaCatalog.GetSchemaOrDefault("admin-users", "Users"));
        var users = table.Rows.Cast<DataRow>()
            .Select(row =>
            {
                var fullName = ReportDataHelper.ReadText(row, "fullName");
                return !string.IsNullOrWhiteSpace(fullName) ? fullName : ReportDataHelper.ReadText(row, "username");
            })
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        users.Insert(0, "All Users");
        return users;
    }

    public IReadOnlyList<string> LoadTransactionTypes() =>
        ["All", "Sale", "Purchase", "Payment", "Receipt", "Journal", "Opening"];

    public IReadOnlyList<string> LoadPayableReceivableStatuses() =>
        ["All", "Sell", "Purchase", "Opening Balance", "Sell Opening Balance", "Purchase Opening Balance"];

    public Dictionary<string, ContactInfo> LoadContactDirectory()
    {
        var table = _recordStore.Load(_schemaCatalog.GetSchemaOrDefault("contacts", "Contacts"));
        var directory = new Dictionary<string, ContactInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (DataRow row in table.Rows)
        {
            var info = new ContactInfo
            {
                Code = ReportDataHelper.ReadText(row, "contactCode"),
                Name = ResolveContactName(row),
                Type = ReportDataHelper.ReadText(row, "contactType"),
                Manager = NormalizeClientManager(
                    ReportDataHelper.ReadText(row, "clientManager"),
                    ReportDataHelper.ReadText(row, "manager")),
                Opening = ReportDataHelper.ReadDecimal(row, "opening"),
                Advance = ReportDataHelper.ReadDecimal(row, "advance")
            };

            if (!string.IsNullOrWhiteSpace(info.Name))
            {
                directory[info.Name] = info;
            }
        }

        return directory;
    }

    private List<string> LoadContacts(bool includeCustomer, bool includeSupplier)
    {
        var table = _recordStore.Load(_schemaCatalog.GetSchemaOrDefault("contacts", "Contacts"));
        var names = table.Rows.Cast<DataRow>()
            .Where(row =>
            {
                var type = ReportDataHelper.ReadText(row, "contactType");
                var isCustomer = type.Contains("Customer", StringComparison.OrdinalIgnoreCase);
                var isSupplier = type.Contains("Supplier", StringComparison.OrdinalIgnoreCase);
                return (includeCustomer && isCustomer) || (includeSupplier && isSupplier);
            })
            .Select(ResolveContactName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        names.Insert(0, "All");
        return names;
    }

    private static string NormalizeClientManager(string clientManager, string manager)
    {
        var value = !string.IsNullOrWhiteSpace(clientManager) ? clientManager : manager;
        if (string.IsNullOrWhiteSpace(value) ||
            value.Equals("All Managers", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return value.Trim();
    }

    private static string ResolveContactName(DataRow row)
    {
        var business = ReportDataHelper.ReadText(row, "businessName");
        var contact = ReportDataHelper.ReadText(row, "contactName");
        return !string.IsNullOrWhiteSpace(business) ? business : contact;
    }

    public sealed class ContactInfo
    {
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Type { get; init; } = string.Empty;
        public string Manager { get; init; } = string.Empty;
        public decimal Opening { get; init; }
        public decimal Advance { get; init; }
    }
}
