using System.Data;
using System.Globalization;
using System.IO;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

// Reproduces the app's "Increase" stock adjustment save flow end to end,
// then runs stock-level reconciliation, and reports whether the increase survives.

var workspaceRoot = FindWorkspaceRoot(Directory.GetCurrentDirectory());
var appProjectRoot = Path.Combine(workspaceRoot, "src", "AsapErpClone.Wpf");
var runtimeBase = AppContext.BaseDirectory;
CopyDirectory(Path.Combine(appProjectRoot, "Config"), Path.Combine(runtimeBase, "Config"));
CopyDirectory(Path.Combine(appProjectRoot, "Schemas"), Path.Combine(runtimeBase, "Schemas"));
DataPersistenceRuntime.Reset();

var configuration = new ConfigurationService(runtimeBase);
var catalog = configuration.LoadSchemaCatalog();
var store = new JsonRecordStore(DataPersistenceRuntime.Options.AppName);
var documentLineStore = new DocumentLineStore(DataPersistenceRuntime.Options.AppName);
var movementLineStore = new StockMovementLineStore(DataPersistenceRuntime.Options.AppName);
var workflowService = new ErpWorkflowService(store, catalog, documentLineStore, new DocumentCalculationService());
var movementLedger = new ProductStockMovementLedgerService(store, documentLineStore, movementLineStore, catalog);
var locationLookup = new LocationLookupService(store, catalog);
var reconciliation = new StockLevelReconciliationService(store, catalog, movementLedger, locationLookup);

const string sku = "PRD-0001-1";
const string location = "Outlet";
var adjustmentNo = $"ADJT-{DateTime.Now:HHmmss}";

var stockSchema = catalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
var adjSchema = catalog.GetSchemaOrDefault("stock-adjustments", "Stock Adjustments");

decimal ReadStock()
{
    var table = store.Load(stockSchema);
    foreach (DataRow row in table.Rows)
    {
        if ((row["sku"]?.ToString() ?? "").Equals(sku, StringComparison.OrdinalIgnoreCase) &&
            (row["location"]?.ToString() ?? "").Equals(location, StringComparison.OrdinalIgnoreCase))
        {
            return decimal.Parse(row["quantity"]?.ToString() ?? "0", CultureInfo.InvariantCulture);
        }
    }
    return -999m;
}

Console.WriteLine("--- Ledger balances vs stock levels BEFORE adjustment ---");
foreach (var s in new[] { "PRD-0001-1", "PRD-0001-2", "PRD-0001-3" })
{
    var balances = movementLedger.ComputeLedgerBalancesByLocation(s);
    var balanceText = string.Join(", ", balances.Select(pair => $"{pair.Key}={pair.Value:0.##}"));
    Console.WriteLine($"{s}: ledger [{balanceText}]");
}

var before = ReadStock();
Console.WriteLine($"Stock before: {sku}@{location} = {before}");

// 1. Wizard: ApplyStockAdjustment (Increase by 2)
var line = new StockAdjustmentLine
{
    DocumentNo = adjustmentNo,
    LineNo = 1,
    Sku = sku,
    ProductName = "Uniform - Standard / 28 / Black",
    CurrentQuantity = before,
    AdjustedQuantity = before + 2,
    Difference = 2
};
workflowService.ApplyStockAdjustment(adjustmentNo, location, "Increase", [line], DateTime.Today);
Console.WriteLine($"Stock after ApplyStockAdjustment: {ReadStock()}");

// 2. Wizard: SaveAdjustmentLines
movementLineStore.SaveAdjustmentLines(adjustmentNo, [line]);

