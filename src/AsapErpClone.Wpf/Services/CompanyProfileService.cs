using System.Data;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class CompanyProfileService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public CompanyProfileService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public CompanyProfile Load()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("admin-company-settings", "Company Settings");
        var table = _recordStore.Load(schema);
        if (table.Rows.Count == 0)
        {
            return CompanyProfile.Default;
        }

        var row = table.Rows[0];
        return new CompanyProfile
        {
            CompanyName = ReadText(row, "companyName", CompanyProfile.Default.CompanyName),
            Address = ReadText(row, "address"),
            CurrencyCode = ReadText(row, "defaultCurrency", CompanyProfile.Default.CurrencyCode)
        };
    }

    private static string ReadText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }
}
