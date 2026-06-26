using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace SaveSmokeRunner;

internal static class CrudSmokeTests
{
    private static readonly HashSet<string> SkipModuleIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "sales-pos",
        "sales-create",
        "purchases-create",
        "products-create",
        "purchase-orders-create",
        "stock-levels",
        "finance-payment-supervision",
        "settings-prefixes",
        "admin-company-settings",
        "settings-load-form-control",
        "dashboard"
    };

    private static readonly HashSet<string> SkipStorageFiles = new(StringComparer.OrdinalIgnoreCase);

    static CrudSmokeTests()
    {
        foreach (var id in new[]
                 {
                     "reports-ageing-balances", "reports-stock-detail", "reports-sales-representative",
                     "reports-sell-payment", "reports-payable-receivable", "reports-cash-flow",
                     "reports-product-sales", "reports-product-purchase", "reports-sales",
                     "reports-financial", "reports-purchases", "reports-customers", "reports-suppliers",
                     "reports-stock", "reports-products"
                 })
        {
            SkipModuleIds.Add(id);
        }
    }

    private sealed record ModuleCrudProfile(
        string ModuleId,
        string KeyField,
        string? UpdateField = null);

    private static readonly ModuleCrudProfile[] Profiles =
    [
        new("contacts", "contactCode"),
        new("purchases-list", "purchaseNo"),
        new("purchase-orders-list", "poNo"),
        new("purchase-returns", "returnNo"),
        new("sales-list", "invoiceNo"),
        new("sales-orders", "orderNo"),
        new("sales-returns", "returnNo"),
        new("load-forms", "loadFormNo"),
        new("products-list", "sku", "name"),
        new("product-categories", "name"),
        new("product-brands", "name"),
        new("product-units", "name"),
        new("stock-adjustments", "adjustmentNo"),
        new("stock-transfers", "transferNo"),
        new("finance-expenses", "expenseNo", "description"),
        new("accounting-chart-of-accounts", "accountCode", "accountName"),
        new("accounting-journal-vouchers", "voucherNo", "narration"),
        new("accounting-tax-schedules", "scheduleCode", "scheduleName"),
        new("accounting-fiscal-years", "yearName", "notes"),
        new("accounting-payment-accounts", "accountName", "notes"),
        new("settings-sales-persons", "name", "phone"),
        new("settings-delivery-statuses", "statusName", "description"),
        new("admin-users", "username", "fullName"),
        new("admin-roles", "roleCode", "roleName")
    ];

    public static IReadOnlyList<string> RunAll(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        DocumentLineStore lineStore,
        StockMovementLineStore movementLineStore,
        DocumentPaymentStore paymentStore,
        LoadFormInvoiceStore loadFormInvoiceStore)
    {
        var failures = new List<string>();
        var marker = $"CRUD-{DateTime.UtcNow:yyyyMMddHHmmssfff}";

        Console.WriteLine();
        Console.WriteLine($"Running CRUD round-trips (marker={marker})...");

        foreach (var profile in Profiles)
        {
            if (SkipModuleIds.Contains(profile.ModuleId))
            {
                continue;
            }

            var schema = catalog.Modules.FirstOrDefault(m =>
                m.Id.Equals(profile.ModuleId, StringComparison.OrdinalIgnoreCase));
            if (schema is null)
            {
                failures.Add($"{profile.ModuleId}: schema not found");
                Console.WriteLine($"[FAIL] {profile.ModuleId}: schema not found");
                continue;
            }

            var storageKey = schema.StorageFile ?? $"{schema.Id}.json";
            if (!SkipStorageFiles.Add(storageKey))
            {
                Console.WriteLine($"[SKIP] {profile.ModuleId}: storage {storageKey} already tested");
                continue;
            }

            try
            {
                RunModuleCrud(store, schema, profile, marker);
                Console.WriteLine($"[OK] {profile.ModuleId} CRUD");
            }
            catch (Exception ex)
            {
                failures.Add($"{profile.ModuleId}: {ex.Message}");
                Console.WriteLine($"[FAIL] {profile.ModuleId}: {ex.Message}");
            }
        }

        try
        {
            RunDocumentLineCrud(lineStore, marker);
            Console.WriteLine("[OK] DocumentLineStore CRUD");
        }
        catch (Exception ex)
        {
            failures.Add($"document-lines: {ex.Message}");
            Console.WriteLine($"[FAIL] DocumentLineStore: {ex.Message}");
        }

        try
        {
            RunStockMovementLineCrud(movementLineStore, marker);
            Console.WriteLine("[OK] StockMovementLineStore CRUD");
        }
        catch (Exception ex)
        {
            failures.Add($"stock-movement-lines: {ex.Message}");
            Console.WriteLine($"[FAIL] StockMovementLineStore: {ex.Message}");
        }

        try
        {
            RunDocumentPaymentCrud(paymentStore, marker);
            Console.WriteLine("[OK] DocumentPaymentStore CRUD");
        }
        catch (Exception ex)
        {
            failures.Add($"document-payments: {ex.Message}");
            Console.WriteLine($"[FAIL] DocumentPaymentStore: {ex.Message}");
        }

        try
        {
            RunLoadFormInvoiceCrud(loadFormInvoiceStore, marker);
            Console.WriteLine("[OK] LoadFormInvoiceStore CRUD");
        }
        catch (Exception ex)
        {
            failures.Add($"load-form-invoices: {ex.Message}");
            Console.WriteLine($"[FAIL] LoadFormInvoiceStore: {ex.Message}");
        }

        return failures;
    }

    private static void RunModuleCrud(
        JsonRecordStore store,
        ModuleSchema schema,
        ModuleCrudProfile profile,
        string marker)
    {
        var table = store.Load(schema);
        var keyValue = BuildKeyValue(schema, profile, marker);
        var row = table.NewRow();
        PopulateRow(row, schema, profile, keyValue, marker);
        table.Rows.Add(row);
        store.Save(schema, table);

        var created = FindRow(store.Load(schema), profile.KeyField, keyValue);
        if (created is null)
        {
            throw new InvalidOperationException($"Create failed: row with {profile.KeyField}={keyValue} not found after save.");
        }

        var updateField = ResolveUpdateField(schema, profile);
        var updatedValue = $"{marker}-UPDATED";
        var updateTable = store.Load(schema);
        var updateRow = FindRow(updateTable, profile.KeyField, keyValue);
        if (updateRow is null)
        {
            throw new InvalidOperationException("Update setup failed: row not found.");
        }

        if (updateRow.Table.Columns.Contains(updateField))
        {
            updateRow[updateField] = updatedValue;
        }

        store.Save(schema, updateTable);

        var afterUpdate = FindRow(store.Load(schema), profile.KeyField, keyValue);
        if (afterUpdate is null)
        {
            throw new InvalidOperationException("Update failed: row missing after update save.");
        }

        if (afterUpdate.Table.Columns.Contains(updateField))
        {
            var actual = afterUpdate[updateField]?.ToString() ?? string.Empty;
            if (!actual.Contains("UPDATED", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Update failed: {updateField} expected to contain UPDATED, got '{actual}'.");
            }
        }

        var deleteTable = store.Load(schema);
        var deleteRow = FindRow(deleteTable, profile.KeyField, keyValue);
        if (deleteRow is null)
        {
            throw new InvalidOperationException("Delete setup failed: row not found.");
        }

        deleteRow.Delete();
        store.Save(schema, deleteTable);

        if (FindRow(store.Load(schema), profile.KeyField, keyValue) is not null)
        {
            throw new InvalidOperationException("Delete failed: row still exists after delete save.");
        }
    }

    private static void RunDocumentLineCrud(DocumentLineStore store, string marker)
    {
        const string storageFile = "purchase-lines.json";
        var docNo = $"{marker}-DOC";
        var lines = new List<DocumentLine>
        {
            new()
            {
                DocumentNo = docNo,
                LineNo = 1,
                Sku = $"{marker}-SKU",
                ProductName = "CRUD Product",
                Quantity = 2,
                UnitCost = 10,
                UnitPrice = 10,
                UnitName = "Piece"
            }
        };

        store.Save(storageFile, docNo, lines);
        var loaded = store.Load(storageFile, docNo);
        if (loaded.Count != 1 || loaded[0].Sku != $"{marker}-SKU")
        {
            throw new InvalidOperationException("Document line create/load failed.");
        }

        loaded[0].Quantity = 5;
        store.Save(storageFile, docNo, loaded);
        var updated = store.Load(storageFile, docNo);
        if (updated.Count != 1 || updated[0].Quantity != 5)
        {
            throw new InvalidOperationException("Document line update failed.");
        }

        store.Save(storageFile, docNo, []);
        if (store.Load(storageFile, docNo).Count != 0)
        {
            throw new InvalidOperationException("Document line delete failed.");
        }
    }

    private static void RunStockMovementLineCrud(StockMovementLineStore store, string marker)
    {
        var docNo = $"{marker}-ADJ";
        var lines = new List<StockAdjustmentLine>
        {
            new()
            {
                DocumentNo = docNo,
                LineNo = 1,
                Sku = $"{marker}-SKU",
                ProductName = "CRUD Product",
                AdjustedQuantity = 3
            }
        };

        store.SaveAdjustmentLines(docNo, lines);
        var loaded = store.LoadAdjustmentLines(docNo);
        if (loaded.Count != 1)
        {
            throw new InvalidOperationException("Stock movement line create/load failed.");
        }

        loaded[0].AdjustedQuantity = 7;
        store.SaveAdjustmentLines(docNo, loaded);
        if (store.LoadAdjustmentLines(docNo)[0].AdjustedQuantity != 7)
        {
            throw new InvalidOperationException("Stock movement line update failed.");
        }

        store.SaveAdjustmentLines(docNo, []);
        if (store.LoadAdjustmentLines(docNo).Count != 0)
        {
            throw new InvalidOperationException("Stock movement line delete failed.");
        }
    }

    private static void RunDocumentPaymentCrud(DocumentPaymentStore store, string marker)
    {
        var payment = new DocumentPaymentRecord
        {
            PaymentId = $"{marker}-PAY",
            DocumentType = DocumentPaymentStore.PurchaseDocumentType,
            DocumentNo = $"{marker}-PUR",
            PartyName = "CRUD Supplier",
            Amount = 50,
            PaymentDate = DateTime.Today,
            PaymentMethod = "Cash",
            PaymentAccount = "Cash",
            Status = "Approved",
            RecordedAt = DateTime.Now,
            ApprovedAt = DateTime.Now
        };

        store.AddApprovedPayment(payment);
        var loaded = store.GetById(payment.PaymentId);
        if (loaded is null)
        {
            throw new InvalidOperationException("Payment create/load failed.");
        }

        loaded.Notes = "updated";
        store.Update(loaded);
        if (store.GetById(payment.PaymentId)?.Notes != "updated")
        {
            throw new InvalidOperationException("Payment update failed.");
        }

        var remaining = store.LoadAll()
            .Where(item => !item.PaymentId.Equals(payment.PaymentId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        store.SaveAll(remaining);
        if (store.GetById(payment.PaymentId) is not null)
        {
            throw new InvalidOperationException("Payment delete failed.");
        }
    }

    private static void RunLoadFormInvoiceCrud(LoadFormInvoiceStore store, string marker)
    {
        var loadFormNo = $"{marker}-LF";
        var entries = new List<LoadFormInvoiceEntry>
        {
            new()
            {
                LoadFormNo = loadFormNo,
                LineNo = 1,
                InvoiceNo = $"{marker}-INV",
                Customer = "CRUD Customer",
                InvoiceAmount = 100
            }
        };

        store.Save(loadFormNo, entries);
        var loaded = store.Load(loadFormNo);
        if (loaded.Count != 1)
        {
            throw new InvalidOperationException("Load form invoice create/load failed.");
        }

        loaded[0].InvoiceAmount = 200;
        store.Save(loadFormNo, loaded);
        if (store.Load(loadFormNo)[0].InvoiceAmount != 200)
        {
            throw new InvalidOperationException("Load form invoice update failed.");
        }

        store.DeleteForLoadForm(loadFormNo);
        if (store.Load(loadFormNo).Count != 0)
        {
            throw new InvalidOperationException("Load form invoice delete failed.");
        }
    }

    private static string BuildKeyValue(ModuleSchema schema, ModuleCrudProfile profile, string marker) =>
        schema.Id switch
        {
            "contacts" => marker,
            "admin-users" => $"user_{marker}".ToLowerInvariant(),
            "admin-roles" => $"role_{marker}".ToLowerInvariant(),
            _ => marker
        };

    private static void PopulateRow(
        DataRow row,
        ModuleSchema schema,
        ModuleCrudProfile profile,
        string keyValue,
        string marker)
    {
        foreach (var field in schema.Fields)
        {
            row[field.Key] = field.DefaultValue ?? string.Empty;
        }

        foreach (var field in schema.Fields.Where(f => f.Required))
        {
            row[field.Key] = BuildRequiredValue(schema.Id, field.Key, keyValue, marker);
        }

        ApplyModuleDefaults(schema.Id, row, keyValue, marker);

        if (row.Table.Columns.Contains(profile.KeyField))
        {
            row[profile.KeyField] = keyValue;
        }
    }

    private static string BuildRequiredValue(string moduleId, string fieldKey, string keyValue, string marker) =>
        (moduleId, fieldKey) switch
        {
            ("contacts", "contactType") => "Customer",
            ("contacts", "firstName") => "CRUD",
            ("contacts", "contactName") => $"CRUD {marker}",
            (_, "purchaseNo") => keyValue,
            (_, "poNo") => keyValue,
            (_, "returnNo") => keyValue,
            (_, "invoiceNo") => keyValue,
            (_, "orderNo") => keyValue,
            (_, "loadFormNo") => keyValue,
            (_, "sku") => keyValue,
            (_, "name") => $"CRUD {marker}",
            (_, "adjustmentNo") => keyValue,
            (_, "transferNo") => keyValue,
            (_, "expenseNo") => keyValue,
            (_, "accountCode") => keyValue,
            (_, "voucherNo") => keyValue,
            (_, "scheduleName") => $"Schedule {marker}",
            (_, "scheduleCode") => keyValue,
            (_, "yearName") => keyValue,
            (_, "accountName") => $"Account {marker}",
            (_, "statusName") => $"Status {marker}",
            (_, "username") => keyValue,
            (_, "password") => "password",
            (_, "email") => $"{keyValue}@crud.test",
            (_, "role") => "User",
            (_, "fullName") => $"CRUD User {marker}",
            (_, "roleCode") => keyValue,
            (_, "roleName") => $"Role {marker}",
            (_, "supplier") => "CRUD Supplier",
            (_, "customer") => "CRUD Customer",
            (_, "category") => "CRUD Category",
            (_, "unit") => "Piece",
            (_, "productType") => "Single",
            (_, "stockType") => "Non Stock",
            (_, "linkedAccount") => "Cash",
            (_, "accountType") => "Asset",
            (_, "accountClass") => "Detail Account",
            (_, "debitAccount") => "Cash",
            (_, "creditAccount") => "Sales",
            (_, "location") => "Main",
            (_, "fromLocation") => "Main",
            (_, "toLocation") => "Warehouse",
            (_, "adjustmentType") => "Increase",
            (_, "grandTotal") => "100.00",
            (_, "invoiceTotal") => "100.00",
            (_, "orderTotal") => "100.00",
            (_, "poAmount") => "100.00",
            (_, "returnAmount") => "50.00",
            (_, "amount") => "100.00",
            (_, "purchaseDate") => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (_, "invoiceDate") => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (_, "orderDate") => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (_, "returnDate") => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (_, "loadFormDate") => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (_, "adjustmentDate") => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (_, "transferDate") => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (_, "expenseDate") => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (_, "voucherDate") => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (_, "poDate") => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (_, "startDate") => new DateTime(DateTime.Today.Year, 1, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            (_, "endDate") => new DateTime(DateTime.Today.Year, 12, 31).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => keyValue
        };

    private static void ApplyModuleDefaults(string moduleId, DataRow row, string keyValue, string marker)
    {
        Set(row, "contactCode", keyValue);
        Set(row, "purchaseNo", keyValue);
        Set(row, "poNo", keyValue);
        Set(row, "returnNo", keyValue);
        Set(row, "invoiceNo", keyValue);
        Set(row, "orderNo", keyValue);
        Set(row, "loadFormNo", keyValue);
        Set(row, "sku", keyValue);
        Set(row, "adjustmentNo", keyValue);
        Set(row, "transferNo", keyValue);
        Set(row, "expenseNo", keyValue);
        Set(row, "accountCode", keyValue);
        Set(row, "voucherNo", keyValue);
        Set(row, "scheduleCode", keyValue);
        Set(row, "yearName", keyValue);
        Set(row, "username", keyValue);
        Set(row, "roleCode", keyValue);
        Set(row, "status", "Active");
        Set(row, "postingStatus", "Draft");
        Set(row, "paymentStatus", "Unpaid");
        Set(row, "isSystemUser", "false");
        Set(row, "isDefault", "No");
        Set(row, "filer", "Filer");
        Set(row, "businessType", "Individual");

        if (moduleId.Equals("admin-users", StringComparison.OrdinalIgnoreCase))
        {
            Set(row, "isSystemUser", "false");
            Set(row, "username", keyValue);
        }
    }

    private static string ResolveUpdateField(ModuleSchema schema, ModuleCrudProfile profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.UpdateField))
        {
            return profile.UpdateField;
        }

        var notesField = FindNotesField(schema);
        if (!string.IsNullOrWhiteSpace(notesField) &&
            !notesField.Equals(profile.KeyField, StringComparison.OrdinalIgnoreCase))
        {
            return notesField;
        }

        var candidate = schema.Fields
            .Select(field => field.Key)
            .FirstOrDefault(key => !key.Equals(profile.KeyField, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(candidate))
        {
            throw new InvalidOperationException($"No safe update field found for module {profile.ModuleId}.");
        }

        return candidate;
    }

    private static string? FindNotesField(ModuleSchema schema) =>
        schema.Fields.FirstOrDefault(f =>
            f.Key.Contains("note", StringComparison.OrdinalIgnoreCase) ||
            f.Key.Contains("description", StringComparison.OrdinalIgnoreCase) ||
            f.Key.Equals("reason", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(f.Type, "textarea", StringComparison.OrdinalIgnoreCase))?.Key;

    private static DataRow? FindRow(DataTable table, string keyField, string keyValue) =>
        !table.Columns.Contains(keyField)
            ? null
            : table.Rows.Cast<DataRow>().FirstOrDefault(row =>
                string.Equals(row[keyField]?.ToString()?.Trim(), keyValue, StringComparison.OrdinalIgnoreCase));

    private static void Set(DataRow row, string column, string value)
    {
        if (row.Table.Columns.Contains(column))
        {
            row[column] = value;
        }
    }
}
