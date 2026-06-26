using System.Data;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;
using Microsoft.Data.SqlClient;
using SaveSmokeRunner;

var workspaceRoot = FindWorkspaceRoot(Directory.GetCurrentDirectory());
var appProjectRoot = Path.Combine(workspaceRoot, "src", "AsapErpClone.Wpf");
var runtimeBase = AppContext.BaseDirectory;

CopyDirectory(Path.Combine(appProjectRoot, "Config"), Path.Combine(runtimeBase, "Config"));
CopyDirectory(Path.Combine(appProjectRoot, "Schemas"), Path.Combine(runtimeBase, "Schemas"));

DataPersistenceRuntime.Reset();

var configuration = new ConfigurationService(runtimeBase);
var catalog = configuration.LoadSchemaCatalog();
var store = new JsonRecordStore(DataPersistenceRuntime.Options.AppName);

var failures = new List<string>();
Console.WriteLine($"Provider mode: {DataPersistenceRuntime.Options.Mode}");
Console.WriteLine($"Testing {catalog.Modules.Count} modules...");

foreach (var schema in catalog.Modules)
{
    try
    {
        var table = store.Load(schema);
        var before = table.Rows.Count;
        store.Save(schema, table);
        var after = store.Load(schema).Rows.Count;
        Console.WriteLine($"[OK] {schema.Id} ({schema.Title}) save pass. Rows: {before} -> {after}");
    }
    catch (Exception ex)
    {
        failures.Add($"{schema.Id}: {ex.Message}");
        Console.WriteLine($"[FAIL] {schema.Id} ({schema.Title}): {ex.Message}");
    }
}

try
{
    RunContactRoundTrip(store, catalog);
    Console.WriteLine("[OK] Contacts round-trip create/save/reload/delete passed.");
}
catch (Exception ex)
{
    failures.Add($"contacts-roundtrip: {ex.Message}");
    Console.WriteLine($"[FAIL] Contacts round-trip: {ex.Message}");
}

try
{
    RunPurchasePaymentRoundTrip(store, catalog);
    Console.WriteLine("[OK] Purchase payment round-trip passed.");
}
catch (Exception ex)
{
    failures.Add($"purchase-payment: {ex.Message}");
    Console.WriteLine($"[FAIL] Purchase payment round-trip: {ex.Message}");
}

var lineStore = new DocumentLineStore(DataPersistenceRuntime.Options.AppName);
var movementLineStore = new StockMovementLineStore(DataPersistenceRuntime.Options.AppName);
var paymentStore = new DocumentPaymentStore(DataPersistenceRuntime.Options.AppName);
var loadFormInvoiceStore = new LoadFormInvoiceStore(DataPersistenceRuntime.Options.AppName);
failures.AddRange(CrudSmokeTests.RunAll(store, catalog, lineStore, movementLineStore, paymentStore, loadFormInvoiceStore));
failures.AddRange(ReportStartupSmokeTests.RunAll(store, lineStore, movementLineStore, catalog));

var loadFormInvoiceStoreForWizards = new LoadFormInvoiceStore(DataPersistenceRuntime.Options.AppName);
var wizardFailures = new List<string>();
var wizardThread = new Thread(() =>
{
    wizardFailures.AddRange(WizardUiSmokeTests.RunAll(store, catalog, lineStore, movementLineStore, loadFormInvoiceStoreForWizards));
});
wizardThread.SetApartmentState(ApartmentState.STA);
wizardThread.Start();
wizardThread.Join();
failures.AddRange(wizardFailures);

if (failures.Count > 0)
{
    Console.WriteLine();
    Console.WriteLine("Smoke test failures:");
    foreach (var failure in failures)
    {
        Console.WriteLine($" - {failure}");
    }

    Environment.ExitCode = 1;
}
else
{
    Console.WriteLine();
    Console.WriteLine("All module save, CRUD, and wizard UI smoke tests passed.");
}

