using System.Data;
using System.Globalization;
using System.IO;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

var workspaceRoot = FindWorkspaceRoot(Directory.GetCurrentDirectory());
var runtimeBase = AppContext.BaseDirectory;
CopyDirectory(Path.Combine(workspaceRoot, "src", "AsapErpClone.Wpf", "Config"), Path.Combine(runtimeBase, "Config"));
CopyDirectory(Path.Combine(workspaceRoot, "src", "AsapErpClone.Wpf", "Schemas"), Path.Combine(runtimeBase, "Schemas"));
DataPersistenceRuntime.Reset();

var catalog = new ConfigurationService(runtimeBase).LoadSchemaCatalog();
var store = new JsonRecordStore(DataPersistenceRuntime.Options.AppName);
var lineStore = new DocumentLineStore(DataPersistenceRuntime.Options.AppName);
var calc = new DocumentCalculationService();
var paymentStore = new DocumentPaymentStore(DataPersistenceRuntime.Options.AppName);
var paymentRecording = new PaymentRecordingService(paymentStore);
var workflow = new ErpWorkflowService(store, catalog, lineStore, calc);
var purchaseRecord = new PurchaseRecordService(store, lineStore, catalog);
var autoPost = new PurchaseAutoPostService(store, catalog, workflow, paymentStore: paymentStore);
var fulfillment = new PurchaseOrderFulfillmentService(store, lineStore, catalog);
var contactLedger = new ContactLedgerService(store, catalog);
var stockLedger = new ProductStockMovementLedgerService(store, lineStore, new StockMovementLineStore(DataPersistenceRuntime.Options.AppName), catalog);
var returnPosting = new ReturnPostingService(store, catalog);
var returnBalance = new PurchaseReturnBalanceService(store, catalog);

var marker = DateTime.Now.ToString("HHmmss");
var supplierName = $"Scenario Supplier {marker}";
var sku = $"SCN-{marker}";
var productName = $"Scenario Product {marker}";
var location = "Outlet";
const decimal unitCost = 1500m;
const decimal openingBalance = 5000m;
var issues = new List<string>();

