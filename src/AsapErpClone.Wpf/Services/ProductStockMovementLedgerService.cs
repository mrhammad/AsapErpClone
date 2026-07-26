using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ProductStockMovementLedgerService
{
    private readonly JsonRecordStore _recordStore;
    private readonly DocumentLineStore _documentLineStore;
    private readonly StockMovementLineStore _stockMovementLineStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly LocationLookupService _locationLookup;

    public ProductStockMovementLedgerService(
        JsonRecordStore recordStore,
        DocumentLineStore documentLineStore,
        StockMovementLineStore stockMovementLineStore,
        ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _documentLineStore = documentLineStore;
        _stockMovementLineStore = stockMovementLineStore;
        _schemaCatalog = schemaCatalog;
        _locationLookup = new LocationLookupService(recordStore, schemaCatalog);
    }

    public StockMovementLedgerResult Build(StockMovementLedgerRequest request)
    {
        var sku = request.Sku.Trim();
        var productName = string.IsNullOrWhiteSpace(request.ProductName) ? sku : request.ProductName.Trim();
        var locationFilter = NormalizeLocationFilter(request.Location);
        var fromDate = request.FromDate.Date;
        var toDate = request.ToDate.Date.AddDays(1).AddTicks(-1);

        var rawEntries = CollectEntries(sku, locationFilter).ToList();
        var currentStock = GetCurrentStockQuantity(sku, locationFilter);
        var openingBalance = ComputeBalanceBefore(rawEntries, fromDate);
        var rangeEntries = rawEntries
            .Where(entry => entry.OccurredAt >= fromDate && entry.OccurredAt <= toDate)
            .OrderBy(entry => entry.OccurredAt)
            .ThenBy(entry => entry.Sequence)
            .ToList();

        var lines = new List<StockMovementLedgerLine>();
        var running = openingBalance;
        lines.Add(new StockMovementLedgerLine
        {
            OccurredAt = fromDate,
            DateDisplay = TransactionDateTimeHelper.FormatDisplay(fromDate),
            Type = "OPENING BALANCE",
            Reference = "Opening balance",
            PartyNotes = string.Empty,
            Balance = running,
            CreatedByDisplay = "System",
            IsOpeningRow = true
        });

        foreach (var entry in rangeEntries)
        {
            running += entry.QtyIn - entry.QtyOut;
            lines.Add(new StockMovementLedgerLine
            {
                OccurredAt = entry.OccurredAt,
                DateDisplay = TransactionDateTimeHelper.FormatDisplay(entry.OccurredAt),
                Type = entry.Type,
                Reference = entry.Reference,
                PartyNotes = entry.PartyNotes,
                QtyIn = entry.QtyIn,
                QtyOut = entry.QtyOut,
                Balance = running,
                CreatedByDisplay = entry.CreatedByDisplay
            });
        }

        lines.Add(new StockMovementLedgerLine
        {
            Type = "CLOSING BALANCE",
            Reference = "Closing balance",
            PartyNotes = string.Empty,
            Balance = running,
            CreatedByDisplay = "System",
            IsClosingRow = true
        });

        var typeSummaries = BuildTypeSummaries(rangeEntries);
        var reconciliationDifference = currentStock - running;

        return new StockMovementLedgerResult
        {
            Sku = sku,
            ProductName = productName,
            LocationLabel = string.IsNullOrWhiteSpace(locationFilter) ? "All Locations" : locationFilter,
            CurrentStock = currentStock,
            TransactionClosingStock = running,
            ReconciliationDifference = reconciliationDifference,
            FromDate = fromDate,
            ToDate = request.ToDate.Date,
            Lines = lines,
            TypeSummaries = typeSummaries,
            TransactionCount = rangeEntries.Count
        };
    }

    public decimal GetCurrentStockQuantity(string sku, string? locationFilter = null)
    {
        var stockSchema = _schemaCatalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
        var table = _recordStore.Load(stockSchema);
        var normalizedLocation = NormalizeLocationFilter(locationFilter);
        decimal total = 0;

        foreach (DataRow row in table.Rows)
        {
            if (!ReadText(row, "sku").Equals(sku.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(normalizedLocation) &&
                !MatchesLocation(ReadText(row, "location"), normalizedLocation))
            {
                continue;
            }

            total += ReadDecimal(row, "quantity");
        }

        return total;
    }

    private IEnumerable<MovementEntry> CollectEntries(string sku, string? locationFilter)
    {
        foreach (var entry in BuildPurchaseEntries(sku, locationFilter))
        {
            yield return entry;
        }

        foreach (var entry in BuildSaleEntries(sku, locationFilter))
        {
            yield return entry;
        }

        foreach (var entry in BuildSalesReturnEntries(sku, locationFilter))
        {
            yield return entry;
        }

        foreach (var entry in BuildPurchaseReturnEntries(sku, locationFilter))
        {
            yield return entry;
        }

        foreach (var entry in BuildAdjustmentEntries(sku, locationFilter))
        {
            yield return entry;
        }

        foreach (var entry in BuildTransferEntries(sku, locationFilter))
        {
            yield return entry;
        }
    }

    private IEnumerable<MovementEntry> BuildPurchaseEntries(string sku, string? locationFilter)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            if (!ReportDataHelper.IsStockLedgerDocument(row))
            {
                continue;
            }

            var purchaseNo = ReadText(row, "purchaseNo");
            var warehouse = ReadText(row, "warehouse");
            var occurredAt = ResolveDateTime(row, "purchaseDate");
            var partyNotes = BuildPurchasePartyNote(row);
            var createdBy = BuildCreatedBy(row, occurredAt);

            var lines = _documentLineStore.Load("purchase-lines.json", purchaseNo);
            if (lines.Count > 0)
            {
                foreach (var line in lines.Where(line => SkuMatches(line.Sku, sku)))
                {
                    var location = string.IsNullOrWhiteSpace(line.Warehouse) ? warehouse : line.Warehouse!;
                    if (!MatchesLocation(location, locationFilter))
                    {
                        continue;
                    }

                    if (line.Quantity <= 0)
                    {
                        continue;
                    }

                    var baseQty = DocumentLineQuantityHelper.GetBaseQuantity(line);
                    if (baseQty <= 0)
                    {
                        continue;
                    }

                    yield return new MovementEntry(
                        occurredAt,
                        1,
                        "PURCHASE IN",
                        purchaseNo,
                        partyNotes,
                        QtyIn: baseQty,
                        QtyOut: 0,
                        location,
                        createdBy);
                }

                continue;
            }

            if (!SkuMatches(ReadText(row, "sku"), sku))
            {
                continue;
            }

            if (!MatchesLocation(warehouse, locationFilter))
            {
                continue;
            }

            var qty = ReadDecimal(row, "quantity", 1);
            if (qty <= 0)
            {
                continue;
            }

            yield return new MovementEntry(
                occurredAt,
                1,
                "PURCHASE IN",
                purchaseNo,
                partyNotes,
                QtyIn: qty,
                QtyOut: 0,
                warehouse,
                createdBy);
        }
    }

    private IEnumerable<MovementEntry> BuildSaleEntries(string sku, string? locationFilter)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            if (!ReportDataHelper.IsStockLedgerDocument(row))
            {
                continue;
            }

            var invoiceNo = ReadText(row, "invoiceNo");
            var warehouse = ReadText(row, "warehouse");
            var occurredAt = ResolveDateTime(row, "invoiceDate");
            var partyNotes = BuildSalePartyNote(row);
            var createdBy = BuildCreatedBy(row, occurredAt);

            var lines = _documentLineStore.Load("sales-lines.json", invoiceNo);
            if (lines.Count > 0)
            {
                foreach (var line in lines.Where(line => SkuMatches(line.Sku, sku)))
                {
                    var location = string.IsNullOrWhiteSpace(line.Warehouse) ? warehouse : line.Warehouse!;
                    if (!MatchesLocation(location, locationFilter))
                    {
                        continue;
                    }

                    if (line.Quantity <= 0)
                    {
                        continue;
                    }

                    var baseQty = DocumentLineQuantityHelper.GetBaseQuantity(line);
                    if (baseQty <= 0)
                    {
                        continue;
                    }

                    yield return new MovementEntry(
                        occurredAt,
                        2,
                        "SALE OUT",
                        invoiceNo,
                        partyNotes,
                        QtyIn: 0,
                        QtyOut: baseQty,
                        location,
                        createdBy);
                }

                continue;
            }

            if (!SkuMatches(ReadText(row, "sku"), sku))
            {
                continue;
            }

            if (!MatchesLocation(warehouse, locationFilter))
            {
                continue;
            }

            var qty = ReadDecimal(row, "quantity", 1);
            if (qty <= 0)
            {
                continue;
            }

            yield return new MovementEntry(
                occurredAt,
                2,
                "SALE OUT",
                invoiceNo,
                partyNotes,
                QtyIn: 0,
                QtyOut: qty,
                warehouse,
                createdBy);
        }
    }

    private IEnumerable<MovementEntry> BuildSalesReturnEntries(string sku, string? locationFilter)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("sales-returns", "Sales Returns");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            var returnNo = ReadText(row, "returnNo");
            var invoiceNo = ReadText(row, "invoiceNo");
            var customer = ReadText(row, "customer");
            var occurredAt = ResolveDateTime(row, "returnDate");
            var createdBy = BuildCreatedBy(row, occurredAt);
            var warehouse = ResolveInvoiceWarehouse(invoiceNo);

            var returnLines = _documentLineStore.Load("sales-return-lines.json", returnNo);
            if (returnLines.Count > 0)
            {
                foreach (var line in returnLines.Where(line => SkuMatches(line.Sku, sku)))
                {
                    var location = string.IsNullOrWhiteSpace(line.Warehouse) ? warehouse : line.Warehouse!;
                    if (!MatchesLocation(location, locationFilter))
                    {
                        continue;
                    }

                    if (line.Quantity <= 0)
                    {
                        continue;
                    }

                    var baseQty = DocumentLineQuantityHelper.GetBaseQuantity(line);
                    if (baseQty <= 0)
                    {
                        continue;
                    }

                    yield return new MovementEntry(
                        occurredAt,
                        3,
                        "SALE RETURN IN",
                        returnNo,
                        $"{customer} (Return against {invoiceNo})",
                        QtyIn: baseQty,
                        QtyOut: 0,
                        location,
                        createdBy);
                }

                continue;
            }

            // Fallback: single-line returns may not have persisted line records
            // (mirrors BuildSaleEntries). Reconstruct the inbound movement from the
            // originating invoice row so the ledger stays consistent with on-hand stock.
            if (!TryResolveInvoiceLineFallback(invoiceNo, sku, out var fallbackWarehouse, out var unitPrice, out var invoiceQty))
            {
                continue;
            }

            var fallbackLocation = string.IsNullOrWhiteSpace(fallbackWarehouse) ? warehouse : fallbackWarehouse;
            if (!MatchesLocation(fallbackLocation, locationFilter))
            {
                continue;
            }

            var returnAmount = ReadDecimal(row, "returnAmount");
            var returnedQty = unitPrice > 0 ? Math.Round(returnAmount / unitPrice, 4) : invoiceQty;
            if (invoiceQty > 0 && returnedQty > invoiceQty)
            {
                returnedQty = invoiceQty;
            }

            if (returnedQty <= 0)
            {
                continue;
            }

            yield return new MovementEntry(
                occurredAt,
                3,
                "SALE RETURN IN",
                returnNo,
                $"{customer} (Return against {invoiceNo})",
                QtyIn: returnedQty,
                QtyOut: 0,
                fallbackLocation,
                createdBy);
        }
    }

    private bool TryResolveInvoiceLineFallback(
        string invoiceNo,
        string sku,
        out string warehouse,
        out decimal unitPrice,
        out decimal quantity)
    {
        warehouse = string.Empty;
        unitPrice = 0m;
        quantity = 0m;

        if (string.IsNullOrWhiteSpace(invoiceNo))
        {
            return false;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            if (!ReadText(row, "invoiceNo").Equals(invoiceNo, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!SkuMatches(ReadText(row, "sku"), sku))
            {
                return false;
            }

            warehouse = ReadText(row, "warehouse");
            unitPrice = ReadDecimal(row, "unitPrice");
            quantity = ReadDecimal(row, "quantity", 0);
            return true;
        }

        return false;
    }

    private IEnumerable<MovementEntry> BuildPurchaseReturnEntries(string sku, string? locationFilter)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            // Stock is reduced when the return is saved. Status tracks cash settlement
            // (Pending/Completed), so do not require Completed here.
            if (ReadText(row, "status").Equals("Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var returnNo = ReadText(row, "returnNo");
            var billNo = ReadText(row, "referenceBill");
            var supplier = ReadText(row, "supplier");
            var occurredAt = ResolveDateTime(row, "returnDate");
            var createdBy = BuildCreatedBy(row, occurredAt);
            var warehouse = ResolvePurchaseWarehouse(billNo);

            foreach (var line in _documentLineStore.Load("purchase-return-lines.json", returnNo)
                         .Where(line => SkuMatches(line.Sku, sku)))
            {
                var location = string.IsNullOrWhiteSpace(line.Warehouse) ? warehouse : line.Warehouse!;
                if (!MatchesLocation(location, locationFilter))
                {
                    continue;
                }

                if (line.Quantity <= 0)
                {
                    continue;
                }

                var baseQty = DocumentLineQuantityHelper.GetBaseQuantity(line);
                if (baseQty <= 0)
                {
                    continue;
                }

                yield return new MovementEntry(
                    occurredAt,
                    3,
                    "PURCHASE RETURN OUT",
                    returnNo,
                    $"{supplier} (Return against {billNo})",
                    QtyIn: 0,
                    QtyOut: baseQty,
                    location,
                    createdBy);
            }
        }
    }

    private IEnumerable<MovementEntry> BuildAdjustmentEntries(string sku, string? locationFilter)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("stock-adjustments", "Stock Adjustments");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            if (!ReportDataHelper.IsStockLedgerDocument(row) ||
                !ReadText(row, "status").Equals("Completed", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var adjustmentNo = ReadText(row, "adjustmentNo");
            var location = ReadText(row, "location");
            if (!MatchesLocation(location, locationFilter))
            {
                continue;
            }

            var occurredAt = ResolveDateTime(row, "adjustmentDate");
            var createdBy = BuildCreatedBy(row, occurredAt);
            var adjustmentType = ReadText(row, "adjustmentType");
            var reason = ReadText(row, "reason");

            foreach (var line in _stockMovementLineStore.LoadAdjustmentLines(adjustmentNo)
                         .Where(line => SkuMatches(line.Sku, sku)))
            {
                var difference = line.Difference;
                if (difference == 0)
                {
                    difference = line.AdjustedQuantity - line.CurrentQuantity;
                }

                if (difference == 0)
                {
                    continue;
                }

                var isInbound = difference > 0;
                var movementType = adjustmentType.Equals("Opening Qty. Balance", StringComparison.OrdinalIgnoreCase)
                    ? (isInbound ? "OPENING QTY BALANCE IN" : "OPENING QTY BALANCE OUT")
                    : (isInbound ? "ADJUSTMENT IN" : "ADJUSTMENT OUT");
                yield return new MovementEntry(
                    occurredAt,
                    4,
                    movementType,
                    adjustmentNo,
                    string.IsNullOrWhiteSpace(reason) ? adjustmentType : $"{adjustmentType} — {reason}",
                    QtyIn: isInbound ? Math.Abs(difference) : 0,
                    QtyOut: isInbound ? 0 : Math.Abs(difference),
                    location,
                    createdBy);
            }
        }
    }

    private IEnumerable<MovementEntry> BuildTransferEntries(string sku, string? locationFilter)
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("stock-transfers", "Stock Transfers");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            if (!ReportDataHelper.IsStockLedgerDocument(row) ||
                !ReadText(row, "status").Equals("Completed", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var transferNo = ReadText(row, "transferNo");
            var fromLocation = ReadText(row, "fromLocation");
            var toLocation = ReadText(row, "toLocation");
            var occurredAt = ResolveDateTime(row, "transferDate");
            var createdBy = BuildCreatedBy(row, occurredAt);
            var notes = ReadText(row, "notes");

            foreach (var line in _stockMovementLineStore.LoadTransferLines(transferNo)
                         .Where(line => SkuMatches(line.Sku, sku)))
            {
                if (line.TransferQuantity <= 0)
                {
                    continue;
                }

                if (MatchesLocation(fromLocation, locationFilter))
                {
                    yield return new MovementEntry(
                        occurredAt,
                        5,
                        "TRANSFER OUT",
                        transferNo,
                        $"To {toLocation}{(string.IsNullOrWhiteSpace(notes) ? "" : $" — {notes}")}",
                        QtyIn: 0,
                        QtyOut: line.TransferQuantity,
                        fromLocation,
                        createdBy);
                }

                if (MatchesLocation(toLocation, locationFilter))
                {
                    yield return new MovementEntry(
                        occurredAt.AddSeconds(1),
                        6,
                        "TRANSFER IN",
                        transferNo,
                        $"From {fromLocation}{(string.IsNullOrWhiteSpace(notes) ? "" : $" — {notes}")}",
                        QtyIn: line.TransferQuantity,
                        QtyOut: 0,
                        toLocation,
                        createdBy);
                }
            }
        }
    }

    private string ResolveInvoiceWarehouse(string invoiceNo)
    {
        if (string.IsNullOrWhiteSpace(invoiceNo))
        {
            return string.Empty;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            if (ReadText(row, "invoiceNo").Equals(invoiceNo, StringComparison.OrdinalIgnoreCase))
            {
                return ReadText(row, "warehouse");
            }
        }

        return string.Empty;
    }

    private string ResolvePurchaseWarehouse(string purchaseNo)
    {
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            return string.Empty;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        foreach (DataRow row in _recordStore.Load(schema).Rows)
        {
            if (ReadText(row, "purchaseNo").Equals(purchaseNo, StringComparison.OrdinalIgnoreCase))
            {
                return ReadText(row, "warehouse");
            }
        }

        return string.Empty;
    }

    private static List<StockMovementTypeSummary> BuildTypeSummaries(IReadOnlyList<MovementEntry> entries)
    {
        var groups = new Dictionary<string, (decimal Net, int Count)>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in entries)
        {
            var key = MapSummaryKey(entry.Type);
            if (!groups.TryGetValue(key, out var current))
            {
                current = (0, 0);
            }

            current.Net += entry.QtyIn - entry.QtyOut;
            current.Count += 1;
            groups[key] = current;
        }

        return
        [
            BuildSummary("Purchase", groups),
            BuildSummary("Purchase Return", groups),
            BuildSummary("Sale", groups),
            BuildSummary("Sale Return", groups),
            BuildSummary("Adjustment", groups),
            BuildSummary("Transfer", groups)
        ];
    }

    private static StockMovementTypeSummary BuildSummary(
        string label,
        IReadOnlyDictionary<string, (decimal Net, int Count)> groups)
    {
        groups.TryGetValue(label, out var totals);
        return new StockMovementTypeSummary
        {
            Label = label.ToUpperInvariant(),
            NetQuantity = totals.Net,
            TransactionCount = totals.Count
        };
    }

    private static string MapSummaryKey(string type) => type.ToUpperInvariant() switch
    {
        "PURCHASE IN" => "Purchase",
        "PURCHASE RETURN OUT" => "Purchase Return",
        "SALE OUT" => "Sale",
        "SALE RETURN IN" => "Sale Return",
        var value when value.StartsWith("ADJUSTMENT", StringComparison.OrdinalIgnoreCase) => "Adjustment",
        var value when value.StartsWith("TRANSFER", StringComparison.OrdinalIgnoreCase) => "Transfer",
        _ => type
    };

    private static decimal ComputeBalanceBefore(IReadOnlyList<MovementEntry> entries, DateTime fromDate)
    {
        decimal balance = 0;
        foreach (var entry in entries.Where(entry => entry.OccurredAt < fromDate))
        {
            balance += entry.QtyIn - entry.QtyOut;
        }

        return balance;
    }

    private static decimal ComputeNetQuantity(IReadOnlyList<MovementEntry> entries)
    {
        decimal net = 0;
        foreach (var entry in entries)
        {
            net += entry.QtyIn - entry.QtyOut;
        }

        return net;
    }

    public decimal ComputeLedgerClosingQuantity(string sku, string? locationFilter = null)
    {
        var entries = CollectEntries(sku.Trim(), NormalizeLocationFilter(locationFilter)).ToList();
        return ComputeNetQuantity(entries);
    }

    public IReadOnlyDictionary<string, decimal> ComputeLedgerBalancesByLocation(string sku)
    {
        var balances = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in CollectEntries(sku.Trim(), locationFilter: null))
        {
            var location = _locationLookup.CanonicalizeLocation(entry.Location);
            if (string.IsNullOrWhiteSpace(location))
            {
                continue;
            }

            balances.TryGetValue(location, out var current);
            balances[location] = current + entry.QtyIn - entry.QtyOut;
        }

        return balances;
    }

    private static string BuildPurchasePartyNote(DataRow row)
    {
        var supplier = ReadText(row, "supplier");
        var paymentStatus = ReadText(row, "paymentStatus");
        return paymentStatus switch
        {
            "Paid" => $"{supplier} (Full Cash Purchase)",
            "Partial" => $"{supplier} (Partial Payment)",
            _ => supplier
        };
    }

    private static string BuildSalePartyNote(DataRow row)
    {
        var customer = ReadText(row, "customer");
        var paymentStatus = ReadText(row, "paymentStatus");
        return paymentStatus switch
        {
            "Paid" => $"{customer} (Full Cash)",
            "Partial" => $"{customer} (Partial Payment)",
            _ => customer
        };
    }

    private static string BuildCreatedBy(DataRow row, DateTime fallback)
    {
        if (TransactionDateTimeHelper.TryReadColumn(row, "postedOn", out var postedOn))
        {
            return $"System {postedOn:HH:mm}";
        }

        if (TransactionDateTimeHelper.TryReadColumn(row, "lastUpdated", out var updated))
        {
            return $"System {updated:HH:mm}";
        }

        return $"System {fallback:HH:mm}";
    }

    private static bool SkuMatches(string candidate, string sku) =>
        !string.IsNullOrWhiteSpace(candidate) &&
        candidate.Trim().Equals(sku.Trim(), StringComparison.OrdinalIgnoreCase);

    private bool MatchesLocation(string location, string? locationFilter)
    {
        if (string.IsNullOrWhiteSpace(locationFilter))
        {
            return true;
        }

        var left = _locationLookup.CanonicalizeLocation(location);
        var right = _locationLookup.CanonicalizeLocation(locationFilter);
        return left.Equals(right, StringComparison.OrdinalIgnoreCase);
    }

    private string? NormalizeLocationFilter(string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
        {
            return null;
        }

        if (location.Equals("All Warehouses", StringComparison.OrdinalIgnoreCase) ||
            location.Equals("All Locations", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var canonical = _locationLookup.CanonicalizeLocation(location);
        return string.IsNullOrWhiteSpace(canonical) ? location.Trim() : canonical;
    }

    private static DateTime ResolveDateTime(DataRow row, string primaryColumn) =>
        TransactionDateTimeHelper.ResolveLedgerDateTime(row, primaryColumn);

    private static string ReadText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }

    private static decimal ReadDecimal(DataRow row, string column, decimal fallback = 0)
    {
        var text = ReadText(row, column);
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        var normalized = text.Replace(",", string.Empty, StringComparison.Ordinal);
        return decimal.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }

    private sealed record MovementEntry(
        DateTime OccurredAt,
        int Sequence,
        string Type,
        string Reference,
        string PartyNotes,
        decimal QtyIn,
        decimal QtyOut,
        string Location,
        string CreatedByDisplay);
}
