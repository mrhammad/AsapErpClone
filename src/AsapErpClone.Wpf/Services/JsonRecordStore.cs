using System.Collections.Concurrent;
using System.Data;
using System.Globalization;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public interface IModuleRecordStore
{
    DataTable Load(ModuleSchema schema);
    void Save(ModuleSchema schema, DataTable table);
    string ResolveDataPath(ModuleSchema schema);
}

public sealed class JsonRecordStore : IModuleRecordStore
{
    private const string SqlVersionPropertyKey = "__SqlScopeVersion";
    private static readonly ConcurrentDictionary<string, DataTable> ModuleTableCache = new(StringComparer.OrdinalIgnoreCase);

    private readonly string _rootPath;
    private readonly DataPersistenceOptions _options;

    public JsonRecordStore(string appName)
    {
        _options = DataPersistenceRuntime.Options;
        if (string.IsNullOrWhiteSpace(appName))
        {
            appName = _options.AppName;
        }

        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _rootPath = Path.Combine(localData, appName, "Data");
        Directory.CreateDirectory(_rootPath);
    }

    static JsonRecordStore()
    {
        DataChangeBus.Changed += scope =>
        {
            if (scope.StartsWith("module:", StringComparison.OrdinalIgnoreCase))
            {
                ModuleTableCache.TryRemove(scope["module:".Length..], out _);
            }
            else if (scope.StartsWith("module-file:", StringComparison.OrdinalIgnoreCase))
            {
                ModuleTableCache.TryRemove(scope["module-file:".Length..], out _);
            }
        };
    }

    public DataTable Load(ModuleSchema schema)
    {
        EnsureSqlAvailable();

        DataTable table;
        var cacheKey = ModuleStorageScope.GetCacheKey(schema);
        if (ModuleTableCache.TryGetValue(cacheKey, out var cached))
        {
            table = cached.Copy();
        }
        else
        {
            table = LoadFromSql(schema);
            ModuleTableCache[cacheKey] = table.Copy();
        }

        EnsureTableColumns(table, schema);
        ModuleRowDeduplicator.DeduplicateDataTable(table, schema);
        return table;
    }

    public void Save(ModuleSchema schema, DataTable table)
    {
        EnsureSqlAvailable();
        EnsureTableColumns(table, schema);
        try
        {
            SaveToSql(schema, table);
        }
        catch (StaleModuleTableException)
        {
            // Drop the stale cache and notify open views so they reload the
            // latest rows instead of keeping (and later re-saving) old data.
            ModuleTableCache.TryRemove(ModuleStorageScope.GetCacheKey(schema), out _);
            DataChangeBus.Publish(ModuleStorageScope.GetChangeScopeKey(schema));
            throw new InvalidOperationException(
                $"'{schema.Title}' was modified in another window or session. " +
                "The view has been refreshed with the latest data — please repeat your change.");
        }

        DataChangeBus.Publish(ModuleStorageScope.GetChangeScopeKey(schema));
        ModuleTableCache.TryRemove(ModuleStorageScope.GetCacheKey(schema), out _);
    }

    private void EnsureSqlAvailable()
    {
        if (!SqlPersistenceHelpers.CanUseSql(_options))
        {
            throw new InvalidOperationException(
                "SQL Server is required. Configure Config/database.json with providerMode \"sql\" and a valid sqlConnectionString.");
        }
    }

    private DataTable LoadFromSql(ModuleSchema schema)
    {
        var table = new DataTable(schema.Title);
        foreach (var field in schema.Fields)
        {
            table.Columns.Add(field.Key, typeof(string));
        }

        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        SqlPersistenceHelpers.EnsureModuleTable(connection, schema);
        SqlPersistenceHelpers.EnsureDataVersionTable(connection);

        var tableName = SqlPersistenceHelpers.ModuleTable(schema);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT * FROM [dbo].[{tableName}] ORDER BY [Id]";
        {
            using var reader = command.ExecuteReader();

            // Map schema fields to reader ordinals, then include every remaining SQL column
            // as well. Callers sometimes load a module with a reduced ad-hoc schema (e.g.
            // supplier dropdowns); because loaded tables are cached per storage file, a
            // reduced load must never produce a table that is missing other fields —
            // otherwise those fields resurface as empty strings and can be persisted back,
            // wiping stored data (e.g. contact opening balances).
            var mappedOrdinals = new HashSet<int>();
            var columnByOrdinal = new List<(int Ordinal, string ColumnKey)>();
            foreach (var field in schema.Fields)
            {
                var columnName = SqlPersistenceHelpers.ToSqlIdentifier(field.Key);
                if (TryGetReaderOrdinal(reader, columnName, out var ordinal))
                {
                    mappedOrdinals.Add(ordinal);
                    columnByOrdinal.Add((ordinal, field.Key));
                }
            }

            for (var ordinal = 0; ordinal < reader.FieldCount; ordinal++)
            {
                if (mappedOrdinals.Contains(ordinal))
                {
                    continue;
                }

                var columnName = reader.GetName(ordinal);
                if (columnName.Equals("Id", StringComparison.OrdinalIgnoreCase) ||
                    table.Columns.Contains(columnName))
                {
                    continue;
                }

                table.Columns.Add(columnName, typeof(string));
                columnByOrdinal.Add((ordinal, columnName));
            }

            while (reader.Read())
            {
                var row = table.NewRow();
                foreach (var (ordinal, columnKey) in columnByOrdinal)
                {
                    row[columnKey] = reader.IsDBNull(ordinal)
                        ? string.Empty
                        : Convert.ToString(reader.GetValue(ordinal), CultureInfo.InvariantCulture) ?? string.Empty;
                }

                table.Rows.Add(row);
            }
        }

        using (var versionCommand = connection.CreateCommand())
        {
            versionCommand.CommandText = @"
SELECT [VersionNo]
FROM [dbo].[DataVersionState]
WHERE [ScopeKey] = @scopeKey";
            versionCommand.Parameters.AddWithValue("@scopeKey", ModuleStorageScope.GetChangeScopeKey(schema));
            var version = versionCommand.ExecuteScalar();
            table.ExtendedProperties[SqlVersionPropertyKey] = version is null or DBNull ? 0L : Convert.ToInt64(version);
        }

        ModuleRowDeduplicator.DeduplicateDataTable(table, schema);
        return table;
    }

