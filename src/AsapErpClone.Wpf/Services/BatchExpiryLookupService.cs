using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Resolves expiry dates from posted purchase lines by SKU + batch number.
/// </summary>
public sealed class BatchExpiryLookupService
{
    private const string PurchaseLinesFile = "purchase-lines.json";

    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _lineStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    private Dictionary<string, List<string>>? _batchesBySku;
    private Dictionary<string, string>? _expiryBySkuBatch;

    public BatchExpiryLookupService(
        JsonRecordStore recordStore,
        DocumentLineStore lineStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _lineStore = lineStore;
        _schemaCatalog = schemaCatalog;
    }

    public void Invalidate()
    {
        _batchesBySku = null;
        _expiryBySkuBatch = null;
    }

    public IReadOnlyList<string> GetBatchNumbers(string? sku, string? productName = null)
    {
        EnsureIndex();
        var key = ResolveSkuKey(sku, productName);
        if (string.IsNullOrWhiteSpace(key) || _batchesBySku is null)
        {
            return [];
        }

        return _batchesBySku.TryGetValue(key, out var batches) ? batches : [];
    }

    public bool TryGetExpiry(string? sku, string? batchNumber, out string expiryYyyyMmDd, string? productName = null)
    {
        expiryYyyyMmDd = string.Empty;
        var batch = batchNumber?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(batch))
        {
            return false;
        }

        EnsureIndex();
        var key = ResolveSkuKey(sku, productName);
        if (string.IsNullOrWhiteSpace(key) || _expiryBySkuBatch is null)
        {
            return false;
        }

        var mapKey = BuildMapKey(key, batch);
        if (!_expiryBySkuBatch.TryGetValue(mapKey, out var expiry) || string.IsNullOrWhiteSpace(expiry))
        {
            return false;
        }

        expiryYyyyMmDd = expiry;
        return true;
    }

    /// <summary>
    /// When the line batch matches a prior purchase batch, fill expiry automatically.
    /// </summary>
    public bool TryApplyExpiryFromBatch(DocumentLine line)
    {
        if (!TryGetExpiry(line.Sku, line.BatchNumber, out var expiry, line.ProductName))
        {
            return false;
        }

        if (string.Equals(line.ExpiryDate?.Trim(), expiry, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        line.ExpiryDate = expiry;
        return true;
    }

    private void EnsureIndex()
    {
        if (_batchesBySku is not null && _expiryBySkuBatch is not null)
        {
            return;
        }

        var batchesBySku = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var expiryBySkuBatch = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var earliestExpiry = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        // Include draft + posted purchases so batch/expiry is available as soon as a purchase is saved.
        var eligiblePurchases = LoadEligiblePurchaseNumbers();

        foreach (var line in _lineStore.LoadAll(PurchaseLinesFile))
        {
            if (!eligiblePurchases.Contains(line.DocumentNo))
            {
                continue;
            }

            var batch = line.BatchNumber?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(batch))
            {
                continue;
            }

            var skuKey = ResolveSkuKey(line.Sku, line.ProductName);
            if (string.IsNullOrWhiteSpace(skuKey))
            {
                continue;
            }

            if (!batchesBySku.TryGetValue(skuKey, out var list))
            {
                list = [];
                batchesBySku[skuKey] = list;
            }

            if (!list.Contains(batch, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(batch);
            }

            if (!TryParseExpiryDate(line.ExpiryDate, out var expiryDate))
            {
                continue;
            }

            var mapKey = BuildMapKey(skuKey, batch);
            var day = expiryDate.Date;
            if (!earliestExpiry.TryGetValue(mapKey, out var existing) || day < existing)
            {
                earliestExpiry[mapKey] = day;
                expiryBySkuBatch[mapKey] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }

        foreach (var pair in batchesBySku)
        {
            pair.Value.Sort(StringComparer.OrdinalIgnoreCase);
        }

        _batchesBySku = batchesBySku;
        _expiryBySkuBatch = expiryBySkuBatch;
    }

    private HashSet<string> LoadEligiblePurchaseNumbers()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var table = _recordStore.Load(schema);
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (DataRow row in table.Rows)
        {
            if (!ReportDataHelper.IsPartyLedgerDocument(row))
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

    private static string ResolveSkuKey(string? sku, string? productName)
    {
        if (!string.IsNullOrWhiteSpace(sku))
        {
            return sku.Trim();
        }

        return productName?.Trim() ?? string.Empty;
    }

    private static string BuildMapKey(string skuKey, string batch) =>
        $"{skuKey}\u001f{batch.Trim()}";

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

    private static string ReadText(DataRow row, string column) =>
        row.Table.Columns.Contains(column) ? row[column]?.ToString()?.Trim() ?? string.Empty : string.Empty;
}
