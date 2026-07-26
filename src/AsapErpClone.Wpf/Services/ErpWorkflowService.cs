using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ErpWorkflowService
{
    private static readonly HashSet<string> PurchaseModuleIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "purchases-list",
        "purchases-create"
    };

    private static readonly HashSet<string> SalesModuleIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "sales-list",
        "sales-create",
        "sales-pos"
    };

    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly DocumentLineStore _documentLineStore;
    private readonly DocumentCalculationService _documentCalculationService;
    private readonly ChartOfAccountValidationService _chartAccountValidation;
    private readonly ChartOfAccountPostingSetupService _postingSetup;
    private readonly PaymentJournalService _paymentJournal;
    private readonly ProductLocationInventoryService _productLocationInventory;
    private readonly ProductMasterLookupService _productMasterLookup;
    private readonly LocationLookupService _locationLookup;
    private readonly ProductVariantStore _productVariantStore;

    public ErpWorkflowService(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        DocumentLineStore documentLineStore,
        DocumentCalculationService documentCalculationService)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _documentLineStore = documentLineStore;
        _documentCalculationService = documentCalculationService;
        _chartAccountValidation = new ChartOfAccountValidationService(recordStore, schemaCatalog);
        _postingSetup = new ChartOfAccountPostingSetupService(recordStore, schemaCatalog);
        _paymentJournal = new PaymentJournalService(recordStore, schemaCatalog, _chartAccountValidation);
        _productLocationInventory = new ProductLocationInventoryService(recordStore, schemaCatalog);
        _productMasterLookup = new ProductMasterLookupService(recordStore, schemaCatalog);
        _locationLookup = new LocationLookupService(recordStore);
        _productVariantStore = new ProductVariantStore(DataPersistenceRuntime.Options.AppName);
    }

    public string? RecordContactOpeningPayment(
        string contactKey,
        string customerName,
        decimal paymentAmount,
        DateTime paymentDate,
        string paymentMethod,
        string paymentAccountLabel,
        DocumentPaymentRecord? paymentDetails = null)
    {
        _postingSetup.EnsureRequiredAccounts();
        return _paymentJournal.TryCreateContactOpeningPaymentVoucher(
            contactKey,
            customerName,
            paymentAmount,
            paymentDate,
            paymentMethod,
            paymentAccountLabel,
            "contacts",
            isPosted: true,
            paymentDetails: paymentDetails);
    }

    public string? RecordSalePayment(
        DataRow invoiceRow,
        ModuleSchema salesSchema,
        decimal paymentAmount,
        DateTime paymentDate,
        string paymentMethod,
        string paymentAccountLabel,
        DocumentPaymentRecord? paymentDetails = null)
    {
        _postingSetup.EnsureRequiredAccounts();
        var invoiceNo = ReadValue(invoiceRow, "invoiceNo");
        var isPosted = ReadValue(invoiceRow, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase);
        return _paymentJournal.TryCreateSalePaymentVoucher(
            invoiceNo,
            paymentAmount,
            paymentDate,
            paymentMethod,
            paymentAccountLabel,
            salesSchema.Id,
            isPosted: isPosted,
            paymentDetails: paymentDetails);
    }

    public string? RecordPurchasePayment(
        DataRow purchaseRow,
        ModuleSchema purchaseSchema,
        decimal paymentAmount,
        DateTime paymentDate,
        string paymentMethod,
        string paymentAccountLabel,
        DocumentPaymentRecord? paymentDetails = null)
    {
        _postingSetup.EnsureRequiredAccounts();
        var purchaseNo = ReadValue(purchaseRow, "purchaseNo");
        var isPosted = ReadValue(purchaseRow, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase);
        return _paymentJournal.TryCreatePurchasePaymentVoucher(
            purchaseNo,
            paymentAmount,
            paymentDate,
            paymentMethod,
            paymentAccountLabel,
            purchaseSchema.Id,
            isPosted: isPosted,
            paymentDetails: paymentDetails);
    }

    public string? RecordPurchaseReturnRefund(
        string returnNo,
        string purchaseNo,
        decimal refundAmount,
        DateTime settlementDate,
        string settlementMethod,
        string paymentAccountLabel)
    {
        _postingSetup.EnsureRequiredAccounts();
        return _paymentJournal.TryCreatePurchaseReturnRefundVoucher(
            returnNo,
            purchaseNo,
            refundAmount,
            settlementDate,
            settlementMethod,
            paymentAccountLabel,
            "purchase-returns");
    }

    public void ApplySalesReturnStock(
        IReadOnlyList<DocumentLine> previousLines,
        IReadOnlyList<DocumentLine> currentLines,
        string defaultWarehouse,
        DateTime? returnDate = null)
    {
        if (string.IsNullOrWhiteSpace(defaultWarehouse))
        {
            defaultWarehouse = "Main Warehouse";
        }

        var previousTotals = AggregateReturnLineQuantities(previousLines, defaultWarehouse);
        var currentTotals = AggregateReturnLineQuantities(currentLines, defaultWarehouse);
        var keys = previousTotals.Keys.Union(currentTotals.Keys, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var key in keys)
        {
            previousTotals.TryGetValue(key, out var previousLine);
            currentTotals.TryGetValue(key, out var currentLine);
            var previousQty = previousLine?.Quantity ?? 0m;
            var currentQty = currentLine?.Quantity ?? 0m;
            var delta = currentQty - previousQty;
            if (delta == 0m)
            {
                continue;
            }

            var line = currentLine ?? previousLine!;
            if (!ShouldTrackStock(line.Sku))
            {
                continue;
            }

            var productName = string.IsNullOrWhiteSpace(line.ProductName) ? line.Sku : line.ProductName;
            if (delta > 0m)
            {
                ApplyStockChange(
                    line.Sku,
                    productName,
                    line.Warehouse,
                    delta,
                    isInbound: true,
                    returnDate);
                continue;
            }

            ApplyStockChange(
                line.Sku,
                productName,
                line.Warehouse,
                Math.Abs(delta),
                isInbound: false,
                returnDate);
        }
    }

    public void ApplyPurchaseReturnStock(
        IReadOnlyList<DocumentLine> previousLines,
        IReadOnlyList<DocumentLine> currentLines,
        string defaultWarehouse,
        DateTime? returnDate = null)
    {
        if (string.IsNullOrWhiteSpace(defaultWarehouse))
        {
            defaultWarehouse = "Main Warehouse";
        }

        var previousTotals = AggregateReturnLineQuantities(previousLines, defaultWarehouse);
        var currentTotals = AggregateReturnLineQuantities(currentLines, defaultWarehouse);
        var keys = previousTotals.Keys.Union(currentTotals.Keys, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var key in keys)
        {
            previousTotals.TryGetValue(key, out var previousLine);
            currentTotals.TryGetValue(key, out var currentLine);
            var previousQty = previousLine?.Quantity ?? 0m;
            var currentQty = currentLine?.Quantity ?? 0m;
            var delta = currentQty - previousQty;
            if (delta == 0m)
            {
                continue;
            }

            var line = currentLine ?? previousLine!;
            if (!ShouldTrackStock(line.Sku))
            {
                continue;
            }

            var productName = string.IsNullOrWhiteSpace(line.ProductName) ? line.Sku : line.ProductName;
            if (delta > 0m)
            {
                ApplyStockChange(
                    line.Sku,
                    productName,
                    line.Warehouse,
                    delta,
                    isInbound: false,
                    returnDate);
                continue;
            }

            ApplyStockChange(
                line.Sku,
                productName,
                line.Warehouse,
                Math.Abs(delta),
                isInbound: true,
                returnDate);
        }
    }

    public bool CanPost(string moduleId) =>
        PurchaseModuleIds.Contains(moduleId) || SalesModuleIds.Contains(moduleId);

    public PostingResult Post(ModuleSchema sourceSchema, DataTable sourceTable, DataRow sourceRow)
    {
        _postingSetup.EnsureRequiredAccounts();

        if (PurchaseModuleIds.Contains(sourceSchema.Id))
        {
            return PostPurchase(sourceSchema, sourceTable, sourceRow);
        }

        if (SalesModuleIds.Contains(sourceSchema.Id))
        {
            return PostSale(sourceSchema, sourceTable, sourceRow);
        }

        throw new InvalidOperationException($"Posting workflow is not configured for module '{sourceSchema.Id}'.");
    }

    public void ApplyStockAdjustment(
        string adjustmentNo,
        string location,
        string adjustmentType,
        IReadOnlyList<StockAdjustmentLine> lines,
        DateTime adjustmentDate)
    {
        if (string.IsNullOrWhiteSpace(adjustmentNo))
        {
            throw new InvalidOperationException("Adjustment number is required.");
        }

        if (string.IsNullOrWhiteSpace(location))
        {
            throw new InvalidOperationException("Location is required for stock adjustment.");
        }

        if (lines.Count == 0)
        {
            throw new InvalidOperationException("At least one adjustment line is required.");
        }

        foreach (var line in lines)
        {
            if (line.AdjustedQuantity < 0)
            {
                throw new InvalidOperationException($"Adjusted quantity cannot be negative for product '{line.ProductName}'.");
            }

            var sku = string.IsNullOrWhiteSpace(line.Sku) ? line.ProductName : line.Sku;
            SetStockQuantity(
                sku,
                string.IsNullOrWhiteSpace(line.ProductName) ? sku : line.ProductName,
                location,
                line.AdjustedQuantity,
                adjustmentDate);
        }
    }

    public void ApplyStockTransfer(
        string transferNo,
        string fromLocation,
        string toLocation,
        IReadOnlyList<StockTransferLine> lines,
        DateTime transferDate)
    {
        if (string.IsNullOrWhiteSpace(transferNo))
        {
            throw new InvalidOperationException("Transfer number is required.");
        }

        fromLocation = _locationLookup.CanonicalizeLocation(fromLocation);
        toLocation = _locationLookup.CanonicalizeLocation(toLocation);

        if (string.IsNullOrWhiteSpace(fromLocation) || string.IsNullOrWhiteSpace(toLocation))
        {
            throw new InvalidOperationException("Both source and destination locations are required.");
        }

        if (fromLocation.Equals(toLocation, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("From and To location cannot be the same.");
        }

        if (lines.Count == 0)
        {
            throw new InvalidOperationException("At least one transfer line is required.");
        }

        foreach (var line in lines)
        {
            if (line.TransferQuantity <= 0)
            {
                throw new InvalidOperationException($"Transfer quantity must be greater than zero for product '{line.ProductName}'.");
            }

            var sku = string.IsNullOrWhiteSpace(line.Sku) ? line.ProductName : line.Sku;
            var productName = string.IsNullOrWhiteSpace(line.ProductName) ? sku : line.ProductName;

            ApplyStockChange(sku, productName, fromLocation, line.TransferQuantity, isInbound: false, transferDate);
            ApplyStockChange(sku, productName, toLocation, line.TransferQuantity, isInbound: true, transferDate);
        }
    }

    /// <summary>
    /// Reverses a previously applied stock transfer (destination → source) so deleting a
    /// transfer document restores sender/receiver stock levels.
    /// </summary>
    public void ReverseStockTransfer(
        string fromLocation,
        string toLocation,
        IReadOnlyList<StockTransferLine> lines,
        DateTime? transferDate = null)
    {
        fromLocation = _locationLookup.CanonicalizeLocation(fromLocation);
        toLocation = _locationLookup.CanonicalizeLocation(toLocation);

        if (string.IsNullOrWhiteSpace(fromLocation) || string.IsNullOrWhiteSpace(toLocation) || lines.Count == 0)
        {
            return;
        }

        var when = transferDate ?? DateTime.Today;
        foreach (var line in lines)
        {
            if (line.TransferQuantity <= 0)
            {
                continue;
            }

            var sku = string.IsNullOrWhiteSpace(line.Sku) ? line.ProductName : line.Sku;
            var productName = string.IsNullOrWhiteSpace(line.ProductName) ? sku : line.ProductName;

            // Undo: pull stock back from destination, restore sender.
            ApplyStockChange(sku, productName, toLocation, line.TransferQuantity, isInbound: false, when);
            ApplyStockChange(sku, productName, fromLocation, line.TransferQuantity, isInbound: true, when);
        }
    }

    private PostingResult PostPurchase(ModuleSchema sourceSchema, DataTable sourceTable, DataRow sourceRow)
    {
        EnsureNotPosted(sourceRow);

        var purchaseNo = ReadValue(sourceRow, "purchaseNo");
        var supplier = ReadValue(sourceRow, "supplier");
        var warehouse = ReadValue(sourceRow, "warehouse");
        if (string.IsNullOrWhiteSpace(warehouse))
        {
            warehouse = _locationLookup.ResolveDefaultLocation();
        }
        var quantity = ReadDecimal(sourceRow, "quantity", 1);
        var total = ReadDecimal(sourceRow, "grandTotal", 0);
        var taxPercent = ReadDecimal(sourceRow, "taxPercent", 0);
        var discount = ReadDecimal(sourceRow, "discount", 0);
        var purchaseDate = ReadDate(sourceRow, "purchaseDate");

        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            throw new InvalidOperationException("Purchase No is required before posting.");
        }

        if (string.IsNullOrWhiteSpace(supplier))
        {
            throw new InvalidOperationException("Supplier is required before posting.");
        }

        var detailLines = _documentLineStore.Load("purchase-lines.json", purchaseNo);
        var stockChanges = new List<string>();
        if (detailLines.Count > 0)
        {
            var totals = _documentCalculationService.Calculate(detailLines, taxPercent, discount);
            total = totals.Total;
            quantity = totals.TotalQuantity;

            if (sourceRow.Table.Columns.Contains("subtotal"))
            {
                sourceRow["subtotal"] = totals.Subtotal.ToString("0.00", CultureInfo.InvariantCulture);
            }

            if (sourceRow.Table.Columns.Contains("taxAmount"))
            {
                sourceRow["taxAmount"] = totals.TaxAmount.ToString("0.00", CultureInfo.InvariantCulture);
            }

            if (sourceRow.Table.Columns.Contains("grandTotal"))
            {
                sourceRow["grandTotal"] = totals.Total.ToString("0.00", CultureInfo.InvariantCulture);
            }

            if (sourceRow.Table.Columns.Contains("quantity"))
            {
                sourceRow["quantity"] = totals.TotalQuantity.ToString("0.##", CultureInfo.InvariantCulture);
            }

            if (sourceRow.Table.Columns.Contains("lineItemsCount"))
            {
                sourceRow["lineItemsCount"] = detailLines.Count.ToString(CultureInfo.InvariantCulture);
            }

            foreach (var line in detailLines)
            {
                if (line.Quantity <= 0)
                {
                    continue;
                }

                var lineSku = ResolveStockSku(line.Sku, line.ProductName);
                var lineProductName = string.IsNullOrWhiteSpace(line.ProductName) ? lineSku : line.ProductName;
                var lineWarehouse = string.IsNullOrWhiteSpace(line.Warehouse) ? warehouse : line.Warehouse;
                if (string.IsNullOrWhiteSpace(lineWarehouse))
                {
                    lineWarehouse = _locationLookup.ResolveDefaultLocation();
                }

                stockChanges.Add(ApplyStockChange(
                    lineSku,
                    lineProductName,
                    lineWarehouse,
                    DocumentLineQuantityHelper.GetBaseQuantity(line),
                    isInbound: true,
                    unitCostOverride: ResolvePurchaseLineUnitCost(line)));
            }
        }
        else
        {
            var sku = ReadValue(sourceRow, "sku", purchaseNo);
            var productName = ReadValue(sourceRow, "productName", sku);
            if (quantity <= 0)
            {
                throw new InvalidOperationException("Quantity must be greater than zero to post purchase.");
            }

            stockChanges.Add(ApplyStockChange(sku, productName, warehouse, quantity, isInbound: true));
        }

        if (total <= 0)
        {
            throw new InvalidOperationException("Grand Total must be greater than zero to post purchase.");
        }

        var contactSummary = ApplyContactBalanceChange(supplier, "Supplier", total);
        var inventoryAccount = _chartAccountValidation.ResolvePostingAccount("Inventory", "Asset");
        var payableAccount = _chartAccountValidation.ResolvePostingAccount("Accounts Payable", "Liability");

        var voucherNo = AppendJournalVoucher(
            referencePrefix: "PUR",
            referenceNumber: purchaseNo,
            postingDate: purchaseDate,
            debitAccount: inventoryAccount.AccountName,
            creditAccount: payableAccount.AccountName,
            amount: total,
            narration: $"Auto-posted purchase {purchaseNo}",
            sourceModule: sourceSchema.Id);

        TryAppendPurchaseTaxReclassification(sourceRow, purchaseNo, purchaseDate, sourceSchema.Id);

        MarkAsPosted(sourceRow, voucherNo);
        MarkPurchaseReceived(sourceRow);
        SaveSourceDocument(sourceSchema, sourceTable, sourceRow, "purchaseNo");

        new JournalVoucherSyncService(_recordStore, _schemaCatalog)
            .MarkVouchersPostedForDocument(purchaseNo);

        return new PostingResult
        {
            Summary = $"Purchase {purchaseNo} posted successfully.",
            Details =
            [
                $"Stock updated with {stockChanges.Count} line(s).",
                $"Supplier balance updated: {contactSummary}",
                $"Journal voucher created: {voucherNo}"
            ]
        };
    }

    private PostingResult PostSale(ModuleSchema sourceSchema, DataTable sourceTable, DataRow sourceRow)
    {
        EnsureNotPosted(sourceRow);

        var invoiceNo = ReadValue(sourceRow, "invoiceNo");
        var customer = ReadValue(sourceRow, "customer");
        var warehouse = ReadValue(sourceRow, "warehouse");
        var quantity = ReadDecimal(sourceRow, "quantity", 1);
        var invoiceTotal = ReadDecimal(sourceRow, "invoiceTotal", 0);
        var invoiceDate = ReadDate(sourceRow, "invoiceDate");
        var costAmount = ReadDecimal(sourceRow, "costAmount", 0);
        var taxPercent = ReadDecimal(sourceRow, "taxPercent", 0);
        var discount = ReadDecimal(sourceRow, "discount", 0);

        if (string.IsNullOrWhiteSpace(invoiceNo))
        {
            throw new InvalidOperationException("Invoice No is required before posting.");
        }

        if (string.IsNullOrWhiteSpace(customer))
        {
            throw new InvalidOperationException("Customer is required before posting.");
        }

        var detailLines = _documentLineStore.Load("sales-lines.json", invoiceNo);
        var stockChanges = new List<string>();
        if (detailLines.Count > 0)
        {
            var totals = _documentCalculationService.Calculate(detailLines, taxPercent, discount);
            invoiceTotal = totals.Total;
            quantity = totals.TotalQuantity;
            costAmount = totals.CostTotal;

            if (sourceRow.Table.Columns.Contains("subtotal"))
            {
                sourceRow["subtotal"] = totals.Subtotal.ToString("0.00", CultureInfo.InvariantCulture);
            }

            if (sourceRow.Table.Columns.Contains("taxAmount"))
            {
                sourceRow["taxAmount"] = totals.TaxAmount.ToString("0.00", CultureInfo.InvariantCulture);
            }

            if (sourceRow.Table.Columns.Contains("invoiceTotal"))
            {
                sourceRow["invoiceTotal"] = totals.Total.ToString("0.00", CultureInfo.InvariantCulture);
            }

            if (sourceRow.Table.Columns.Contains("quantity"))
            {
                sourceRow["quantity"] = totals.TotalQuantity.ToString("0.##", CultureInfo.InvariantCulture);
            }

            if (sourceRow.Table.Columns.Contains("costAmount"))
            {
                sourceRow["costAmount"] = totals.CostTotal.ToString("0.00", CultureInfo.InvariantCulture);
            }

            if (sourceRow.Table.Columns.Contains("lineItemsCount"))
            {
                sourceRow["lineItemsCount"] = detailLines.Count.ToString(CultureInfo.InvariantCulture);
            }

            foreach (var line in detailLines)
            {
                if (line.Quantity <= 0)
                {
                    continue;
                }

                stockChanges.Add(ApplyStockChange(
                    line.Sku,
                    string.IsNullOrWhiteSpace(line.ProductName) ? line.Sku : line.ProductName,
                    string.IsNullOrWhiteSpace(line.Warehouse) ? warehouse : line.Warehouse,
                    DocumentLineQuantityHelper.GetBaseQuantity(line),
                    isInbound: false));
            }
        }
        else
        {
            var sku = ReadValue(sourceRow, "sku", invoiceNo);
            var productName = ReadValue(sourceRow, "productName", sku);
            if (quantity <= 0)
            {
                throw new InvalidOperationException("Quantity must be greater than zero to post sale.");
            }

            stockChanges.Add(ApplyStockChange(sku, productName, warehouse, quantity, isInbound: false));
        }

        if (invoiceTotal <= 0)
        {
            throw new InvalidOperationException("Invoice Total must be greater than zero to post sale.");
        }

        var contactSummary = ApplyContactBalanceChange(customer, "Customer", invoiceTotal);

        var receivableAccount = _chartAccountValidation.ResolvePostingAccount("Accounts Receivable", "Asset");
        var salesRevenueAccount = _chartAccountValidation.ResolvePostingAccount("Sales Revenue", "Revenue");

        var invoiceVoucherNo = AppendJournalVoucher(
            referencePrefix: "SAL",
            referenceNumber: invoiceNo,
            postingDate: invoiceDate,
            debitAccount: receivableAccount.AccountName,
            creditAccount: salesRevenueAccount.AccountName,
            amount: invoiceTotal,
            narration: $"Auto-posted sales invoice {invoiceNo}",
            sourceModule: sourceSchema.Id);

        TryAppendSalesTaxReclassification(sourceRow, invoiceNo, invoiceDate, sourceSchema.Id);

        string? cogsVoucherNo = null;
        if (costAmount > 0)
        {
            var cogsAccount = _chartAccountValidation.ResolvePostingAccount("Cost of Goods Sold", "Expense");
            var inventoryAccount = _chartAccountValidation.ResolvePostingAccount("Inventory", "Asset");

            cogsVoucherNo = AppendJournalVoucher(
                referencePrefix: "COGS",
                referenceNumber: invoiceNo,
                postingDate: invoiceDate,
                debitAccount: cogsAccount.AccountName,
                creditAccount: inventoryAccount.AccountName,
                amount: costAmount,
                narration: $"COGS entry for sales invoice {invoiceNo}",
                sourceModule: sourceSchema.Id);
        }

        MarkAsPosted(sourceRow, invoiceVoucherNo);
        SaveSourceDocument(sourceSchema, sourceTable, sourceRow, "invoiceNo");

        new JournalVoucherSyncService(_recordStore, _schemaCatalog)
            .MarkVouchersPostedForDocument(invoiceNo);

        var details = new List<string>
        {
            $"Stock updated with {stockChanges.Count} line(s).",
            $"Customer balance updated: {contactSummary}",
            $"Journal voucher created: {invoiceVoucherNo}"
        };

        if (!string.IsNullOrWhiteSpace(cogsVoucherNo))
        {
            details.Add($"COGS voucher created: {cogsVoucherNo}");
        }

        var paymentAmount = ReadDecimal(sourceRow, "paymentAmount", 0);
        if (paymentAmount > 0)
        {
            var paymentDateRaw = ReadValue(sourceRow, "paymentDate");
            var paymentDate = DateTime.TryParse(
                paymentDateRaw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal,
                out var parsedPaymentDate)
                ? parsedPaymentDate
                : invoiceDate;
            var paymentVoucherNo = _paymentJournal.TryCreateSalePaymentVoucher(
                invoiceNo,
                paymentAmount,
                paymentDate,
                ReadValue(sourceRow, "paymentMethod"),
                ReadValue(sourceRow, "paymentAccount"),
                sourceSchema.Id,
                isPosted: true);
            if (!string.IsNullOrWhiteSpace(paymentVoucherNo))
            {
                details.Add($"Payment voucher created: {paymentVoucherNo}");
            }

            var paymentBalanceSummary = ApplyContactBalanceChange(customer, "Customer", -paymentAmount);
            if (!string.IsNullOrWhiteSpace(paymentBalanceSummary))
            {
                details.Add($"Customer balance updated for payment: {paymentBalanceSummary}");
            }
        }

        return new PostingResult
        {
            Summary = $"Sales invoice {invoiceNo} posted successfully.",
            Details = details
        };
    }

    public void ApplyInboundStockReceipt(
        string sku,
        string productName,
        string location,
        decimal quantity,
        DateTime? updateDate = null) =>
        ApplyStockChange(sku, productName, location, quantity, isInbound: true, updateDate);

    private string ApplyStockChange(
        string sku,
        string productName,
        string location,
        decimal quantity,
        bool isInbound,
        DateTime? updateDate = null,
        decimal? unitCostOverride = null)
    {
        sku = ResolveStockSku(sku, productName);
        if (string.IsNullOrWhiteSpace(sku))
        {
            throw new InvalidOperationException(
                $"Could not resolve SKU for product '{productName}'. Select the product from the catalog before posting.");
        }

        if (string.IsNullOrWhiteSpace(location))
        {
            location = _locationLookup.ResolveDefaultLocation();
        }

        location = _locationLookup.CanonicalizeLocation(location);

        if (!isInbound && !ShouldTrackStock(sku))
        {
            return $"{sku} at {location}: stock tracking skipped (service/non-stock item).";
        }

        var stockSchema = _schemaCatalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
        var stockTable = _recordStore.Load(stockSchema);
        var product = ResolveProductSnapshot(sku, productName);

        // Merge duplicate sku+location rows first so qty updates and ledger STOCK badges stay aligned.
        var row = ConsolidateStockRows(stockTable, sku, location, productName);

        if (row is null)
        {
            if (!isInbound)
            {
                throw new InvalidOperationException(
                    $"No stock found for SKU '{sku}' at location '{location}'. Purchase or adjust stock first.");
            }

            row = stockTable.NewRow();
            row["sku"] = sku;
            row["productName"] = productName;
            row["location"] = location;
            row["quantity"] = "0";
            if (stockTable.Columns.Contains("minimumLevel"))
            {
                row["minimumLevel"] = product.MinimumLevel.ToString("0.##", CultureInfo.InvariantCulture);
            }

            if (stockTable.Columns.Contains("status"))
            {
                row["status"] = "Normal";
            }

            if (stockTable.Columns.Contains("category"))
            {
                row["category"] = product.Category;
            }

            if (stockTable.Columns.Contains("unit"))
            {
                row["unit"] = product.Unit;
            }

            if (stockTable.Columns.Contains("costPrice"))
            {
                var initialCost = ResolveEffectiveCostPrice(
                    existingCost: 0m,
                    fallbackCost: product.CostPrice,
                    unitCostOverride: unitCostOverride);
                row["costPrice"] = initialCost.ToString("0.00", CultureInfo.InvariantCulture);
            }

            if (stockTable.Columns.Contains("value"))
            {
                row["value"] = "0.00";
            }

            if (stockTable.Columns.Contains("lastUpdated"))
            {
                row["lastUpdated"] = (updateDate ?? DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            stockTable.Rows.Add(row);
        }

        var currentQuantity = ReadDecimal(row, "quantity", 0);
        var nextQuantity = isInbound ? currentQuantity + quantity : currentQuantity - quantity;

        if (nextQuantity < 0)
        {
            throw new InvalidOperationException(
                $"Insufficient stock for SKU '{sku}' at '{location}'. Available: {currentQuantity:0.##}, requested: {quantity:0.##}.");
        }

        row["productName"] = string.IsNullOrWhiteSpace(productName) ? row["productName"] : productName;
        row["quantity"] = nextQuantity.ToString("0.##", CultureInfo.InvariantCulture);
        if (stockTable.Columns.Contains("category") && string.IsNullOrWhiteSpace(ReadValue(row, "category")))
        {
            row["category"] = product.Category;
        }

        if (stockTable.Columns.Contains("unit") && string.IsNullOrWhiteSpace(ReadValue(row, "unit")))
        {
            row["unit"] = product.Unit;
        }

        if (stockTable.Columns.Contains("costPrice"))
        {
            var existingCost = ReadDecimal(row, "costPrice", 0);
            var effectiveCost = ResolveEffectiveCostPrice(
                existingCost,
                product.CostPrice,
                unitCostOverride);
            row["costPrice"] = effectiveCost.ToString("0.00", CultureInfo.InvariantCulture);
            if (stockTable.Columns.Contains("value"))
            {
                row["value"] = (nextQuantity * effectiveCost).ToString("0.00", CultureInfo.InvariantCulture);
            }
        }

        if (stockTable.Columns.Contains("lastUpdated"))
        {
            row["lastUpdated"] = (updateDate ?? DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        var minimum = ReadDecimal(row, "minimumLevel", 0);
        if (stockTable.Columns.Contains("status"))
        {
            row["status"] = ResolveStockStatus(nextQuantity, minimum);
        }

        _recordStore.Save(stockSchema, stockTable);
        SyncProductMasterFromStockLevels(sku);

        return $"SKU={sku}, Location={location}, {currentQuantity:0.##} -> {nextQuantity:0.##}";
    }

    private void SetStockQuantity(
        string sku,
        string productName,
        string location,
        decimal targetQuantity,
        DateTime? updateDate = null)
    {
        if (targetQuantity < 0)
        {
            throw new InvalidOperationException("Stock quantity cannot be negative.");
        }

        var stockSchema = _schemaCatalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
        var stockTable = _recordStore.Load(stockSchema);
        var product = ResolveProductSnapshot(sku, productName);

        var row = FindRow(stockTable, ("sku", sku), ("location", location));
        if (row is null)
        {
            row = stockTable.NewRow();
            row["sku"] = sku;
            row["productName"] = string.IsNullOrWhiteSpace(productName) ? sku : productName;
            row["location"] = location;
            if (stockTable.Columns.Contains("minimumLevel"))
            {
                row["minimumLevel"] = product.MinimumLevel.ToString("0.##", CultureInfo.InvariantCulture);
            }

            stockTable.Rows.Add(row);
        }

        row["quantity"] = targetQuantity.ToString("0.##", CultureInfo.InvariantCulture);
        if (stockTable.Columns.Contains("productName"))
        {
            row["productName"] = string.IsNullOrWhiteSpace(productName) ? row["productName"] : productName;
        }

        if (stockTable.Columns.Contains("category"))
        {
            row["category"] = product.Category;
        }

        if (stockTable.Columns.Contains("unit"))
        {
            row["unit"] = product.Unit;
        }

        if (stockTable.Columns.Contains("costPrice"))
        {
            var existingCost = ReadDecimal(row, "costPrice", 0);
            var effectiveCost = existingCost > 0 ? existingCost : product.CostPrice;
            row["costPrice"] = effectiveCost.ToString("0.00", CultureInfo.InvariantCulture);
            if (stockTable.Columns.Contains("value"))
            {
                row["value"] = (targetQuantity * effectiveCost).ToString("0.00", CultureInfo.InvariantCulture);
            }
        }

        if (stockTable.Columns.Contains("lastUpdated"))
        {
            row["lastUpdated"] = (updateDate ?? DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        if (stockTable.Columns.Contains("status"))
        {
            var minimum = ReadDecimal(row, "minimumLevel", 0);
            row["status"] = ResolveStockStatus(targetQuantity, minimum);
        }

        _recordStore.Save(stockSchema, stockTable);
        SyncProductMasterFromStockLevels(sku);
    }

    private void SyncProductMasterFromStockLevels(string sku)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            return;
        }

        try
        {
            _productLocationInventory.RefreshProductsFromStockLevels(sku);
            _productLocationInventory.RefreshVariantParentStockAggregate(sku);
        }
        catch
        {
            // Product master sync is best-effort; stock levels remain authoritative.
        }
    }

    /// <summary>
    /// Adjusts a contact's running balance (positive increases receivable/payable, negative reduces it).
    /// </summary>
    public string AdjustContactBalance(string contactName, string contactType, decimal delta)
    {
        if (string.IsNullOrWhiteSpace(contactName) || delta == 0m)
        {
            return string.Empty;
        }

        return ApplyContactBalanceChange(contactName, contactType, delta);
    }

    private string ApplyContactBalanceChange(string contactName, string contactType, decimal amount)
    {
        var contactsSchema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
        var contactsTable = _recordStore.Load(contactsSchema);

        DataRow? row = null;
        foreach (DataRow candidate in contactsTable.Rows)
        {
            if (ContactPartyMatcher.MatchesContact(candidate, contactName))
            {
                row = candidate;
                break;
            }
        }

        if (row is null)
        {
            row = contactsTable.NewRow();
            row["contactCode"] = $"AUTO-{contactsTable.Rows.Count + 1:0000}";
            row["contactName"] = contactName;
            if (contactsTable.Columns.Contains("firstName"))
            {
                row["firstName"] = contactName;
            }

            if (contactsTable.Columns.Contains("lastName"))
            {
                row["lastName"] = string.Empty;
            }

            row["contactType"] = contactType;
            if (contactsTable.Columns.Contains("businessType"))
            {
                row["businessType"] = "Business";
            }

            if (contactsTable.Columns.Contains("manager"))
            {
                row["manager"] = "Auto";
            }

            if (contactsTable.Columns.Contains("filer"))
            {
                row["filer"] = "Filer";
            }

            row["status"] = "Active";
            row["balance"] = "0.00";
            contactsTable.Rows.Add(row);
        }

        var currentBalance = ReadDecimal(row, "balance", 0);
        var nextBalance = currentBalance + amount;
        row["balance"] = nextBalance.ToString("0.00", CultureInfo.InvariantCulture);
        if (contactsTable.Columns.Contains("contactType") && string.IsNullOrWhiteSpace(ReadValue(row, "contactType")))
        {
            row["contactType"] = contactType;
        }

        _recordStore.Save(contactsSchema, contactsTable);

        var displayName = ContactPartyMatcher.ResolveBusinessDisplayName(row);
        if (string.IsNullOrWhiteSpace(displayName))
        {
            displayName = contactName;
        }

        return $"{displayName}: {currentBalance:0.00} -> {nextBalance:0.00}";
    }

    private string AppendJournalVoucher(
        string referencePrefix,
        string referenceNumber,
        DateTime postingDate,
        string debitAccount,
        string creditAccount,
        decimal amount,
        string narration,
        string sourceModule)
    {
        var journalSchema = _schemaCatalog.GetSchemaOrDefault("accounting-journal-vouchers", "Journal Vouchers");
        var journalTable = _recordStore.Load(journalSchema);

        var voucherNo = $"AUTO-{referencePrefix}-{referenceNumber}";
        var existingVoucher = FindRow(journalTable, ("voucherNo", voucherNo));
        if (existingVoucher is not null)
        {
            voucherNo = $"AUTO-{referencePrefix}-{referenceNumber}-{DateTime.Now:HHmmss}";
        }

        var row = journalTable.NewRow();
        row["voucherNo"] = voucherNo;
        row["voucherDate"] = TransactionDateTimeHelper.ToStorage(postingDate);
        row["reference"] = referenceNumber;
        row["debitAccount"] = debitAccount;
        row["creditAccount"] = creditAccount;
        row["amount"] = amount.ToString("0.00", CultureInfo.InvariantCulture);
        row["narration"] = narration;
        if (journalTable.Columns.Contains("sourceModule"))
        {
            row["sourceModule"] = sourceModule;
        }

        if (journalTable.Columns.Contains("sourceDocument"))
        {
            row["sourceDocument"] = referenceNumber;
        }

        if (journalTable.Columns.Contains("isAutoPosted"))
        {
            row["isAutoPosted"] = "true";
        }

        journalTable.Rows.Add(row);
        _recordStore.Save(journalSchema, journalTable);

        return voucherNo;
    }

    private void TryAppendSalesTaxReclassification(
        DataRow sourceRow,
        string invoiceNo,
        DateTime postingDate,
        string sourceModule)
    {
        var taxAmount = ReadDecimal(sourceRow, "taxAmount", 0);
        if (taxAmount <= 0)
        {
            return;
        }

        if (!TryResolveOptionalPostingAccount("Sales Tax Payable", "Liability", out var taxAccount))
        {
            return;
        }

        var revenueAccount = _chartAccountValidation.ResolvePostingAccount("Sales Revenue", "Revenue");
        AppendJournalVoucher(
            referencePrefix: "SAL-TAX",
            referenceNumber: invoiceNo,
            postingDate: postingDate,
            debitAccount: revenueAccount.AccountName,
            creditAccount: taxAccount,
            amount: taxAmount,
            narration: $"Sales tax reclassification for invoice {invoiceNo}",
            sourceModule: sourceModule);
    }

    private void TryAppendPurchaseTaxReclassification(
        DataRow sourceRow,
        string purchaseNo,
        DateTime postingDate,
        string sourceModule)
    {
        var taxAmount = ResolvePurchaseTaxAmount(sourceRow);
        if (taxAmount <= 0)
        {
            return;
        }

        if (!TryResolveOptionalPostingAccount("Input Tax Receivable", "Asset", out var taxAccount))
        {
            return;
        }

        var inventoryAccount = _chartAccountValidation.ResolvePostingAccount("Inventory", "Asset");
        AppendJournalVoucher(
            referencePrefix: "PUR-TAX",
            referenceNumber: purchaseNo,
            postingDate: postingDate,
            debitAccount: taxAccount,
            creditAccount: inventoryAccount.AccountName,
            amount: taxAmount,
            narration: $"Input tax reclassification for purchase {purchaseNo}",
            sourceModule: sourceModule);
    }

    private static decimal ResolvePurchaseTaxAmount(DataRow row)
    {
        var taxAmount = ReadDecimal(row, "taxAmount", 0);
        if (taxAmount > 0)
        {
            return taxAmount;
        }

        return ReadDecimal(row, "salesTax", 0) +
               ReadDecimal(row, "additionalSalesTax", 0) +
               ReadDecimal(row, "incomeTax", 0);
    }

    private bool TryResolveOptionalPostingAccount(string accountName, string accountType, out string resolvedName)
    {
        resolvedName = string.Empty;
        try
        {
            resolvedName = _chartAccountValidation.ResolvePostingAccount(accountName, accountType).AccountName;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveStockStatus(decimal quantity, decimal minimum)
    {
        if (quantity <= 0)
        {
            return "Out of Stock";
        }

        if (minimum > 0 && quantity <= minimum)
        {
            return "Low";
        }

        return "Normal";
    }

    private static void EnsureNotPosted(DataRow row)
    {
        var status = ReadValue(row, "postingStatus");
        if (status.Equals("Posted", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("This transaction is already posted.");
        }
    }

    public static void MarkPurchaseReceived(DataRow row)
    {
        if (row.Table.Columns.Contains("status"))
        {
            row["status"] = "Received";
        }
    }

    /// <summary>
    /// Persists the posted document row without losing the post when the caller's in-memory
    /// table is stale. Posting first writes stock, contact, and journal changes (each loaded
    /// fresh), so if the final document save were rejected for optimistic-concurrency reasons
    /// (another window/operation bumped the stored version), the document would be left
    /// unmarked while stock and balances were already updated. Upserting this single row into
    /// the freshest table — retrying on concurrent bumps — keeps the post consistent.
    /// </summary>
    private void SaveSourceDocument(ModuleSchema schema, DataTable sourceTable, DataRow sourceRow, string keyColumn)
    {
        var key = sourceTable.Columns.Contains(keyColumn)
            ? sourceRow[keyColumn]?.ToString()?.Trim() ?? string.Empty
            : string.Empty;

        if (string.IsNullOrWhiteSpace(key))
        {
            _recordStore.Save(schema, sourceTable);
            return;
        }

        const int maxAttempts = 5;
        for (var attempt = 1; ; attempt++)
        {
            var latest = _recordStore.Load(schema);
            var target = FindRow(latest, (keyColumn, key));
            if (target is null)
            {
                target = latest.NewRow();
                latest.Rows.Add(target);
            }

            foreach (var field in schema.Fields)
            {
                target[field.Key] = sourceTable.Columns.Contains(field.Key)
                    ? sourceRow[field.Key]?.ToString() ?? string.Empty
                    : string.Empty;
            }

            try
            {
                _recordStore.Save(schema, latest);
                return;
            }
            catch (InvalidOperationException) when (attempt < maxAttempts)
            {
                // Another window saved between our load and save; reload the latest rows and retry.
            }
        }
    }

    private static void MarkAsPosted(DataRow row, string voucherNo)
    {
        if (row.Table.Columns.Contains("postingStatus"))
        {
            row["postingStatus"] = "Posted";
        }

        if (row.Table.Columns.Contains("postedOn"))
        {
            row["postedOn"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        if (row.Table.Columns.Contains("journalReference"))
        {
            row["journalReference"] = voucherNo;
        }

        if (row.Table.Columns.Contains("deliveryStatus") &&
            string.IsNullOrWhiteSpace(row["deliveryStatus"]?.ToString()))
        {
            row["deliveryStatus"] = "Pending";
        }
    }

    private static DataRow? FindRow(DataTable table, params (string Column, string Value)[] predicates)
    {
        foreach (DataRow row in table.Rows)
        {
            var matched = true;
            foreach (var (column, value) in predicates)
            {
                if (!table.Columns.Contains(column))
                {
                    matched = false;
                    break;
                }

                var existing = row[column]?.ToString() ?? string.Empty;
                if (!string.Equals(existing, value, StringComparison.OrdinalIgnoreCase))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                return row;
            }
        }

        return null;
    }

    /// <summary>
    /// Collapses duplicate stock-level rows for the same SKU + location into one row
    /// (summing quantities). Prevents transfers from updating only one duplicate while
    /// the ledger STOCK badge still sums all of them.
    /// </summary>
    private DataRow? ConsolidateStockRows(
        DataTable stockTable,
        string sku,
        string location,
        string productName)
    {
        var matches = stockTable.Rows.Cast<DataRow>()
            .Where(row =>
                ReadValue(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase) &&
                _locationLookup.CanonicalizeLocation(ReadValue(row, "location"))
                    .Equals(location, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (matches.Count == 0)
        {
            return null;
        }

        var keeper = matches[0];
        var totalQty = matches.Sum(row => ReadDecimal(row, "quantity", 0));
        keeper["sku"] = sku;
        keeper["location"] = location;
        if (!string.IsNullOrWhiteSpace(productName))
        {
            keeper["productName"] = productName;
        }

        keeper["quantity"] = totalQty.ToString("0.##", CultureInfo.InvariantCulture);

        for (var index = 1; index < matches.Count; index++)
        {
            stockTable.Rows.Remove(matches[index]);
        }

        return keeper;
    }

    private static string ReadValue(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static decimal ReadDecimal(DataRow row, string column, decimal fallback)
    {
        var value = ReadValue(row, column);
        return decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount)
            ? amount
            : fallback;
    }

    private static DateTime ReadDate(DataRow row, string column)
    {
        var value = ReadValue(row, column);
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
            ? date
            : DateTime.Today;
    }

    private static Dictionary<string, AggregatedReturnLine> AggregateReturnLineQuantities(
        IEnumerable<DocumentLine> lines,
        string defaultWarehouse)
    {
        var totals = new Dictionary<string, AggregatedReturnLine>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            if (line.Quantity <= 0 || string.IsNullOrWhiteSpace(line.Sku))
            {
                continue;
            }

            var sku = line.Sku.Trim();
            var warehouse = string.IsNullOrWhiteSpace(line.Warehouse) ? defaultWarehouse.Trim() : line.Warehouse.Trim();
            var key = BuildReturnLineKey(sku, warehouse);
            if (totals.TryGetValue(key, out var existing))
            {
                existing.Quantity += DocumentLineQuantityHelper.GetBaseQuantity(line);
                continue;
            }

            totals[key] = new AggregatedReturnLine
            {
                Sku = sku,
                ProductName = line.ProductName,
                Warehouse = warehouse,
                Quantity = DocumentLineQuantityHelper.GetBaseQuantity(line)
            };
        }

        return totals;
    }

    private static string BuildReturnLineKey(string sku, string warehouse) => $"{sku}|{warehouse}";

    private string ResolveStockSku(string sku, string productName) =>
        _productMasterLookup.ResolveSku(sku, productName);

    private bool ShouldTrackStock(string sku)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            return false;
        }

        var parentSku = ResolveVariantParentSku(sku);
        if (!string.IsNullOrWhiteSpace(parentSku))
        {
            return ShouldTrackStockForProductRow(parentSku);
        }

        return ShouldTrackStockForProductRow(sku.Trim());
    }

    private string? ResolveVariantParentSku(string sku)
    {
        if (!ProductVariantService.TryParseAutoVariantSku(sku, out var parentSku, out _))
        {
            return null;
        }

        var variantStore = new ProductVariantStore(DataPersistenceRuntime.Options.AppName);
        return variantStore.LoadAll()
            .Any(variant => variant.Sku.Equals(sku.Trim(), StringComparison.OrdinalIgnoreCase))
            ? parentSku
            : null;
    }

    private bool ShouldTrackStockForProductRow(string sku)
    {
        var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var productsTable = _recordStore.Load(productsSchema);
        foreach (DataRow row in productsTable.Rows)
        {
            if (!ReadValue(row, "sku").Equals(sku, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var stockType = ReadValue(row, "stockType");
            var productType = ReadValue(row, "productType");
            return !stockType.Equals("Non Stock", StringComparison.OrdinalIgnoreCase) &&
                   !productType.Equals("Service", StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private ProductSnapshot ResolveProductSnapshot(string sku, string productName)
    {
        var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var productsTable = _recordStore.Load(productsSchema);
        DataRow? parentRow = null;

        foreach (DataRow row in productsTable.Rows)
        {
            var rowSku = ReadValue(row, "sku");
            var rowName = ReadValue(row, "name");
            var bySku = !string.IsNullOrWhiteSpace(sku) && rowSku.Equals(sku, StringComparison.OrdinalIgnoreCase);
            var byName = string.IsNullOrWhiteSpace(sku) &&
                         !string.IsNullOrWhiteSpace(productName) &&
                         rowName.Equals(productName, StringComparison.OrdinalIgnoreCase);
            if (!bySku && !byName)
            {
                continue;
            }

            parentRow = row;
            return new ProductSnapshot
            {
                Category = ReadValue(row, "category"),
                Unit = ReadValue(row, "unit"),
                CostPrice = ReadDecimal(row, "costPrice", 0),
                MinimumLevel = ReadDecimal(row, "lowStockAlert", 0)
            };
        }

        if (!string.IsNullOrWhiteSpace(sku))
        {
            var variant = _productVariantStore.LoadAll()
                .FirstOrDefault(item => item.Sku.Equals(sku, StringComparison.OrdinalIgnoreCase));
            if (variant is not null)
            {
                parentRow = productsTable.Rows.Cast<DataRow>()
                    .FirstOrDefault(row => ReadValue(row, "sku").Equals(variant.ParentSku, StringComparison.OrdinalIgnoreCase));
                return new ProductSnapshot
                {
                    Category = parentRow is null ? string.Empty : ReadValue(parentRow, "category"),
                    Unit = parentRow is null ? string.Empty : ReadValue(parentRow, "unit"),
                    CostPrice = variant.CostPrice > 0
                        ? variant.CostPrice
                        : parentRow is null ? 0m : ReadDecimal(parentRow, "costPrice", 0),
                    MinimumLevel = parentRow is null ? 0m : ReadDecimal(parentRow, "lowStockAlert", 0)
                };
            }
        }

        return new ProductSnapshot();
    }

    private static decimal ResolvePurchaseLineUnitCost(DocumentLine line)
    {
        if (line.UnitCost > 0)
        {
            return line.UnitCost;
        }

        return line.UnitPrice > 0 ? line.UnitPrice : 0m;
    }

    private static decimal ResolveEffectiveCostPrice(decimal existingCost, decimal fallbackCost, decimal? unitCostOverride)
    {
        if (unitCostOverride.HasValue && unitCostOverride.Value > 0)
        {
            return unitCostOverride.Value;
        }

        if (existingCost > 0)
        {
            return existingCost;
        }

        return fallbackCost > 0 ? fallbackCost : 0m;
    }

    private sealed class ProductSnapshot
    {
        public string Category { get; init; } = string.Empty;
        public string Unit { get; init; } = string.Empty;
        public decimal CostPrice { get; init; }
        public decimal MinimumLevel { get; init; }
    }

    private sealed class AggregatedReturnLine
    {
        public string Sku { get; init; } = string.Empty;
        public string ProductName { get; init; } = string.Empty;
        public string Warehouse { get; init; } = string.Empty;
        public decimal Quantity { get; set; }
    }
}

public sealed class PostingResult
{
    public string Summary { get; init; } = string.Empty;

    public List<string> Details { get; init; } = [];
}
