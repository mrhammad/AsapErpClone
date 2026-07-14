using System.Data;
using System.IO;
using System.Text;
using System.Collections.Concurrent;
using Microsoft.Data.SqlClient;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

internal static class SqlPersistenceHelpers
{
    private static readonly ConcurrentDictionary<string, bool> EnsuredModuleTables = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, bool> EnsuredCustomTables = new(StringComparer.OrdinalIgnoreCase);

    public static bool CanUseSql(DataPersistenceOptions options) =>
        !string.IsNullOrWhiteSpace(options.SqlConnectionString);

    public static SqlConnection CreateConnection(DataPersistenceOptions options) =>
        new(options.SqlConnectionString);

    public static bool CanConnectForSetup(string connectionString, out string message)
    {
        try
        {
            using var connection = new SqlConnection(connectionString);
            connection.Open();
            message = "Connection successful.";
            return true;
        }
        catch (SqlException ex) when (ex.Number == 4060) // Cannot open database requested by login
        {
            if (TryOpenMasterConnection(connectionString, out var masterError))
            {
                message = "Server login is valid. Target database does not exist yet and will be created automatically.";
                return true;
            }

            message = $"Connection failed.\n\n{masterError ?? ex.Message}";
            return false;
        }
        catch (Exception ex)
        {
            message = $"Connection failed.\n\n{ex.Message}";
            return false;
        }
    }

    public static bool CanOpenTargetDatabase(string connectionString, out string message)
    {
        try
        {
            using var connection = new SqlConnection(connectionString);
            connection.Open();
            message = "Target database is reachable.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Unable to open target database.\n\n{ex.Message}";
            return false;
        }
    }

    public static void EnsureDatabaseExists(DataPersistenceOptions options)
    {
        if (!CanUseSql(options))
        {
            return;
        }

        var builder = new SqlConnectionStringBuilder(options.SqlConnectionString);
        var databaseName = builder.InitialCatalog?.Trim();
        if (string.IsNullOrWhiteSpace(databaseName))
        {
            return;
        }

        var databaseNameLiteral = databaseName.Replace("'", "''", StringComparison.Ordinal);
        var escapedDatabaseName = databaseName.Replace("]", "]]", StringComparison.Ordinal);
        builder.InitialCatalog = "master";

        using var connection = new SqlConnection(builder.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $@"
IF DB_ID(N'{databaseNameLiteral}') IS NULL
BEGIN
    CREATE DATABASE [{escapedDatabaseName}]
END";
        command.ExecuteNonQuery();
    }

    public static bool EnsureCurrentLoginCanAccessTargetDatabase(string connectionString, out string message)
    {
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            var databaseName = builder.InitialCatalog?.Trim();
            if (string.IsNullOrWhiteSpace(databaseName))
            {
                message = "Connection string has no target database name.";
                return false;
            }

            builder.InitialCatalog = "master";
            using var connection = new SqlConnection(builder.ConnectionString);
            connection.Open();

            string loginName;
            var isSysAdmin = false;
            using (var probe = connection.CreateCommand())
            {
                probe.CommandText = "SELECT SUSER_SNAME(), ISNULL(IS_SRVROLEMEMBER('sysadmin'), 0)";
                using var reader = probe.ExecuteReader();
                if (!reader.Read())
                {
                    message = "Could not resolve SQL login context.";
                    return false;
                }

                loginName = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
                isSysAdmin = !reader.IsDBNull(1) && Convert.ToInt32(reader.GetValue(1)) == 1;
            }

            // sysadmin/sa does not need explicit CREATE USER or role membership in each database
            if (isSysAdmin || loginName.Equals("sa", StringComparison.OrdinalIgnoreCase))
            {
                message = "Sysadmin login detected. Explicit database user mapping is not required.";
                return true;
            }

            using var command = connection.CreateCommand();
            command.CommandText = @"
DECLARE @dbName sysname = @p_dbName;
DECLARE @loginName sysname = SUSER_SNAME();

IF DB_ID(@dbName) IS NULL
    RETURN;

BEGIN TRY
    DECLARE @ownerSql nvarchar(max) =
        N'ALTER AUTHORIZATION ON DATABASE::' + QUOTENAME(@dbName) + N' TO ' + QUOTENAME(@loginName);
    EXEC(@ownerSql);
END TRY
BEGIN CATCH
END CATCH;

BEGIN TRY
    DECLARE @sql nvarchar(max) = N'
USE ' + QUOTENAME(@dbName) + N';

IF USER_ID(@login) IS NULL
BEGIN
    DECLARE @createUserSql nvarchar(max) =
        N''CREATE USER '' + QUOTENAME(@login) + N'' FOR LOGIN '' + QUOTENAME(@login);
    EXEC(@createUserSql);
END;

IF IS_ROLEMEMBER(N''db_owner'', @login) <> 1
BEGIN
    DECLARE @grantSql nvarchar(max) =
        N''ALTER ROLE [db_owner] ADD MEMBER '' + QUOTENAME(@login);
    EXEC(@grantSql);
END;';

    EXEC sp_executesql @sql, N'@login sysname', @login = @loginName;
END TRY
BEGIN CATCH
    THROW;
END CATCH;";
            command.Parameters.AddWithValue("@p_dbName", databaseName);
            command.ExecuteNonQuery();
            message = "Target database access configured for current SQL login.";
            return true;
        }
        catch (SqlException ex) when (ex.Message.Contains("special principal 'sa'", StringComparison.OrdinalIgnoreCase))
        {
            message = "SQL login is 'sa'. Explicit user mapping is not required and has been skipped.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Could not configure database access for current SQL login.\n\n{ex.Message}";
            return false;
        }
    }

