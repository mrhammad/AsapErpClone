using Microsoft.Data.SqlClient;

namespace AsapErpClone.Wpf.Services;

public sealed class SqlSchemaMigrationRunner
{
    private readonly DataPersistenceOptions _options;
    private readonly ModuleSchemaCatalog _schemaCatalog;

    public SqlSchemaMigrationRunner(DataPersistenceOptions options, ModuleSchemaCatalog schemaCatalog)
    {
        _options = options;
        _schemaCatalog = schemaCatalog;
    }

    public void Run()
    {
        if (!SqlPersistenceHelpers.CanUseSql(_options) || !_options.AutoMigrateSchema)
        {
            return;
        }

        SqlPersistenceHelpers.EnsureDatabaseExists(_options);

        using var connection = OpenTargetConnectionWithRetry();

        foreach (var schema in _schemaCatalog.Modules)
        {
            SqlPersistenceHelpers.EnsureModuleTable(connection, schema);
        }

        EnsureDocumentLinesTable(connection);
        EnsureStockMovementLinesTable(connection);
        EnsureDocumentPaymentsTable(connection);
        EnsureLoadFormInvoicesTable(connection);
        EnsureProductVariantsTable(connection);
        EnsurePosHeldSalesTable(connection);
        EnsureMigrationMarkersTable(connection);
        SeedExpiryAlertSettings(connection);
    }

    private void SeedExpiryAlertSettings(SqlConnection connection)
    {
        var schema = _schemaCatalog.Modules.FirstOrDefault(module =>
            module.Id.Equals(ExpiryAlertSettingsService.ModuleId, StringComparison.OrdinalIgnoreCase));
        if (schema is null)
        {
            return;
        }

        SqlPersistenceHelpers.EnsureModuleTable(connection, schema);
        var tableName = SqlPersistenceHelpers.ModuleTable(schema);
        using var command = connection.CreateCommand();
        command.CommandText = $@"
IF OBJECT_ID(N'[dbo].[{tableName}]', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM [dbo].[{tableName}])
BEGIN
    INSERT INTO [dbo].[{tableName}] ([warningDays]) VALUES (N'30 days');
END";
        command.ExecuteNonQuery();
    }

    private static void EnsurePosHeldSalesTable(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = @"
IF OBJECT_ID(N'[dbo].[PosHeldSales]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PosHeldSales](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [HoldId] NVARCHAR(120) NOT NULL,
        [HeldAt] DATETIME2 NOT NULL,
        [PayloadJson] NVARCHAR(MAX) NOT NULL
    );
    CREATE UNIQUE INDEX UX_PosHeldSales_HoldId ON [dbo].[PosHeldSales]([HoldId]);
END";
        command.ExecuteNonQuery();
    }

    private SqlConnection OpenTargetConnectionWithRetry()
    {
        var connection = SqlPersistenceHelpers.CreateConnection(_options);
        try
        {
            connection.Open();
            return connection;
        }
        catch (SqlException ex) when (ex.Number == 4060)
        {
            // If target DB is missing/not yet accessible, create it from master and retry once.
            connection.Dispose();
            SqlPersistenceHelpers.EnsureDatabaseExists(_options);
            var retry = SqlPersistenceHelpers.CreateConnection(_options);
            retry.Open();
            return retry;
        }
    }

    private static void EnsureDocumentLinesTable(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = @"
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
END";
        command.ExecuteNonQuery();
    }

    private static void EnsureStockMovementLinesTable(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = @"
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
END";
        command.ExecuteNonQuery();
    }

    private static void EnsureDocumentPaymentsTable(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = @"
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
END";
        command.ExecuteNonQuery();
    }

    private static void EnsureLoadFormInvoicesTable(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = @"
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
END";
        command.ExecuteNonQuery();
    }

    private static void EnsureProductVariantsTable(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = @"
IF OBJECT_ID(N'[dbo].[ProductVariants]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[ProductVariants](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [ParentSku] NVARCHAR(120) NOT NULL,
        [LineNo] INT NOT NULL,
        [Sku] NVARCHAR(120) NOT NULL,
        [PayloadJson] NVARCHAR(MAX) NOT NULL
    );
    CREATE INDEX IX_ProductVariants_ParentSku ON [dbo].[ProductVariants]([ParentSku], [LineNo]);
    CREATE INDEX IX_ProductVariants_Sku ON [dbo].[ProductVariants]([Sku]);
END";
        command.ExecuteNonQuery();
    }

    private static void EnsureMigrationMarkersTable(SqlConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = @"
IF OBJECT_ID(N'[dbo].[MigrationMarkers]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[MigrationMarkers](
        [MarkerKey] NVARCHAR(120) NOT NULL PRIMARY KEY,
        [MarkerValue] NVARCHAR(400) NULL,
        [UpdatedAt] DATETIME2 NOT NULL
    );
END";
        command.ExecuteNonQuery();
    }
}
