using AsapErpClone.Wpf.Services;

var workspaceRoot = FindWorkspaceRoot(Directory.GetCurrentDirectory());
var appProjectRoot = Path.Combine(workspaceRoot, "src", "AsapErpClone.Wpf");
var runtimeBase = AppContext.BaseDirectory;

CopyDirectory(Path.Combine(appProjectRoot, "Config"), Path.Combine(runtimeBase, "Config"));
CopyDirectory(Path.Combine(appProjectRoot, "Schemas"), Path.Combine(runtimeBase, "Schemas"));

DataPersistenceRuntime.Reset();
Console.WriteLine($"Provider: {DataPersistenceRuntime.Options.Mode}");
Console.WriteLine($"Connection catalog: {ExtractCatalog(DataPersistenceRuntime.Options.SqlConnectionString)}");

var configuration = new ConfigurationService(runtimeBase);
var catalog = configuration.LoadSchemaCatalog();
var store = new JsonRecordStore(DataPersistenceRuntime.Options.AppName);
var lineStore = new DocumentLineStore(DataPersistenceRuntime.Options.AppName);
var calc = new DocumentCalculationService();
var workflow = new ErpWorkflowService(store, catalog, lineStore, calc);
var repair = new PurchaseStockReceiptRepairService(store, catalog, lineStore, workflow);
var autoPost = new PurchaseAutoPostService(store, catalog, workflow, repair);

var purchases = store.Load(catalog.GetSchemaOrDefault("purchases-list", "Purchases"));
Console.WriteLine("Purchases before:");
foreach (System.Data.DataRow row in purchases.Rows)
{
    var no = row["purchaseNo"]?.ToString();
    var status = row.Table.Columns.Contains("postingStatus") ? row["postingStatus"]?.ToString() : "";
    Console.WriteLine($"  {no}: postingStatus='{status}'");
}

var posted = autoPost.TryAutoPostAllDrafts();
Console.WriteLine($"Posted draft purchases: {posted}");

purchases = store.Load(catalog.GetSchemaOrDefault("purchases-list", "Purchases"));
Console.WriteLine("Purchases after:");
foreach (System.Data.DataRow row in purchases.Rows)
{
    var no = row["purchaseNo"]?.ToString();
    var status = row.Table.Columns.Contains("postingStatus") ? row["postingStatus"]?.ToString() : "";
    var docStatus = row.Table.Columns.Contains("status") ? row["status"]?.ToString() : "";
    Console.WriteLine($"  {no}: postingStatus='{status}' status='{docStatus}'");
}

static string? ExtractCatalog(string? connectionString)
{
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        return null;
    }

    foreach (var part in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var idx = part.IndexOf('=');
        if (idx <= 0)
        {
            continue;
        }

        var key = part[..idx];
        if (key.Equals("Initial Catalog", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("Database", StringComparison.OrdinalIgnoreCase))
        {
            return part[(idx + 1)..];
        }
    }

    return null;
}

static string FindWorkspaceRoot(string start)
{
    var dir = new DirectoryInfo(start);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "src", "AsapErpClone.Wpf", "AsapErpClone.Wpf.csproj")))
        {
            return dir.FullName;
        }

        dir = dir.Parent;
    }

    throw new InvalidOperationException("Workspace root not found.");
}

static void CopyDirectory(string source, string destination)
{
    Directory.CreateDirectory(destination);
    foreach (var file in Directory.GetFiles(source))
    {
        File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: true);
    }

    foreach (var sub in Directory.GetDirectories(source))
    {
        CopyDirectory(sub, Path.Combine(destination, Path.GetFileName(sub)));
    }
}