    public static bool TargetDatabaseExists(string connectionString)
    {
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            var databaseName = builder.InitialCatalog?.Trim();
            if (string.IsNullOrWhiteSpace(databaseName))
            {
                return false;
            }

            builder.InitialCatalog = "master";
            using var connection = new SqlConnection(builder.ConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT CASE WHEN DB_ID(@dbName) IS NULL THEN 0 ELSE 1 END";
            command.Parameters.AddWithValue("@dbName", databaseName);
            var result = Convert.ToInt32(command.ExecuteScalar() ?? 0);
            return result == 1;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryOpenMasterConnection(string connectionString, out string? errorMessage)
    {
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString)
            {
                InitialCatalog = "master"
            };
            using var connection = new SqlConnection(builder.ConnectionString);
            connection.Open();
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    public static string ToSqlIdentifier(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "_";
        }

        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            builder.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
        }

        return builder.ToString();
    }

    public static string? ResolveDatabaseName(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            return string.IsNullOrWhiteSpace(builder.InitialCatalog) ? null : builder.InitialCatalog;
        }
        catch
        {
            return null;
        }
    }

    public static string ModuleTable(ModuleSchema schema)
    {
        var storageKey = ModuleStorageScope.GetStorageFileKey(schema);
        if (storageKey is not null)
        {
            var storageName = Path.GetFileNameWithoutExtension(storageKey);
            if (!string.IsNullOrWhiteSpace(storageName))
            {
                return $"mod_{ToSqlIdentifier(storageName)}";
            }
        }

        return $"mod_{ToSqlIdentifier(schema.Id)}";
    }

    public static void EnsureModuleTable(SqlConnection connection, ModuleSchema schema)
    {
        var tableName = ModuleTable(schema);
        if (!EnsuredModuleTables.ContainsKey(tableName))
        {
            using var command = connection.CreateCommand();
            command.CommandText = BuildEnsureModuleTableSql(tableName, schema);
            command.ExecuteNonQuery();
            EnsuredModuleTables[tableName] = true;
        }

        EnsureModuleTableColumns(connection, tableName, schema);
        TryMigrateLegacyModuleData(connection, schema, tableName);
    }

    private static void TryMigrateLegacyModuleData(SqlConnection connection, ModuleSchema schema, string targetTable)
    {
        if (!SqlTableExists(connection, targetTable))
        {
            return;
        }

        var columnSql = string.Join(", ", schema.Fields.Select(field => $"[{ToSqlIdentifier(field.Key)}]"));
        if (string.IsNullOrWhiteSpace(columnSql))
        {
            return;
        }

        foreach (var legacyTable in ModuleStorageScope.GetLegacySqlTables(schema))
        {
            if (!SqlTableExists(connection, legacyTable) || !SqlTableHasRows(connection, legacyTable))
            {
                continue;
            }

            var businessKeys = ModuleRowDeduplicator.GetBusinessKeyFields(schema);
            var businessKeyColumns = businessKeys
                .Select(key => $"[{ToSqlIdentifier(key)}]")
                .ToList();
            var partitionSql = businessKeyColumns.Count == 0
                ? "[Id]"
                : string.Join(", ", businessKeyColumns);
            var duplicateGuard = businessKeyColumns.Count == 0
                ? $@"NOT EXISTS (
        SELECT 1
        FROM [dbo].[{targetTable}] AS target
        WHERE target.[Id] = source.[Id])"
                : $@"NOT EXISTS (
        SELECT 1
        FROM [dbo].[{targetTable}] AS target
        WHERE {string.Join(" AND ", businessKeyColumns.Select(column => $"ISNULL(target.{column}, '') = ISNULL(source.{column}, '')"))}
          AND {string.Join(" + ", businessKeyColumns.Select(column => $"ISNULL(LTRIM(RTRIM(source.{column})), '')"))} <> '')";

            using var command = connection.CreateCommand();
            command.CommandText = $@"
