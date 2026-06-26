using System.Text.Json;
using Microsoft.Data.SqlClient;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public interface ILoadFormInvoiceRepository
{
    List<LoadFormInvoiceEntry> Load(string loadFormNo);
    HashSet<string> LoadAssignedInvoiceNumbers(string? excludeLoadFormNo = null);
    void Save(string loadFormNo, IReadOnlyList<LoadFormInvoiceEntry> entries);
    void DeleteForLoadForm(string loadFormNo);
}

public sealed class LoadFormInvoiceStore : ILoadFormInvoiceRepository
{
    private const string StorageFile = "load-form-invoices.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly DataPersistenceOptions _options;

    public LoadFormInvoiceStore(string appName)
    {
        _options = DataPersistenceRuntime.Options;
        _ = appName;
    }

    public List<LoadFormInvoiceEntry> Load(string loadFormNo)
    {
        return LoadAll()
            .Where(entry => entry.LoadFormNo.Equals(loadFormNo, StringComparison.OrdinalIgnoreCase))
            .OrderBy(entry => entry.LineNo)
            .ToList();
    }

    public HashSet<string> LoadAssignedInvoiceNumbers(string? excludeLoadFormNo = null)
    {
        return LoadAll()
            .Where(entry => excludeLoadFormNo is null ||
                            !entry.LoadFormNo.Equals(excludeLoadFormNo, StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry.InvoiceNo)
            .Where(invoiceNo => !string.IsNullOrWhiteSpace(invoiceNo))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public void Save(string loadFormNo, IReadOnlyList<LoadFormInvoiceEntry> entries)
    {
        EnsureSqlAvailable();
        SaveToSql(loadFormNo, entries);
        DataChangeBus.Publish($"load-form:{loadFormNo}");
    }

    public void DeleteForLoadForm(string loadFormNo)
    {
        EnsureSqlAvailable();
        EnsureSqlTable();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM [dbo].[LoadFormInvoices] WHERE [LoadFormNo] = @loadFormNo";
        command.Parameters.AddWithValue("@loadFormNo", loadFormNo);
        command.ExecuteNonQuery();
        DataChangeBus.Publish($"load-form:{loadFormNo}");
    }

    private List<LoadFormInvoiceEntry> LoadAll()
    {
        EnsureSqlAvailable();
        return LoadAllFromSql();
    }

    private List<LoadFormInvoiceEntry> LoadAllFromSql()
    {
        EnsureSqlTable();
        var list = new List<LoadFormInvoiceEntry>();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"
SELECT [PayloadJson]
FROM [dbo].[LoadFormInvoices]
ORDER BY [LoadFormNo], [LineNo]";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var payload = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            if (string.IsNullOrWhiteSpace(payload))
            {
                continue;
            }

            var entry = JsonSerializer.Deserialize<LoadFormInvoiceEntry>(payload, SerializerOptions);
            if (entry is not null)
            {
                list.Add(entry);
            }
        }

        return list;
    }

    private void SaveToSql(string loadFormNo, IReadOnlyList<LoadFormInvoiceEntry> entries)
    {
        EnsureSqlTable();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        SqlPersistenceHelpers.AcquireAppLock(connection, transaction, $"load-form:{loadFormNo}");

        using (var deleteCommand = connection.CreateCommand())
        {
            deleteCommand.Transaction = transaction;
            deleteCommand.CommandText = "DELETE FROM [dbo].[LoadFormInvoices] WHERE [LoadFormNo] = @loadFormNo";
            deleteCommand.Parameters.AddWithValue("@loadFormNo", loadFormNo);
            deleteCommand.ExecuteNonQuery();
        }

        if (entries.Count > 0)
        {
            using var insertCommand = connection.CreateCommand();
            insertCommand.Transaction = transaction;
            insertCommand.CommandText = @"
INSERT INTO [dbo].[LoadFormInvoices] ([LoadFormNo], [InvoiceNo], [LineNo], [PayloadJson])
VALUES (@loadFormNo, @invoiceNo, @lineNo, @payloadJson)";
            insertCommand.Parameters.Add(new SqlParameter("@loadFormNo", string.Empty));
            insertCommand.Parameters.Add(new SqlParameter("@invoiceNo", string.Empty));
            insertCommand.Parameters.Add(new SqlParameter("@lineNo", 0));
            insertCommand.Parameters.Add(new SqlParameter("@payloadJson", string.Empty));
            var lineNo = 1;
            foreach (var entry in entries)
            {
                entry.LoadFormNo = loadFormNo;
                entry.LineNo = lineNo++;
                insertCommand.Parameters["@loadFormNo"].Value = entry.LoadFormNo;
                insertCommand.Parameters["@invoiceNo"].Value = entry.InvoiceNo ?? string.Empty;
                insertCommand.Parameters["@lineNo"].Value = entry.LineNo;
                insertCommand.Parameters["@payloadJson"].Value = JsonSerializer.Serialize(entry, SerializerOptions);
                insertCommand.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    private void EnsureSqlAvailable()
    {
        if (!SqlPersistenceHelpers.CanUseSql(_options))
        {
            throw new InvalidOperationException(
                "SQL Server is required to save load form invoices. Configure a valid sqlConnectionString.");
        }
    }

    private void EnsureSqlTable()
    {
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        SqlPersistenceHelpers.EnsureCustomTable(connection, "LoadFormInvoices", @"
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
END");
    }
}
