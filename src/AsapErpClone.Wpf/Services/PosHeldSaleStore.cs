using System.Text.Json;
using Microsoft.Data.SqlClient;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class PosHeldSaleStore
{
    private const string SqlScopeKey = "pos-held-sales";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly DataPersistenceOptions _options;

    public PosHeldSaleStore(string appName)
    {
        _options = DataPersistenceRuntime.Options;
        _ = appName;
    }

    public IReadOnlyList<PosHeldSale> LoadAll()
    {
        EnsureSqlAvailable();
        return LoadAllFromSql();
    }

    public void Save(PosHeldSale heldSale)
    {
        var all = LoadAll().ToList();
        all.RemoveAll(item => item.HoldId.Equals(heldSale.HoldId, StringComparison.OrdinalIgnoreCase));
        all.Add(heldSale);
        WriteAll(all);
    }

    public void Delete(string holdId)
    {
        var all = LoadAll()
            .Where(item => !item.HoldId.Equals(holdId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        WriteAll(all);
    }

    public string GenerateNextHoldId()
    {
        var holds = LoadAll();
        var max = 0;
        foreach (var hold in holds)
        {
            if (hold.HoldId.StartsWith("HOLD-", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(hold.HoldId["HOLD-".Length..], out var number))
            {
                max = Math.Max(max, number);
            }
        }

        return $"HOLD-{(max + 1):D4}";
    }

    private void WriteAll(List<PosHeldSale> holds)
    {
        EnsureSqlAvailable();
        var ordered = holds
            .OrderByDescending(item => item.HeldAt)
            .ToList();
        SaveAllToSql(ordered);
    }

    private void EnsureSqlAvailable()
    {
        if (!SqlPersistenceHelpers.CanUseSql(_options))
        {
            throw new InvalidOperationException(
                "SQL Server is required to save POS held sales. Configure a valid sqlConnectionString.");
        }
    }

    private IReadOnlyList<PosHeldSale> LoadAllFromSql()
    {
        EnsureSqlTable();
        var results = new List<PosHeldSale>();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"
SELECT [PayloadJson]
FROM [dbo].[PosHeldSales]
ORDER BY [HeldAt] DESC";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var payload = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            if (string.IsNullOrWhiteSpace(payload))
            {
                continue;
            }

            var heldSale = JsonSerializer.Deserialize<PosHeldSale>(payload, SerializerOptions);
            if (heldSale is not null)
            {
                results.Add(heldSale);
            }
        }

        return results;
    }

    private void SaveAllToSql(IReadOnlyList<PosHeldSale> holds)
    {
        EnsureSqlTable();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        SqlPersistenceHelpers.AcquireAppLock(connection, transaction, SqlScopeKey);

        using (var deleteCommand = connection.CreateCommand())
        {
            deleteCommand.Transaction = transaction;
            deleteCommand.CommandText = "DELETE FROM [dbo].[PosHeldSales]";
            deleteCommand.ExecuteNonQuery();
        }

        if (holds.Count > 0)
        {
            using var insertCommand = connection.CreateCommand();
            insertCommand.Transaction = transaction;
            insertCommand.CommandText = @"
INSERT INTO [dbo].[PosHeldSales] ([HoldId], [HeldAt], [PayloadJson])
VALUES (@holdId, @heldAt, @payloadJson)";
            insertCommand.Parameters.Add(new SqlParameter("@holdId", System.Data.SqlDbType.NVarChar));
            insertCommand.Parameters.Add(new SqlParameter("@heldAt", System.Data.SqlDbType.DateTime2));
            insertCommand.Parameters.Add(new SqlParameter("@payloadJson", System.Data.SqlDbType.NVarChar));

            foreach (var hold in holds)
            {
                insertCommand.Parameters["@holdId"].Value = hold.HoldId;
                insertCommand.Parameters["@heldAt"].Value = hold.HeldAt;
                insertCommand.Parameters["@payloadJson"].Value = JsonSerializer.Serialize(hold, SerializerOptions);
                insertCommand.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    private void EnsureSqlTable()
    {
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        SqlPersistenceHelpers.EnsureCustomTable(connection, "PosHeldSales", @"
IF OBJECT_ID(N'[dbo].[PosHeldSales]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PosHeldSales](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [HoldId] NVARCHAR(120) NOT NULL,
        [HeldAt] DATETIME2 NOT NULL,
        [PayloadJson] NVARCHAR(MAX) NOT NULL
    );
    CREATE UNIQUE INDEX UX_PosHeldSales_HoldId ON [dbo].[PosHeldSales]([HoldId]);
END");
    }
}