;WITH ranked AS (
    SELECT
        {columnSql},
        ROW_NUMBER() OVER (
            PARTITION BY {partitionSql}
            ORDER BY [Id] DESC) AS [RowRank]
    FROM [dbo].[{legacyTable}]
)
INSERT INTO [dbo].[{targetTable}] ({columnSql})
SELECT {columnSql}
FROM ranked AS source
WHERE source.[RowRank] = 1
  AND {duplicateGuard};";
            command.ExecuteNonQuery();
        }

        DedupeSqlModuleTable(connection, schema, targetTable);
    }

    private static bool SqlTableExists(SqlConnection connection, string tableName)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT OBJECT_ID(@tableName, 'U')";
        command.Parameters.AddWithValue("@tableName", $"dbo.{tableName}");
        var result = command.ExecuteScalar();
        return result is not null and not DBNull;
    }

    private static bool SqlTableHasRows(SqlConnection connection, string tableName)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT TOP (1) 1 FROM [dbo].[{tableName}]";
        return command.ExecuteScalar() is not null;
    }

    private static void DedupeSqlModuleTable(SqlConnection connection, ModuleSchema schema, string tableName)
    {
        var businessKeys = ModuleRowDeduplicator.GetBusinessKeyFields(schema);
        if (businessKeys.Count == 0)
        {
            return;
        }

        var businessKeyColumns = businessKeys
            .Select(key => $"[{ToSqlIdentifier(key)}]")
            .ToList();
        var partitionSql = string.Join(", ", businessKeyColumns);
        var nonEmptyKeySql = string.Join(" + ", businessKeyColumns.Select(column => $"ISNULL(LTRIM(RTRIM({column})), '')"));
        using var command = connection.CreateCommand();
        command.CommandText = $@"
;WITH ranked AS (
    SELECT
        [Id],
        ROW_NUMBER() OVER (
            PARTITION BY {partitionSql}
            ORDER BY [Id] DESC) AS [RowRank]
    FROM [dbo].[{tableName}]
    WHERE {nonEmptyKeySql} <> ''
)
DELETE target
FROM [dbo].[{tableName}] AS target
INNER JOIN ranked ON ranked.[Id] = target.[Id]
WHERE ranked.[RowRank] > 1;";
        command.ExecuteNonQuery();
    }

    private static void EnsureModuleTableColumns(SqlConnection connection, string tableName, ModuleSchema schema)
    {
        foreach (var field in schema.Fields)
        {
            var columnName = ToSqlIdentifier(field.Key);
            using var command = connection.CreateCommand();
            command.CommandText = $@"
IF COL_LENGTH(N'dbo.{tableName}', N'{columnName}') IS NULL
BEGIN
    ALTER TABLE [dbo].[{tableName}] ADD [{columnName}] NVARCHAR(MAX) NULL;
END";
            command.ExecuteNonQuery();
        }
    }

    public static void EnsureCustomTable(SqlConnection connection, string tableKey, string ensureSql)
    {
        if (EnsuredCustomTables.ContainsKey(tableKey))
        {
            return;
        }

        using var command = connection.CreateCommand();
        command.CommandText = ensureSql;
        command.ExecuteNonQuery();
        EnsuredCustomTables[tableKey] = true;
    }

    public static void AcquireAppLock(SqlConnection connection, SqlTransaction transaction, string resource, int timeoutMs = 15000)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"
