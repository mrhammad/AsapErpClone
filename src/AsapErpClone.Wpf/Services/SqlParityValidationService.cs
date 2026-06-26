using System.Text;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class SqlParityValidationService
{
    private readonly DataPersistenceOptions _options;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public SqlParityValidationService(DataPersistenceOptions options, ModuleSchemaCatalog schemaCatalog)
    {
        _options = options;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<string> Validate()
    {
        var issues = new List<string>();
        if (!SqlPersistenceHelpers.CanUseSql(_options))
        {
            issues.Add("SQL connection string is not configured.");
            return issues;
        }

        foreach (var module in _schemaCatalog.Modules)
        {
            ValidateModuleCount(module, issues);
        }

        ValidateSpecializedCount("DocumentLines", "sales-lines.json", issues);
        ValidateSpecializedCount("DocumentLines", "purchase-lines.json", issues);
        ValidateSpecializedCount("StockMovementLines", "stock-adjustment-lines.json", issues);
        ValidateSpecializedCount("StockMovementLines", "stock-transfer-lines.json", issues);
        ValidateDocumentPayments(issues);
        ValidateLoadFormInvoices(issues);

        return issues;
    }

    private void ValidateModuleCount(ModuleSchema module, List<string> issues)
    {
        var jsonRows = CountModuleJsonRows(module);
        var sqlRows = CountRows($"[dbo].[{SqlPersistenceHelpers.ModuleTable(module)}]");
        if (jsonRows != sqlRows)
        {
            issues.Add($"Module '{module.Id}' count mismatch: json={jsonRows}, sql={sqlRows}");
        }
    }

    private void ValidateSpecializedCount(string tableName, string storageFile, List<string> issues)
    {
        var jsonCount = CountJsonArray(storageFile);
        var sqlCount = CountRows($"[dbo].[{tableName}]", "[StorageFile] = @storageFile", ("@storageFile", storageFile));
        if (jsonCount != sqlCount)
        {
            issues.Add($"{storageFile} count mismatch: json={jsonCount}, sql={sqlCount}");
        }
    }

    private void ValidateDocumentPayments(List<string> issues)
    {
        var store = new DocumentPaymentStore(_options.AppName);
        var jsonCount = store.LoadAll().Count;
        var sqlCount = CountRows("[dbo].[DocumentPayments]");
        if (jsonCount != sqlCount)
        {
            issues.Add($"document-payments mismatch: json={jsonCount}, sql={sqlCount}");
        }
    }

    private void ValidateLoadFormInvoices(List<string> issues)
    {
        var jsonCount = CountJsonArray("load-form-invoices.json");
        var sqlCount = CountRows("[dbo].[LoadFormInvoices]");
        if (jsonCount != sqlCount)
        {
            issues.Add($"load-form-invoices mismatch: json={jsonCount}, sql={sqlCount}");
        }
    }

    private int CountJsonArray(string storageFile)
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            _options.AppName,
            "Data",
            storageFile);
        if (!File.Exists(path))
        {
            return 0;
        }

        try
        {
            using var stream = File.OpenRead(path);
            using var doc = System.Text.Json.JsonDocument.Parse(stream);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array
                ? doc.RootElement.GetArrayLength()
                : 0;
        }
        catch
        {
            return 0;
        }
    }

    private int CountModuleJsonRows(ModuleSchema module)
    {
        var fileName = string.IsNullOrWhiteSpace(module.StorageFile)
            ? $"{module.Id}.json"
            : module.StorageFile;
        return CountJsonArray(fileName);
    }

    private int CountRows(string tableExpression, string? whereClause = null, params (string Name, object Value)[] parameters)
    {
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var command = connection.CreateCommand();
        var builder = new StringBuilder();
        builder.Append("SELECT COUNT(1) FROM ").Append(tableExpression);
        if (!string.IsNullOrWhiteSpace(whereClause))
        {
            builder.Append(" WHERE ").Append(whereClause);
        }

        command.CommandText = builder.ToString();
        foreach (var parameter in parameters)
        {
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        }

        return Convert.ToInt32(command.ExecuteScalar() ?? 0);
    }
}