    private void SaveToSql(ModuleSchema schema, DataTable table)
    {
        ModuleRowDeduplicator.DeduplicateDataTable(table, schema);
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        SqlPersistenceHelpers.EnsureModuleTable(connection, schema);
        SqlPersistenceHelpers.EnsureDataVersionTable(connection);
        var tableName = SqlPersistenceHelpers.ModuleTable(schema);
        var scopeKey = ModuleStorageScope.GetChangeScopeKey(schema);
        using var transaction = connection.BeginTransaction();
        SqlPersistenceHelpers.AcquireAppLock(connection, transaction, scopeKey);
        var currentVersion = SqlPersistenceHelpers.ReadDataVersion(connection, transaction, scopeKey, lockForUpdate: true);

        // Saving replaces the whole module table (delete + insert), so writing a
        // table that was loaded before another window/session saved would silently
        // wipe those newer records. Reject stale writes instead.
        if (table.ExtendedProperties[SqlVersionPropertyKey] is long loadedVersion &&
            loadedVersion != currentVersion)
        {
            transaction.Rollback();
            throw new StaleModuleTableException();
        }

        using (var deleteCommand = connection.CreateCommand())
        {
            deleteCommand.Transaction = transaction;
            deleteCommand.CommandText = $"DELETE FROM [dbo].[{tableName}]";
            deleteCommand.ExecuteNonQuery();
        }

        if (table.Rows.Count > 0)
        {
            var columnSql = string.Join(", ", schema.Fields.Select(field => $"[{SqlPersistenceHelpers.ToSqlIdentifier(field.Key)}]"));
            var parameterSql = string.Join(", ", schema.Fields.Select((_, index) => $"@p{index}"));
            using var insertCommand = connection.CreateCommand();
            insertCommand.Transaction = transaction;
            insertCommand.CommandText = $"INSERT INTO [dbo].[{tableName}] ({columnSql}) VALUES ({parameterSql})";

            for (var index = 0; index < schema.Fields.Count; index++)
            {
                insertCommand.Parameters.Add(new SqlParameter($"@p{index}", SqlDbType.NVarChar));
            }

            foreach (DataRow row in table.Rows)
            {
                if (row.RowState == DataRowState.Deleted)
                {
                    continue;
                }

                for (var index = 0; index < schema.Fields.Count; index++)
                {
                    var field = schema.Fields[index];
                    insertCommand.Parameters[index].Value = table.Columns.Contains(field.Key)
                        ? row[field.Key]?.ToString() ?? string.Empty
                        : string.Empty;
                }

                insertCommand.ExecuteNonQuery();
            }
        }

        SqlPersistenceHelpers.UpsertDataVersion(connection, transaction, scopeKey, currentVersion + 1);
        transaction.Commit();
        table.ExtendedProperties[SqlVersionPropertyKey] = currentVersion + 1;
    }

    public string ResolveDataPath(ModuleSchema schema)
    {
        var fileName = string.IsNullOrWhiteSpace(schema.StorageFile)
            ? $"{schema.Id}.json"
            : schema.StorageFile;

        return Path.Combine(_rootPath, fileName);
    }

    internal static void EnsureTableColumns(DataTable table, ModuleSchema schema)
    {
        foreach (var field in schema.Fields)
        {
            if (!table.Columns.Contains(field.Key))
            {
                table.Columns.Add(field.Key, typeof(string));
            }
        }

        foreach (DataRow row in table.Rows)
        {
            if (row.RowState == DataRowState.Deleted)
            {
                continue;
            }

            foreach (var field in schema.Fields)
            {
                if (row.IsNull(field.Key))
                {
                    row[field.Key] = string.Empty;
                }
            }
        }
    }

    private static bool TryGetReaderOrdinal(SqlDataReader reader, string columnName, out int ordinal)
    {
        try
        {
            ordinal = reader.GetOrdinal(columnName);
            return true;
        }
        catch (IndexOutOfRangeException)
        {
            ordinal = -1;
            return false;
        }
    }

    private sealed class StaleModuleTableException : Exception;
}
