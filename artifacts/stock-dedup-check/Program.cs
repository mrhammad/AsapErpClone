using System.Data;
using AsapErpClone.Wpf.Services;

var workspaceRoot = FindWorkspaceRoot(Directory.GetCurrentDirectory());
var appProjectRoot = Path.Combine(workspaceRoot, "src", "AsapErpClone.Wpf");
var runtimeBase = AppContext.BaseDirectory;

CopyDirectory(Path.Combine(appProjectRoot, "Config"), Path.Combine(runtimeBase, "Config"));
CopyDirectory(Path.Combine(appProjectRoot, "Schemas"), Path.Combine(runtimeBase, "Schemas"));

DataPersistenceRuntime.Reset();

var configuration = new ConfigurationService(runtimeBase);
var catalog = configuration.LoadSchemaCatalog();
var store = new JsonRecordStore(DataPersistenceRuntime.Options.AppName);
var schema = catalog.GetSchemaOrDefault("stock-levels", "Stock Levels");

var failures = 0;

// Pass 1: load must keep both locations for the transferred SKUs.
var table = store.Load(schema);
DumpAndCheck("after load", table, ref failures);

// Pass 2: save (previously the dedup wiped one location per SKU here), then reload.
store.Save(schema, table);
var reloaded = store.Load(schema);
DumpAndCheck("after save + reload", reloaded, ref failures);

Console.WriteLine(failures == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({failures} check(s) failed)");
return failures == 0 ? 0 : 1;

static void DumpAndCheck(string stage, DataTable table, ref int failures)
{
    Console.WriteLine($"--- {stage} ---");
    foreach (DataRow row in table.Rows)
    {
        Console.WriteLine($"  {row["sku"]} @ {row["location"]} = {row["quantity"]}");
    }

    Check(table, "PRD-0001-1", "Outlet", "6", ref failures);
    Check(table, "PRD-0001-1", "Warehouse", "2", ref failures);
    Check(table, "PRD-0001-2", "Outlet", "8", ref failures);
    Check(table, "PRD-0001-2", "Warehouse", "4", ref failures);
    Check(table, "PRD-0001-3", "Outlet", "17", ref failures);
}

static void Check(DataTable table, string sku, string location, string expectedQty, ref int failures)
{
    foreach (DataRow row in table.Rows)
    {
        if (string.Equals(row["sku"]?.ToString()?.Trim(), sku, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(row["location"]?.ToString()?.Trim(), location, StringComparison.OrdinalIgnoreCase))
        {
            var qty = row["quantity"]?.ToString()?.Trim();
            if (qty == expectedQty)
            {
                return;
            }

            Console.WriteLine($"  [FAIL] {sku} @ {location}: expected qty {expectedQty}, got {qty}");
            failures++;
            return;
        }
    }

    Console.WriteLine($"  [FAIL] {sku} @ {location}: row is missing");
    failures++;
}

static string FindWorkspaceRoot(string start)
{
    var dir = new DirectoryInfo(start);
    while (dir is not null)
    {
        if (File.Exists(Path.Combine(dir.FullName, "AsapErpClone.sln")))
        {
            return dir.FullName;
        }

        dir = dir.Parent!;
    }

    throw new InvalidOperationException("Workspace root not found.");
}

static void CopyDirectory(string source, string target)
{
    Directory.CreateDirectory(target);
    foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
    {
        var relative = Path.GetRelativePath(source, file);
        var destination = Path.Combine(target, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(file, destination, overwrite: true);
    }
}
