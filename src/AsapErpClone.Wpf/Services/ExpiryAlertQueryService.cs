using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed record ExpiryAlertItem(
    string PurchaseNo,
    string Sku,
    string ProductName,
    string BatchNumber,
    DateTime ExpiryDate,
    int DaysRemaining);

public sealed class ExpiryAlertQueryResult
{
    public int WarningDays { get; init; }

    public int Count { get; init; }

    public IReadOnlyList<ExpiryAlertItem> Items { get; init; } = [];
}

public sealed class ExpiryAlertQueryService
{
    private const string PurchaseLinesFile = "purchase-lines.json";

    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _documentLineStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly ExpiryAlertSettingsService _settingsService;

    public ExpiryAlertQueryService(
        JsonRecordStore recordStore,
        DocumentLineStore documentLineStore,
        ModuleSchemaCatalog schemaCatalog,
        ExpiryAlertSettingsService settingsService)
    {
        _recordStore = recordStore;
        _documentLineStore = documentLineStore;
        _schemaCatalog = schemaCatalog;
        _settingsService = settingsService;
    }

    public ExpiryAlertQueryResult BuildAlerts(int? warningDaysOverride = null, int maxItems = 12)
    {
        var warningDays = warningDaysOverride ?? _settingsService.GetWarningDays();
        var cutoff = DateTime.Today.AddDays(warningDays);
        var postedPurchaseNos = LoadPostedPurchaseNumbers();
        var items = new List<ExpiryAlertItem>();

        foreach (var line in _documentLineStore.LoadAll(PurchaseLinesFile))
        {
            if (!postedPurchaseNos.Contains(line.DocumentNo))
            {
                continue;
            }

            if (!TryParseExpiryDate(line.ExpiryDate, out var expiryDate))
            {
                continue;
            }

            var expiryDay = expiryDate.Date;
            if (expiryDay > cutoff)
            {
                continue;
            }

            var daysRemaining = (expiryDay - DateTime.Today).Days;
            items.Add(new ExpiryAlertItem(
                line.DocumentNo,
                string.IsNullOrWhiteSpace(line.Sku) ? line.ProductName : line.Sku,
                line.ProductName,
                line.BatchNumber?.Trim() ?? string.Empty,
                expiryDay,
                daysRemaining));
        }

        var ordered = items
            .OrderBy(item => item.ExpiryDate)
            .ThenBy(item => item.ProductName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ExpiryAlertQueryResult
        {
            WarningDays = warningDays,
            Count = ordered.Count,
            Items = ordered.Take(maxItems).ToList()
        };
    }

    public static string FormatAlertLine(ExpiryAlertItem item)
    {
        var batch = string.IsNullOrWhiteSpace(item.BatchNumber) ? string.Empty : $" | Batch {item.BatchNumber}";
        var daysLabel = item.DaysRemaining < 0
            ? $"Expired {Math.Abs(item.DaysRemaining)}d ago"
            : item.DaysRemaining == 0
                ? "Expires today"
                : $"{item.DaysRemaining}d left";
        return $"{item.ExpiryDate:yyyy-MM-dd} | {item.ProductName}{batch} | {daysLabel} | {item.PurchaseNo}";
    }

    private HashSet<string> LoadPostedPurchaseNumbers()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var table = _recordStore.Load(schema);
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (System.Data.DataRow row in table.Rows)
        {
            if (!ReportDataHelper.IsPosted(row))
            {
                continue;
            }

            var purchaseNo = ReadText(row, "purchaseNo");
            if (!string.IsNullOrWhiteSpace(purchaseNo))
            {
                result.Add(purchaseNo);
            }
        }

        return result;
    }

    private static bool TryParseExpiryDate(string? raw, out DateTime value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out value) ||
               DateTime.TryParse(raw, out value);
    }

    private static string ReadText(System.Data.DataRow row, string column) =>
        row.Table.Columns.Contains(column) ? row[column]?.ToString()?.Trim() ?? string.Empty : string.Empty;
}