static void RunPurchasePaymentRoundTrip(JsonRecordStore store, ModuleSchemaCatalog catalog)
{
    var purchases = catalog.GetSchemaOrDefault("purchases-list", "Purchases");
    var table = store.Load(purchases);
    if (table.Rows.Count == 0)
    {
        Console.WriteLine("Purchase payment test skipped: no purchase rows.");
        return;
    }

    var row = table.Rows[0];
    var purchaseNo = row.Table.Columns.Contains("purchaseNo")
        ? row["purchaseNo"]?.ToString()?.Trim() ?? string.Empty
        : string.Empty;
    if (string.IsNullOrWhiteSpace(purchaseNo))
    {
        throw new InvalidOperationException("First purchase row has no purchaseNo.");
    }

    var paymentStore = new DocumentPaymentStore(DataPersistenceRuntime.Options.AppName);
    var paymentService = new PaymentRecordingService(paymentStore);
    var totalText = (row.Table.Columns.Contains("grandTotal") ? row["grandTotal"]?.ToString() : null)
        ?.Replace(",", string.Empty, StringComparison.Ordinal) ?? "0";
    var total = decimal.TryParse(totalText, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var parsedTotal)
        ? parsedTotal
        : 0m;
    if (total <= 0)
    {
        total = 100m;
        Set(row, "grandTotal", total.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
    }

    var payment = paymentStore.AddApprovedPayment(new DocumentPaymentRecord
    {
        DocumentType = DocumentPaymentStore.PurchaseDocumentType,
        DocumentNo = purchaseNo,
        PartyName = row.Table.Columns.Contains("supplier") ? row["supplier"]?.ToString() ?? string.Empty : string.Empty,
        Amount = total,
        PaymentDate = DateTime.Today,
        PaymentMethod = "Cash",
        PaymentAccount = "Test Cash",
        ReferenceNo = "SMOKE-PAY",
        Notes = "Smoke test payment"
    });

    var documentPayments = paymentStore.GetForDocument(DocumentPaymentStore.PurchaseDocumentType, purchaseNo);
    paymentService.ApplyApprovedTotals(
        row,
        DocumentPaymentStore.PurchaseDocumentType,
        purchaseNo,
        "grandTotal",
        documentPayments);

    var status = row.Table.Columns.Contains("paymentStatus") ? row["paymentStatus"]?.ToString() : null;
    if (!string.Equals(status, "Paid", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException($"Expected paymentStatus Paid after apply, got '{status}'.");
    }

    store.Save(purchases, table);
    var reloaded = store.Load(purchases);
    var reloadedRow = reloaded.Rows.Cast<DataRow>()
        .FirstOrDefault(item => string.Equals(item["purchaseNo"]?.ToString(), purchaseNo, StringComparison.OrdinalIgnoreCase));
    if (reloadedRow is null)
    {
        throw new InvalidOperationException($"Purchase {purchaseNo} missing after reload.");
    }

    var reloadedStatus = reloadedRow.Table.Columns.Contains("paymentStatus")
        ? reloadedRow["paymentStatus"]?.ToString()
        : null;
    if (!string.Equals(reloadedStatus, "Paid", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException($"Expected persisted paymentStatus Paid, got '{reloadedStatus}'.");
    }

    var payments = paymentStore.GetForDocument(DocumentPaymentStore.PurchaseDocumentType, purchaseNo);
    var approved = payments.Where(item => item.Status.Equals("Approved", StringComparison.OrdinalIgnoreCase)).ToList();
    if (approved.Count == 0)
    {
        throw new InvalidOperationException("No approved payment found in payment store after save.");
    }

    paymentStore.SaveAll(payments.Where(item => !item.PaymentId.Equals(payment.PaymentId, StringComparison.OrdinalIgnoreCase)));
    Set(reloadedRow, "paymentStatus", "Unpaid");
    Set(reloadedRow, "paymentAmount", "0");
    store.Save(purchases, reloaded);
}

static void RunContactRoundTrip(JsonRecordStore store, ModuleSchemaCatalog catalog)
{
    var contacts = catalog.GetSchemaOrDefault("contacts", "Contacts");
    var table = store.Load(contacts);
    var marker = $"SMK-{DateTime.UtcNow:yyyyMMddHHmmssfff}";
    var row = table.NewRow();

    foreach (var field in contacts.Fields)
    {
        row[field.Key] = string.Empty;
    }

    Set(row, "contactCode", marker);
    Set(row, "contactType", "Customer");
    Set(row, "businessType", "Individual");
    Set(row, "contactName", $"Smoke {marker}");
    Set(row, "firstName", "Smoke");
    Set(row, "lastName", marker);
    Set(row, "status", "Active");
    Set(row, "filer", "Filer");
    Set(row, "opening", "0.00");
    Set(row, "advance", "0.00");

    table.Rows.Add(row);
    store.Save(contacts, table);
    PrintRawContactState(marker);
    DiagnoseContactRead(contacts);

    var verify = store.Load(contacts);
    Console.WriteLine($"Contact verify row count: {verify.Rows.Count}");
    if (verify.Columns.Contains("contactCode"))
    {
        foreach (var code in verify.Rows.Cast<DataRow>().Take(5).Select(r => r["contactCode"]?.ToString() ?? string.Empty))
        {
            Console.WriteLine($" - verify code: {code}");
        }
    }
    var saved = FindByCode(verify, marker);
    if (saved is null)
    {
        throw new InvalidOperationException($"Created contact {marker} was not found after save/reload.");
    }

    saved.Delete();
    store.Save(contacts, verify);

    var cleanup = store.Load(contacts);
    if (FindByCode(cleanup, marker) is not null)
    {
        throw new InvalidOperationException($"Contact {marker} was not removed during cleanup.");
    }
}

static void PrintRawContactState(string marker)
{
    var options = DataPersistenceRuntime.Options;
    using var connection = new SqlConnection(options.SqlConnectionString);
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = "SELECT COUNT(1) FROM [dbo].[mod_contacts] WHERE [contactCode] = @code";
    command.Parameters.AddWithValue("@code", marker);
    var count = Convert.ToInt32(command.ExecuteScalar() ?? 0);
    Console.WriteLine($"Raw SQL check for {marker}: {count} row(s)");
}

static void DiagnoseContactRead(AsapErpClone.Wpf.Models.ModuleSchema contacts)
{
    var options = DataPersistenceRuntime.Options;
    using var connection = new SqlConnection(options.SqlConnectionString);
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText = "SELECT TOP 1 * FROM [dbo].[mod_contacts] ORDER BY [Id] DESC";
    using var reader = command.ExecuteReader();
    if (!reader.Read())
    {
        Console.WriteLine("Diagnose read: no rows.");
        return;
    }

    foreach (var field in contacts.Fields)
    {
        var column = ToSqlIdentifier(field.Key);
        try
        {
            var ordinal = reader.GetOrdinal(column);
            var value = reader.IsDBNull(ordinal) ? "<null>" : reader.GetString(ordinal);
            _ = value.Length;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Diagnose read field '{field.Key}' column '{column}' failed: {ex.Message}");
        }
    }
}

static string ToSqlIdentifier(string value)
{
    if (string.IsNullOrWhiteSpace(value))
    {
        return "_";
    }

    var chars = value.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
    return new string(chars.ToArray());
}

static void Set(DataRow row, string column, string value)
{
    if (row.Table.Columns.Contains(column))
    {
        row[column] = value;
    }
}

static DataRow? FindByCode(DataTable table, string code)
{
    if (!table.Columns.Contains("contactCode"))
    {
        return null;
    }

    return table.Rows.Cast<DataRow>().FirstOrDefault(row =>
        string.Equals(row["contactCode"]?.ToString(), code, StringComparison.OrdinalIgnoreCase));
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

        directory = directory.Parent;
    }

    throw new DirectoryNotFoundException("Could not locate workspace root with AsapErpClone.sln.");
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
