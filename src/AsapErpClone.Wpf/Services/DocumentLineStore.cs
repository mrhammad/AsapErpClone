using System.Text.Json;
using Microsoft.Data.SqlClient;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public interface IDocumentLineRepository
{
    List<DocumentLine> LoadAll(string storageFile);
    List<DocumentLine> Load(string storageFile, string documentNo);
    void Save(string storageFile, string documentNo, IReadOnlyList<DocumentLine> lines);
}

public sealed class DocumentLineStore : IDocumentLineRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly DataPersistenceOptions _options;

    public DocumentLineStore(string appName)
    {
        _options = DataPersistenceRuntime.Options;
        _ = appName;
    }

    public List<DocumentLine> LoadAll(string storageFile)
    {
        EnsureSqlAvailable();
        return LoadAllFromSql(storageFile);
    }

    public List<DocumentLine> Load(string storageFile, string documentNo)
    {
        return LoadAll(storageFile)
            .Where(line => string.Equals(line.DocumentNo, documentNo, StringComparison.OrdinalIgnoreCase))
            .OrderBy(line => line.LineNo)
            .ToList();
    }

    public void Save(string storageFile, string documentNo, IReadOnlyList<DocumentLine> lines)
    {
        EnsureSqlAvailable();
        SaveToSql(storageFile, documentNo, lines);
        DataChangeBus.Publish($"document-lines:{storageFile}:{documentNo}");
    }

    private void EnsureSqlAvailable()
    {
        if (!SqlPersistenceHelpers.CanUseSql(_options))
        {
            throw new InvalidOperationException(
                "SQL Server is required to save document lines. Configure a valid sqlConnectionString.");
        }
    }

    private List<DocumentLine> LoadAllFromSql(string storageFile)
    {
        EnsureSqlTable();
        var results = new List<DocumentLine>();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"
SELECT [PayloadJson]
FROM [dbo].[DocumentLines]
WHERE [StorageFile] = @storageFile
ORDER BY [DocumentNo], [LineNo]";
        command.Parameters.AddWithValue("@storageFile", storageFile);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var payload = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            if (string.IsNullOrWhiteSpace(payload))
            {
                continue;
            }

            var line = JsonSerializer.Deserialize<DocumentLine>(payload, SerializerOptions);
            if (line is not null)
            {
                results.Add(line);
            }
        }

        return results;
    }

    private void SaveToSql(string storageFile, string documentNo, IReadOnlyList<DocumentLine> lines)
    {
        EnsureSqlTable();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        SqlPersistenceHelpers.AcquireAppLock(connection, transaction, $"document-lines:{storageFile}:{documentNo}");

        using (var deleteCommand = connection.CreateCommand())
        {
            deleteCommand.Transaction = transaction;
            deleteCommand.CommandText = @"
DELETE FROM [dbo].[DocumentLines]
WHERE [StorageFile] = @storageFile AND [DocumentNo] = @documentNo";
            deleteCommand.Parameters.AddWithValue("@storageFile", storageFile);
            deleteCommand.Parameters.AddWithValue("@documentNo", documentNo);
            deleteCommand.ExecuteNonQuery();
        }

        if (lines.Count > 0)
        {
            using var insertCommand = connection.CreateCommand();
            insertCommand.Transaction = transaction;
            insertCommand.CommandText = @"
INSERT INTO [dbo].[DocumentLines] ([StorageFile], [DocumentNo], [LineNo], [PayloadJson])
VALUES (@storageFile, @documentNo, @lineNo, @payloadJson)";
            insertCommand.Parameters.Add(new SqlParameter("@storageFile", storageFile));
            insertCommand.Parameters.Add(new SqlParameter("@documentNo", string.Empty));
            insertCommand.Parameters.Add(new SqlParameter("@lineNo", 0));
            insertCommand.Parameters.Add(new SqlParameter("@payloadJson", string.Empty));

            foreach (var line in lines)
            {
                insertCommand.Parameters["@documentNo"].Value = line.DocumentNo ?? documentNo;
                insertCommand.Parameters["@lineNo"].Value = line.LineNo;
                insertCommand.Parameters["@payloadJson"].Value = JsonSerializer.Serialize(line, SerializerOptions);
                insertCommand.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    private void EnsureSqlTable()
    {
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        SqlPersistenceHelpers.EnsureCustomTable(connection, "DocumentLines", @"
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
END");
    }
}