// 3. MainWindow: add adjRow row and persist module
var adjTable = store.Load(adjSchema);
var adjRow = adjTable.NewRow();
foreach (var field in adjSchema.Fields)
{
    adjRow[field.Key] = string.Empty;
}
adjRow["adjustmentNo"] = adjustmentNo;
adjRow["adjustmentDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
adjRow["location"] = location;
adjRow["adjustmentType"] = "Increase";
adjRow["sku"] = sku;
adjRow["productName"] = line.ProductName;
adjRow["currentQty"] = before.ToString("0.##", CultureInfo.InvariantCulture);
adjRow["adjustedQty"] = (before + 2).ToString("0.##", CultureInfo.InvariantCulture);
adjRow["differenceQty"] = "2";
adjRow["lineItemsCount"] = "1";
adjRow["totalAdjustment"] = "2";
adjRow["postingStatus"] = "Posted";
adjRow["status"] = "Completed";
adjTable.Rows.Add(adjRow);
store.Save(adjSchema, adjTable);
Console.WriteLine("Adjustment adjRow persisted.");

// 4. Reconciliation pass (what MainWindow triggers on stock views / after posts)
var changed = reconciliation.ReconcileStockLevels();
Console.WriteLine($"Reconciliation changed {changed} row(s).");
var after = ReadStock();
Console.WriteLine($"Stock after reconciliation: {sku}@{location} = {after} (expected {before + 2})");

var balancesAfter = movementLedger.ComputeLedgerBalancesByLocation(sku);
Console.WriteLine($"Ledger after: [{string.Join(", ", balancesAfter.Select(p => $"{p.Key}={p.Value:0.##}"))}]");

Console.WriteLine(after == before + 2 ? "RESULT: PASS" : "RESULT: FAIL - increase did not survive");

// Cleanup: remove the adjustment adjRow + lines, restore stock quantity.
var cleanupTable = store.Load(adjSchema);
for (var i = cleanupTable.Rows.Count - 1; i >= 0; i--)
{
    if ((cleanupTable.Rows[i]["adjustmentNo"]?.ToString() ?? "").Equals(adjustmentNo, StringComparison.OrdinalIgnoreCase))
    {
        cleanupTable.Rows[i].Delete();
    }
}
store.Save(adjSchema, cleanupTable);
movementLineStore.SaveAdjustmentLines(adjustmentNo, []);
var restoreTable = store.Load(stockSchema);
foreach (DataRow row in restoreTable.Rows)
{
    if ((row["sku"]?.ToString() ?? "").Equals(sku, StringComparison.OrdinalIgnoreCase) &&
        (row["location"]?.ToString() ?? "").Equals(location, StringComparison.OrdinalIgnoreCase))
    {
        row["quantity"] = before.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
store.Save(stockSchema, restoreTable);
Console.WriteLine($"Cleanup done. Stock restored to {ReadStock()}");

Console.WriteLine();
Console.WriteLine("--- Stale-write wipe scenario ---");
// Window A loads the module, then Window B saves a new record, then Window A
// saves its stale copy. Before the fix, A's save silently wiped B's record.
var staleCopy = store.Load(adjSchema);              // "Window A" snapshot
var freshCopy = store.Load(adjSchema);              // "Window B" snapshot
var newRow = freshCopy.NewRow();
foreach (var field in adjSchema.Fields) { newRow[field.Key] = string.Empty; }
newRow["adjustmentNo"] = $"ADJW-{DateTime.Now:HHmmss}";
newRow["location"] = location;
newRow["adjustmentType"] = "Increase";
newRow["postingStatus"] = "Posted";
newRow["status"] = "Completed";
freshCopy.Rows.Add(newRow);
store.Save(adjSchema, freshCopy);                   // Window B saves record
try
{
    store.Save(adjSchema, staleCopy);               // Window A saves stale copy
    var survived = store.Load(adjSchema).Rows.Cast<DataRow>()
        .Any(r => (r["adjustmentNo"]?.ToString() ?? "").StartsWith("ADJW-", StringComparison.OrdinalIgnoreCase));
    Console.WriteLine(survived
        ? "Stale save succeeded but record survived (unexpected)."
        : "STALE WIPE REPRODUCED: Window B's record was silently deleted.");
}
catch (InvalidOperationException ex)
{
    Console.WriteLine($"Stale save rejected as expected: {ex.Message}");
}

// Cleanup the wipe-scenario record.
var wipeCleanup = store.Load(adjSchema);
for (var i = wipeCleanup.Rows.Count - 1; i >= 0; i--)
{
    if ((wipeCleanup.Rows[i]["adjustmentNo"]?.ToString() ?? "").StartsWith("ADJW-", StringComparison.OrdinalIgnoreCase))
    {
        wipeCleanup.Rows[i].Delete();
    }
}
store.Save(adjSchema, wipeCleanup);
Console.WriteLine($"Wipe-scenario cleanup done. Rows now: {store.Load(adjSchema).Rows.Count}");

Console.WriteLine();
Console.WriteLine("--- UI wizard flow repro ---");
var uiFailures = new List<string>();
var uiThread = new Thread(() =>
{
    try
    {
        AdjRepro.UiRepro.Run(store, catalog, movementLineStore, workflowService);
    }
    catch (Exception ex)
    {
        uiFailures.Add(ex.ToString());
    }
});
uiThread.SetApartmentState(ApartmentState.STA);
uiThread.Start();
uiThread.Join();
foreach (var failure in uiFailures)
{
    Console.WriteLine($"UI repro failure: {failure}");
}

static string FindWorkspaceRoot(string startDirectory)
{
    var directory = new DirectoryInfo(startDirectory);
    while (directory is not null)
    {
        if (File.Exists(Path.Combine(directory.FullName, "AsapErpClone.sln")))
        {
            return directory.FullName;
        }
        directory = directory.Parent!;
    }
    throw new DirectoryNotFoundException("Could not locate workspace root.");
}

static void CopyDirectory(string sourceDirectory, string targetDirectory)
{
    Directory.CreateDirectory(targetDirectory);
    foreach (var filePath in Directory.EnumerateFiles(sourceDirectory, "*", SearchOption.AllDirectories))
    {
        var relative = Path.GetRelativePath(sourceDirectory, filePath);
        var targetPath = Path.Combine(targetDirectory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        File.Copy(filePath, targetPath, overwrite: true);
    }
}

