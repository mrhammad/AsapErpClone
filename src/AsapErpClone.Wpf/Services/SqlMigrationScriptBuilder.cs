using System.Text;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class SqlMigrationScriptBuilder
{
    public string BuildFullSchemaScript(ModuleSchemaCatalog catalog, string databaseName)
    {
        var dbName = string.IsNullOrWhiteSpace(databaseName) ? "AsapErpClone" : ToSqlName(databaseName);
        var sql = new StringBuilder();
        sql.AppendLine($"IF DB_ID(N'{dbName}') IS NULL");
        sql.AppendLine($"    CREATE DATABASE [{dbName}];");
        sql.AppendLine("GO");
        sql.AppendLine($"USE [{dbName}];");
        sql.AppendLine("GO");
        sql.AppendLine();

        foreach (var module in catalog.Modules)
        {
            var tableName = SqlPersistenceHelpers.ModuleTable(module);
            sql.AppendLine(BuildCreateTableScript(module, tableName));
            sql.AppendLine();
        }

        sql.AppendLine(BuildSpecializedTablesScript());
        sql.AppendLine();
        sql.AppendLine(BuildDefaultSettingsSeedScript(catalog));
        return sql.ToString();
    }

    public string BuildCreateTableScript(ModuleSchema schema, string? explicitTableName = null)
    {
        var tableName = string.IsNullOrWhiteSpace(explicitTableName)
            ? ToSqlName(schema.Id)
            : explicitTableName;

        var sql = new StringBuilder();
        sql.AppendLine($"IF OBJECT_ID(N'[dbo].[{tableName}]', N'U') IS NULL");
        sql.AppendLine("BEGIN");
        sql.AppendLine($"    CREATE TABLE [dbo].[{tableName}] (");
        var columnLines = new List<string>
        {
            "        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY"
        };

        foreach (var field in schema.Fields)
        {
            columnLines.Add(
                $"        [{ToSqlName(field.Key)}] {MapToSqlType(field.Type)} {(field.Required ? "NOT NULL" : "NULL")}");
        }

        columnLines.Add("        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()");
        columnLines.Add("        [UpdatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()");

        for (var index = 0; index < columnLines.Count; index++)
        {
            var comma = index == columnLines.Count - 1 ? string.Empty : ",";
            sql.AppendLine($"{columnLines[index]}{comma}");
        }

        sql.AppendLine("    );");
        sql.AppendLine("END");

        return sql.ToString();
    }

    public string BuildSpecializedTablesScript()
    {
        var sql = new StringBuilder();
        sql.AppendLine(@"
IF OBJECT_ID(N'[dbo].[DocumentLines]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DocumentLines](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [StorageFile] NVARCHAR(200) NOT NULL,
        [DocumentNo] NVARCHAR(120) NOT NULL,
        [LineNo] INT NOT NULL,
        [PayloadJson] NVARCHAR(MAX) NOT NULL
    );
    CREATE INDEX IX_DocumentLines_Storage_Doc ON [dbo].[DocumentLines]([StorageFile], [DocumentNo], [LineNo]);
END;");
        sql.AppendLine();
        sql.AppendLine(@"
IF OBJECT_ID(N'[dbo].[StockMovementLines]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[StockMovementLines](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [StorageFile] NVARCHAR(200) NOT NULL,
        [DocumentNo] NVARCHAR(120) NOT NULL,
        [LineNo] INT NOT NULL,
        [PayloadJson] NVARCHAR(MAX) NOT NULL
    );
    CREATE INDEX IX_StockMovementLines_Storage_Doc ON [dbo].[StockMovementLines]([StorageFile], [DocumentNo], [LineNo]);
END;");
        sql.AppendLine();
        sql.AppendLine(@"
IF OBJECT_ID(N'[dbo].[DocumentPayments]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DocumentPayments](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [PaymentId] NVARCHAR(120) NOT NULL,
        [DocumentType] NVARCHAR(80) NOT NULL,
        [DocumentNo] NVARCHAR(120) NOT NULL,
        [Status] NVARCHAR(40) NOT NULL,
        [RecordedAt] DATETIME2 NOT NULL,
        [Amount] DECIMAL(18,4) NOT NULL,
        [PayloadJson] NVARCHAR(MAX) NOT NULL
    );
    CREATE UNIQUE INDEX UX_DocumentPayments_PaymentId ON [dbo].[DocumentPayments]([PaymentId]);
    CREATE INDEX IX_DocumentPayments_Doc ON [dbo].[DocumentPayments]([DocumentType], [DocumentNo], [RecordedAt]);
END;");
        sql.AppendLine();
        sql.AppendLine(@"
IF OBJECT_ID(N'[dbo].[LoadFormInvoices]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[LoadFormInvoices](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [LoadFormNo] NVARCHAR(120) NOT NULL,
        [InvoiceNo] NVARCHAR(120) NOT NULL,
        [LineNo] INT NOT NULL,
        [PayloadJson] NVARCHAR(MAX) NOT NULL
    );
    CREATE INDEX IX_LoadFormInvoices_LoadFormNo ON [dbo].[LoadFormInvoices]([LoadFormNo], [LineNo]);
    CREATE INDEX IX_LoadFormInvoices_InvoiceNo ON [dbo].[LoadFormInvoices]([InvoiceNo]);
END;");
        sql.AppendLine();
        sql.AppendLine(@"
IF OBJECT_ID(N'[dbo].[MigrationMarkers]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MigrationMarkers](
        [MarkerKey] NVARCHAR(120) NOT NULL PRIMARY KEY,
        [MarkerValue] NVARCHAR(400) NULL,
        [UpdatedAt] DATETIME2 NOT NULL
    );
END;");
        return sql.ToString();
    }

    public string BuildDefaultSettingsSeedScript(ModuleSchemaCatalog catalog)
    {
        var sql = new StringBuilder();
        var expirySchema = catalog.Modules.FirstOrDefault(module =>
            module.Id.Equals(ExpiryAlertSettingsService.ModuleId, StringComparison.OrdinalIgnoreCase));
        if (expirySchema is null)
        {
            return string.Empty;
        }

        var tableName = SqlPersistenceHelpers.ModuleTable(expirySchema);
        sql.AppendLine($"-- Seed default expiry alert settings into [{tableName}] when empty.");
        sql.AppendLine($"IF OBJECT_ID(N'[dbo].[{tableName}]', N'U') IS NOT NULL");
        sql.AppendLine($"   AND NOT EXISTS (SELECT 1 FROM [dbo].[{tableName}])");
        sql.AppendLine("BEGIN");
        sql.AppendLine($"    INSERT INTO [dbo].[{tableName}] ([warningDays]) VALUES (N'30 days');");
        sql.AppendLine("END;");
        sql.AppendLine("GO");
        return sql.ToString();
    }

    private static string ToSqlName(string value)
    {
        var safe = value.Replace("-", "_", StringComparison.Ordinal)
            .Replace(" ", "_", StringComparison.Ordinal);
        return safe;
    }

    private static string MapToSqlType(string fieldType)
    {
        return fieldType.ToLowerInvariant() switch
        {
            "number" => "DECIMAL(18,2)",
            "currency" => "DECIMAL(18,2)",
            "date" => "DATE",
            "datetime" => "DATETIME2",
            "bool" => "BIT",
            "textarea" => "NVARCHAR(MAX)",
            "enum" => "NVARCHAR(128)",
            _ => "NVARCHAR(255)"
        };
    }
}
