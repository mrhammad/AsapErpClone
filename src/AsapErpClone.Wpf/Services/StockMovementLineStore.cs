using System.Text.Json;
using Microsoft.Data.SqlClient;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public interface IStockMovementLineRepository
{
    List<StockAdjustmentLine> LoadAdjustmentLines(string adjustmentNo);
    void SaveAdjustmentLines(string adjustmentNo, IReadOnlyList<StockAdjustmentLine> lines);
    List<StockTransferLine> LoadTransferLines(string transferNo);
    void SaveTransferLines(string transferNo, IReadOnlyList<StockTransferLine> lines);
    void DeleteTransferLines(string transferNo);
}

public sealed class StockMovementLineStore : IStockMovementLineRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly DataPersistenceOptions _options;

    public StockMovementLineStore(string appName)
    {
        _options = DataPersistenceRuntime.Options;
        _ = appName;
    }

    public List<StockAdjustmentLine> LoadAdjustmentLines(string adjustmentNo) =>
        Load<StockAdjustmentLine>("stock-adjustment-lines.json", adjustmentNo, item => item.DocumentNo);

    public void SaveAdjustmentLines(string adjustmentNo, IReadOnlyList<StockAdjustmentLine> lines) =>
        Save("stock-adjustment-lines.json", adjustmentNo, lines, item => item.DocumentNo);

    public List<StockTransferLine> LoadTransferLines(string transferNo) =>
        Load<StockTransferLine>("stock-transfer-lines.json", transferNo, item => item.DocumentNo);

    public void SaveTransferLines(string transferNo, IReadOnlyList<StockTransferLine> lines) =>
        Save("stock-transfer-lines.json", transferNo, lines, item => item.DocumentNo);

    public void DeleteTransferLines(string transferNo) =>
        Save("stock-transfer-lines.json", transferNo, Array.Empty<StockTransferLine>(), _ => transferNo);

    private List<T> Load<T>(string storageFile, string documentNo, Func<T, string> documentSelector)
    {
        EnsureSqlAvailable();
        return LoadFromSql<T>(storageFile, documentNo);
    }

    private void Save<T>(
        string storageFile,
        string documentNo,
        IReadOnlyList<T> rows,
        Func<T, string> documentSelector)
    {
        EnsureSqlAvailable();
        SaveToSql(storageFile, documentNo, rows, documentSelector);
        DataChangeBus.Publish($"stock-movement:{storageFile}:{documentNo}");
    }

    private void EnsureSqlAvailable()
    {
        if (!SqlPersistenceHelpers.CanUseSql(_options))
        {
            throw new InvalidOperationException(
                "SQL Server is required to save stock movement lines. Configure a valid sqlConnectionString.");
        }
    }

    private List<T> LoadFromSql<T>(string storageFile, string documentNo)
    {
        EnsureSqlTable();
        var results = new List<T>();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"
SELECT [PayloadJson]
FROM [dbo].[StockMovementLines]
WHERE [StorageFile] = @storageFile AND [DocumentNo] = @documentNo
ORDER BY [LineNo]";
        command.Parameters.AddWithValue("@storageFile", storageFile);
        command.Parameters.AddWithValue("@documentNo", documentNo);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var payload = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            if (string.IsNullOrWhiteSpace(payload))
            {
                continue;
            }

            var row = JsonSerializer.Deserialize<T>(payload, SerializerOptions);
            if (row is not null)
            {
                results.Add(row);
            }
        }

        return results;
    }

    private void SaveToSql<T>(
        string storageFile,
        string documentNo,
        IReadOnlyList<T> rows,
        Func<T, string> documentSelector)
    {
        EnsureSqlTable();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        SqlPersistenceHelpers.AcquireAppLock(connection, transaction, $"stock-movement:{storageFile}:{documentNo}");

        using (var deleteCommand = connection.CreateCommand())
        {
            deleteCommand.Transaction = transaction;
            deleteCommand.CommandText = @"
DELETE FROM [dbo].[StockMovementLines]
WHERE [StorageFile] = @storageFile AND [DocumentNo] = @documentNo";
            deleteCommand.Parameters.AddWithValue("@storageFile", storageFile);
            deleteCommand.Parameters.AddWithValue("@documentNo", documentNo);
            deleteCommand.ExecuteNonQuery();
        }

        if (rows.Count > 0)
        {
            using var insertCommand = connection.CreateCommand();
            insertCommand.Transaction = transaction;
            insertCommand.CommandText = @"
INSERT INTO [dbo].[StockMovementLines] ([StorageFile], [DocumentNo], [LineNo], [PayloadJson])
VALUES (@storageFile, @documentNo, @lineNo, @payloadJson)";
            insertCommand.Parameters.Add(new SqlParameter("@storageFile", storageFile));
            insertCommand.Parameters.Add(new SqlParameter("@documentNo", string.Empty));
            insertCommand.Parameters.Add(new SqlParameter("@lineNo", 0));
            insertCommand.Parameters.Add(new SqlParameter("@payloadJson", string.Empty));
            var lineNo = 1;
            foreach (var row in rows)
            {
                insertCommand.Parameters["@documentNo"].Value = documentSelector(row) ?? documentNo;
                insertCommand.Parameters["@lineNo"].Value = lineNo++;
                insertCommand.Parameters["@payloadJson"].Value = JsonSerializer.Serialize(row, SerializerOptions);
                insertCommand.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    private void EnsureSqlTable()
    {
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        SqlPersistenceHelpers.EnsureCustomTable(connection, "StockMovementLines", @"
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
END");
    }
}