DECLARE @result INT;
EXEC @result = sp_getapplock
    @Resource = @resource,
    @LockMode = 'Exclusive',
    @LockOwner = 'Transaction',
    @LockTimeout = @timeoutMs,
    @DbPrincipal = 'public';
SELECT @result;";
        command.Parameters.AddWithValue("@resource", resource);
        command.Parameters.AddWithValue("@timeoutMs", timeoutMs);
        var result = Convert.ToInt32(command.ExecuteScalar() ?? -999);
        if (result < 0)
        {
            throw new InvalidOperationException(
                $"Could not acquire SQL application lock for '{resource}' (code {result}).");
        }
    }

    public static void EnsureDataVersionTable(SqlConnection connection)
    {
        EnsureCustomTable(connection, "DataVersionState", @"
IF OBJECT_ID(N'[dbo].[DataVersionState]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[DataVersionState](
        [ScopeKey] NVARCHAR(200) NOT NULL PRIMARY KEY,
        [VersionNo] BIGINT NOT NULL
    );
END");
    }

    public static long ReadDataVersion(SqlConnection connection, SqlTransaction transaction, string scopeKey, bool lockForUpdate)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = lockForUpdate
            ? @"
SELECT [VersionNo]
FROM [dbo].[DataVersionState] WITH (UPDLOCK, HOLDLOCK)
WHERE [ScopeKey] = @scopeKey"
            : @"
SELECT [VersionNo]
FROM [dbo].[DataVersionState]
WHERE [ScopeKey] = @scopeKey";
        command.Parameters.AddWithValue("@scopeKey", scopeKey);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? 0L : Convert.ToInt64(value);
    }

    public static void UpsertDataVersion(SqlConnection connection, SqlTransaction transaction, string scopeKey, long versionNo)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = @"
MERGE [dbo].[DataVersionState] AS target
USING (SELECT @scopeKey AS [ScopeKey], @versionNo AS [VersionNo]) AS source
ON target.[ScopeKey] = source.[ScopeKey]
WHEN MATCHED THEN
    UPDATE SET [VersionNo] = source.[VersionNo]
WHEN NOT MATCHED THEN
    INSERT ([ScopeKey], [VersionNo])
    VALUES (source.[ScopeKey], source.[VersionNo]);";
        command.Parameters.AddWithValue("@scopeKey", scopeKey);
        command.Parameters.AddWithValue("@versionNo", versionNo);
        command.ExecuteNonQuery();
    }

    private static string BuildEnsureModuleTableSql(string tableName, ModuleSchema schema)
    {
        var columns = string.Join(", ", schema.Fields.Select(field => $"[{ToSqlIdentifier(field.Key)}] NVARCHAR(MAX) NULL"));
        return $@"
IF OBJECT_ID(N'[dbo].[{tableName}]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[{tableName}](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY
        {(string.IsNullOrWhiteSpace(columns) ? string.Empty : ", " + columns)}
    );
END";
    }
}