try
{
    // Step 0: supplier opening balance
    var contactsSchema = catalog.GetSchemaOrDefault("contacts", "Contacts");
    var contacts = store.Load(contactsSchema);
    var contactRow = contacts.NewRow();
    foreach (var f in contactsSchema.Fields) contactRow[f.Key] = string.Empty;
    contactRow["contactCode"] = $"SUP-{marker}";
    contactRow["contactType"] = "Supplier";
    contactRow["contactName"] = supplierName;
    contactRow["firstName"] = supplierName;
    contactRow["status"] = "Active";
    contactRow["opening"] = openingBalance.ToString("0.00", CultureInfo.InvariantCulture);
    contactRow["advance"] = "0";
    contacts.Rows.Add(contactRow);
    store.Save(contactsSchema, contacts);
    Snapshot("1. Supplier created (opening 5000)", supplierName, sku, location, contactLedger, stockLedger, store, catalog, issues,
        expectedSupplierSigned: SupplierSigned(openingBalance), expectedStock: 0m);

    // Step 1: product zero stock
    var productsSchema = catalog.GetSchemaOrDefault("products-list", "Products");
    var products = store.Load(productsSchema);
    var productRow = products.NewRow();
    foreach (var f in productsSchema.Fields) productRow[f.Key] = string.Empty;
    productRow["sku"] = sku;
    productRow["name"] = productName;
    productRow["productType"] = "Single";
    productRow["stockType"] = "Stock Item";
    productRow["status"] = "Active";
    productRow["costPrice"] = unitCost.ToString("0.00", CultureInfo.InvariantCulture);
    productRow["salePrice"] = (unitCost * 1.2m).ToString("0.00", CultureInfo.InvariantCulture);
    productRow["stock"] = "0";
    products.Rows.Add(productRow);
    store.Save(productsSchema, products);
    Snapshot("2. Product created (stock 0)", supplierName, sku, location, contactLedger, stockLedger, store, catalog, issues,
        expectedSupplierSigned: SupplierSigned(openingBalance), expectedStock: 0m);

    // Step 2: PO 10 qty
    var poNo = $"PO-SCN-{marker}";
    var poSchema = catalog.GetSchemaOrDefault("purchase-orders-list", "Purchase Orders");
    var poTable = store.Load(poSchema);
    var poRow = poTable.NewRow();
    foreach (var f in poSchema.Fields) poRow[f.Key] = string.Empty;
    poRow["poNo"] = poNo;
    poRow["poDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    poRow["supplier"] = supplierName;
    poRow["location"] = location;
    poRow["poStatus"] = "Pending";
    poRow["orderedQty"] = "10";
    poTable.Rows.Add(poRow);
    store.Save(poSchema, poTable);
    lineStore.Save("purchase-order-lines.json", poNo, [MakeLine(poNo, sku, productName, 10, unitCost, location)]);
    Snapshot("3. PO created (10 qty)", supplierName, sku, location, contactLedger, stockLedger, store, catalog, issues,
        expectedSupplierSigned: SupplierSigned(openingBalance), expectedStock: 0m);

    // Step 3: convert 5 to paid purchase (PO conversion path — payment pending until approved)
    var pur1 = purchaseRecord.GenerateNextPurchaseNo();
    var pur1Total = unitCost * 5;
    SavePurchaseHeader(store, catalog, purchaseRecord, pur1, supplierName, location, poNo, pur1Total, 5,
        addPayment: true, paymentAmount: pur1Total, paymentStatus: "Paid");
    lineStore.Save("purchase-lines.json", pur1, [MakeLine(pur1, sku, productName, 5, unitCost, location)]);

    var pur1Values = new Dictionary<string, string?>
    {
        ["purchaseNo"] = pur1,
        ["addPayment"] = "true",
        ["paymentAmount"] = pur1Total.ToString("0.00", CultureInfo.InvariantCulture),
        ["paymentMethod"] = "Cash",
        ["paymentAccount"] = "Cash In Hand",
        ["paymentDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["purchaseDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
    };
    purchaseRecord.TryRecordPendingPaymentOnSave(paymentRecording, paymentStore, pur1Values, pur1);

    var prePost = autoPost.TryAutoPost(pur1);
    if (prePost.Posted)
        issues.Add($"Step 4: paid purchase {pur1} posted BEFORE payment approval (unexpected).");
    else if (!prePost.IsDeferred)
        issues.Add($"Step 4: paid purchase {pur1} not deferred: {prePost.ErrorMessage ?? prePost.Summary}");

    Snapshot("4a. PUR1 saved (payment pending)", supplierName, sku, location, contactLedger, stockLedger, store, catalog, issues,
        expectedSupplierSigned: SupplierSigned(openingBalance), expectedStock: 0m);

    // Approve payment + post (mimics payment supervision approval)
    var pur1Table = store.Load(catalog.GetSchemaOrDefault("purchases-list", "Purchases"));
    var pur1Row = FindRow(pur1Table, "purchaseNo", pur1)!;
    var pending = paymentStore.GetLatestPending(DocumentPaymentStore.PurchaseDocumentType, pur1)!;
    paymentRecording.ApprovePayment(
        pending,
        new PaymentApprovalResult { Approved = true, CreditDate = DateTime.Today },
        pur1Row,
        "grandTotal",
        payment =>
        {
            workflow.RecordPurchasePayment(
                pur1Row,
                catalog.GetSchemaOrDefault("purchases-list", "Purchases"),
                payment.Amount,
                DateTime.Today,
                payment.PaymentMethod,
                payment.PaymentAccount,
                payment);
            workflow.AdjustContactBalance(supplierName, "Supplier", -payment.Amount);
            return null;
        });
    store.Save(catalog.GetSchemaOrDefault("purchases-list", "Purchases"), pur1Table);

    // Post after payment approval (mimics TryPostDocumentOnPaymentApproval)
    pur1Table = store.Load(catalog.GetSchemaOrDefault("purchases-list", "Purchases"));
    pur1Row = FindRow(pur1Table, "purchaseNo", pur1)!;
    if (!ReadText(pur1Row, "postingStatus").Equals("Posted", StringComparison.OrdinalIgnoreCase))
        workflow.Post(catalog.GetSchemaOrDefault("purchases-list", "Purchases"), pur1Table, pur1Row);

    var post1 = autoPost.TryAutoPost(pur1);
    if (!post1.Posted && !post1.IsAlreadyPosted)
        issues.Add($"Step 4: paid purchase {pur1} failed to post after payment: {post1.ErrorMessage ?? post1.Summary}");
    fulfillment.SyncPurchaseOrderStatus(poNo, pur1);

    Snapshot("4. PUR1 (5 paid) posted", supplierName, sku, location, contactLedger, stockLedger, store, catalog, issues,
        expectedSupplierSigned: SupplierSigned(openingBalance), expectedStock: 5m);

    // Step 4: convert remaining 5 on credit
    var pur2 = purchaseRecord.GenerateNextPurchaseNo();
    var pur2Total = unitCost * 5;
    SavePurchaseHeader(store, catalog, purchaseRecord, pur2, supplierName, location, poNo, pur2Total, 5,
        addPayment: false, paymentAmount: 0m, paymentStatus: "Unpaid");
    lineStore.Save("purchase-lines.json", pur2, [MakeLine(pur2, sku, productName, 5, unitCost, location)]);
    var post2 = autoPost.TryAutoPost(pur2);
    if (!post2.Posted)
        issues.Add($"Step 5: credit purchase {pur2} failed to post: {post2.ErrorMessage ?? post2.Summary}");
    fulfillment.SyncPurchaseOrderStatus(poNo, pur2);

    Snapshot("5. PUR2 (5 credit) posted", supplierName, sku, location, contactLedger, stockLedger, store, catalog, issues,
        expectedSupplierSigned: SupplierSigned(openingBalance + pur2Total), expectedStock: 10m);

    // Step 5: return 5 from paid purchase with cash refund
    var ret1 = $"PRN-SCN1-{marker}";
    var returnLines1 = new List<DocumentLine> { MakeLine(ret1, sku, productName, 5, unitCost, location) };
    workflow.ApplyPurchaseReturnStock([], returnLines1, location, DateTime.Today);
    lineStore.Save("purchase-return-lines.json", ret1, returnLines1);
    returnPosting.PostPurchaseReturn(ret1, DateTime.Today, pur1Total);
    workflow.AdjustContactBalance(supplierName, "Supplier", -pur1Total);
    returnBalance.ApplyReturnDelta(pur1, ret1, pur1Total);
    SavePurchaseReturn(store, catalog, ret1, pur1, supplierName, pur1Total, pur1Total, "Completed");

    // ProcessPurchaseRefund equivalent (wizard path)
    var purTable = store.Load(catalog.GetSchemaOrDefault("purchases-list", "Purchases"));
    var pur1AfterRet = FindRow(purTable, "purchaseNo", pur1)!;
    var nextPaid = 0m;
    pur1AfterRet["paymentAmount"] = nextPaid.ToString("0.00", CultureInfo.InvariantCulture);
    pur1AfterRet["paymentStatus"] = nextPaid >= pur1Total && pur1Total > 0 ? "Paid" : nextPaid > 0 ? "Partial" : "Unpaid";
    store.Save(catalog.GetSchemaOrDefault("purchases-list", "Purchases"), purTable);
    workflow.RecordPurchaseReturnRefund(ret1, pur1, pur1Total, DateTime.Today, "Cash Received", "Cash In Hand");

    Snapshot("6. Return 5 from paid PUR1 (refund 7500)", supplierName, sku, location, contactLedger, stockLedger, store, catalog, issues,
        expectedSupplierSigned: SupplierSigned(openingBalance + pur2Total), expectedStock: 5m);

    // Step 6: return 5 from credit purchase
    var ret2 = $"PRN-SCN2-{marker}";
    var returnLines2 = new List<DocumentLine> { MakeLine(ret2, sku, productName, 5, unitCost, location) };
    workflow.ApplyPurchaseReturnStock([], returnLines2, location, DateTime.Today);
    lineStore.Save("purchase-return-lines.json", ret2, returnLines2);
    returnPosting.PostPurchaseReturn(ret2, DateTime.Today, pur2Total);
    workflow.AdjustContactBalance(supplierName, "Supplier", -pur2Total);
    returnBalance.ApplyReturnDelta(pur2, ret2, pur2Total);
    SavePurchaseReturn(store, catalog, ret2, pur2, supplierName, pur2Total, 0m, "Completed");

    Snapshot("7. Return 5 from credit PUR2 (no refund)", supplierName, sku, location, contactLedger, stockLedger, store, catalog, issues,
        expectedSupplierSigned: SupplierSigned(openingBalance), expectedStock: 0m);

    Console.WriteLine();
    if (issues.Count == 0)
        Console.WriteLine("No issues detected in scenario.");
    else
    {
        Console.WriteLine($"ISSUES ({issues.Count}):");
        foreach (var issue in issues) Console.WriteLine($"  - {issue}");
    }
}
finally
{
    Console.WriteLine("\n(Cleanup skipped — inspect DB with marker in names if needed)");
}

static void Snapshot(
    string step,
    string supplier,
    string sku,
    string location,
    ContactLedgerService contactLedger,
    ProductStockMovementLedgerService stockLedger,
    JsonRecordStore store,
    ModuleSchemaCatalog catalog,
    List<string> issues,
    decimal expectedSupplierSigned,
    decimal expectedStock)
{
    Console.WriteLine($"\n=== {step} ===");

    var contactValues = LoadContactValues(store, catalog, supplier);
    var ledger = contactLedger.Build(contactValues);
    Console.WriteLine($"Supplier ledger closing: {ledger.ClosingBalance:0.00} {ledger.ClosingSide} (signed {ledger.SignedClosingBalance:0.00}, expected {expectedSupplierSigned:0.00})");
    foreach (var line in ledger.Lines.Where(l => !l.IsClosingRow))
        Console.WriteLine($"  {line.Type,-14} {line.Reference,-30} Dr {line.Debit,8:0.00} Cr {line.Credit,8:0.00} Bal {line.BalanceDisplay}");

    if (Math.Abs(ledger.SignedClosingBalance - expectedSupplierSigned) > 0.02m)
        issues.Add($"{step}: supplier signed closing {ledger.SignedClosingBalance:0.00} != expected {expectedSupplierSigned:0.00}");

    var stockQty = ReadStockQty(store, catalog, sku, location);
    Console.WriteLine($"Stock {sku}@{location}: {stockQty:0.##} (expected {expectedStock:0.##})");
    if (Math.Abs(stockQty - expectedStock) > 0.01m)
        issues.Add($"{step}: stock {stockQty:0.##} != expected {expectedStock:0.##}");

    var movement = stockLedger.Build(new StockMovementLedgerRequest
    {
        Sku = sku,
        ProductName = productNameFor(sku),
        Location = location,
        FromDate = new DateTime(2020, 1, 1),
        ToDate = DateTime.Today
    });
    var closing = movement.Lines.LastOrDefault(l => l.IsClosingRow)?.Balance ?? movement.TransactionClosingStock;
    Console.WriteLine($"Product ledger closing @{location}: {closing:0.##} (expected {expectedStock:0.##}), txns={movement.TransactionCount}, recon diff={movement.ReconciliationDifference:0.##}");
    foreach (var line in movement.Lines.Where(l => !l.IsOpeningRow && !l.IsClosingRow))
        Console.WriteLine($"  {line.Type,-22} {line.Reference,-20} In {line.QtyIn,5:0.##} Out {line.QtyOut,5:0.##} Bal {line.Balance,5:0.##}");

    if (Math.Abs(closing - expectedStock) > 0.01m)
        issues.Add($"{step}: product ledger closing {closing:0.##} != expected {expectedStock:0.##}");
    if (Math.Abs(movement.ReconciliationDifference) > 0.01m)
        issues.Add($"{step}: stock reconciliation diff {movement.ReconciliationDifference:0.##} (ledger vs stock-levels)");
}

static string productNameFor(string sku) => sku;

static Dictionary<string, string> LoadContactValues(JsonRecordStore store, ModuleSchemaCatalog catalog, string supplier)
{
    var schema = catalog.GetSchemaOrDefault("contacts", "Contacts");
    var table = store.Load(schema);
    var row = table.Rows.Cast<DataRow>().First(r => (r["contactName"]?.ToString() ?? "").Equals(supplier, StringComparison.OrdinalIgnoreCase));
    return schema.Fields.ToDictionary(f => f.Key, f => row[f.Key]?.ToString() ?? string.Empty, StringComparer.OrdinalIgnoreCase);
}

static decimal ReadStockQty(JsonRecordStore store, ModuleSchemaCatalog catalog, string sku, string location)
{
    var schema = catalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
    foreach (DataRow row in store.Load(schema).Rows)
    {
        if ((row["sku"]?.ToString() ?? "").Equals(sku, StringComparison.OrdinalIgnoreCase) &&
            (row["location"]?.ToString() ?? "").Equals(location, StringComparison.OrdinalIgnoreCase))
        {
            return decimal.TryParse(row["quantity"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var q) ? q : 0m;
        }
    }
    return 0m;
}

static DocumentLine MakeLine(string docNo, string sku, string productName, decimal qty, decimal rate, string warehouse) => new()
{
    DocumentNo = docNo,
    LineNo = 1,
    Sku = sku,
    ProductName = productName,
    Quantity = qty,
    UnitPrice = rate,
    UnitCost = rate,
    Warehouse = warehouse
};

static void SavePurchaseHeader(
    JsonRecordStore store,
    ModuleSchemaCatalog catalog,
    PurchaseRecordService purchaseRecord,
    string purchaseNo,
    string supplier,
    string location,
    string poNo,
    decimal total,
    decimal qty,
    bool addPayment,
    decimal paymentAmount,
    string paymentStatus)
{
    purchaseRecord.SaveNewPurchaseHeader(new Dictionary<string, string?>
    {
        ["purchaseNo"] = purchaseNo,
        ["supplier"] = supplier,
        ["warehouse"] = location,
        ["purchaseOrderNo"] = poNo,
        ["purchaseDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        ["grandTotal"] = total.ToString("0.00", CultureInfo.InvariantCulture),
        ["quantity"] = qty.ToString("0.##", CultureInfo.InvariantCulture),
        ["postingStatus"] = "Draft",
        ["status"] = "Received",
        ["addPayment"] = addPayment ? "true" : "false",
        ["paymentAmount"] = paymentAmount.ToString("0.00", CultureInfo.InvariantCulture),
        ["paymentStatus"] = paymentStatus,
        ["paymentMethod"] = addPayment ? "Cash" : string.Empty,
        ["paymentAccount"] = addPayment ? "Cash In Hand" : string.Empty
    }, purchaseNo);
}

static void SavePurchaseReturn(
    JsonRecordStore store,
    ModuleSchemaCatalog catalog,
    string returnNo,
    string purchaseNo,
    string supplier,
    decimal returnAmount,
    decimal settledAmount,
    string status)
{
    var schema = catalog.GetSchemaOrDefault("purchase-returns", "Purchase Returns");
    var table = store.Load(schema);
    var row = table.NewRow();
    foreach (var f in schema.Fields) row[f.Key] = string.Empty;
    row["returnNo"] = returnNo;
    row["returnDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    row["supplier"] = supplier;
    row["referenceBill"] = purchaseNo;
    row["returnAmount"] = returnAmount.ToString("0.00", CultureInfo.InvariantCulture);
    row["settledAmount"] = settledAmount.ToString("0.00", CultureInfo.InvariantCulture);
    row["settlementStatus"] = status;
    row["status"] = status;
    if (settledAmount > 0)
    {
        row["settlementMethod"] = "Cash Received";
        row["settlementAccount"] = "Cash In Hand";
        row["lastSettlementDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
    table.Rows.Add(row);
    store.Save(schema, table);
}

static DataRow? FindRow(DataTable table, string column, string value) =>
    table.Rows.Cast<DataRow>().FirstOrDefault(r =>
        (r[column]?.ToString() ?? "").Equals(value, StringComparison.OrdinalIgnoreCase));

static string ReadText(DataRow row, string column) =>
    row.Table.Columns.Contains(column) ? row[column]?.ToString()?.Trim() ?? string.Empty : string.Empty;

static decimal SupplierSigned(decimal payableDr) => payableDr;

static string FindWorkspaceRoot(string start)
{
    var dir = new DirectoryInfo(start);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "AsapErpClone.sln"))) return dir.FullName;
        dir = dir.Parent!;
    }
    throw new DirectoryNotFoundException("workspace root not found");
}

static void CopyDirectory(string src, string dst)
{
    Directory.CreateDirectory(dst);
    foreach (var file in Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories))
    {
        var rel = Path.GetRelativePath(src, file);
        var target = Path.Combine(dst, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(file, target, true);
    }
}
