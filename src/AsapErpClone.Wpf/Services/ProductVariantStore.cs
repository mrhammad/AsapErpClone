using System.Text.Json;
using Microsoft.Data.SqlClient;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public interface IProductVariantRepository
{
    List<ProductVariant> Load(string parentSku);
    List<ProductVariant> LoadAll();
    void Save(string parentSku, IReadOnlyList<ProductVariant> variants);
    void DeleteForParent(string parentSku);
}

public sealed class ProductVariantStore : IProductVariantRepository
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly DataPersistenceOptions _options;

    public ProductVariantStore(string appName)
    {
        _options = DataPersistenceRuntime.Options;
        _ = appName;
    }

    public List<ProductVariant> Load(string parentSku) =>
        LoadAll()
            .Where(variant => variant.ParentSku.Equals(parentSku.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(variant => variant.LineNo)
            .ToList();

    public List<ProductVariant> LoadAll()
    {
        EnsureSqlAvailable();
        return LoadAllFromSql();
    }

    public void Save(string parentSku, IReadOnlyList<ProductVariant> variants)
    {
        EnsureSqlAvailable();
        SaveToSql(parentSku, variants);
        DataChangeBus.Publish($"product-variants:{parentSku}");
    }

    public void DeleteForParent(string parentSku)
    {
        EnsureSqlAvailable();
        EnsureSqlTable();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM [dbo].[ProductVariants] WHERE [ParentSku] = @parentSku";
        command.Parameters.AddWithValue("@parentSku", parentSku.Trim());
        command.ExecuteNonQuery();
        DataChangeBus.Publish($"product-variants:{parentSku}");
    }

    private void EnsureSqlAvailable()
    {
        if (!SqlPersistenceHelpers.CanUseSql(_options))
        {
            throw new InvalidOperationException(
                "SQL Server is required to save product variants. Configure a valid sqlConnectionString.");
        }
    }

    private List<ProductVariant> LoadAllFromSql()
    {
        EnsureSqlTable();
        var results = new List<ProductVariant>();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"
SELECT [PayloadJson]
FROM [dbo].[ProductVariants]
ORDER BY [ParentSku], [LineNo]";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var payload = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
            if (string.IsNullOrWhiteSpace(payload))
            {
                continue;
            }

            var variant = JsonSerializer.Deserialize<ProductVariant>(payload, SerializerOptions);
            if (variant is not null)
            {
                results.Add(variant);
            }
        }

        return results;
    }

    private void SaveToSql(string parentSku, IReadOnlyList<ProductVariant> variants)
    {
        EnsureSqlTable();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        SqlPersistenceHelpers.AcquireAppLock(connection, transaction, $"product-variants:{parentSku}");

        using (var deleteCommand = connection.CreateCommand())
        {
            deleteCommand.Transaction = transaction;
            deleteCommand.CommandText = "DELETE FROM [dbo].[ProductVariants] WHERE [ParentSku] = @parentSku";
            deleteCommand.Parameters.AddWithValue("@parentSku", parentSku.Trim());
            deleteCommand.ExecuteNonQuery();
        }

        if (variants.Count > 0)
        {
            using var insertCommand = connection.CreateCommand();
            insertCommand.Transaction = transaction;
            insertCommand.CommandText = @"
INSERT INTO [dbo].[ProductVariants] ([ParentSku], [LineNo], [Sku], [PayloadJson])
VALUES (@parentSku, @lineNo, @sku, @payloadJson)";
            insertCommand.Parameters.Add(new SqlParameter("@parentSku", parentSku.Trim()));
            insertCommand.Parameters.Add(new SqlParameter("@lineNo", 0));
            insertCommand.Parameters.Add(new SqlParameter("@sku", string.Empty));
            insertCommand.Parameters.Add(new SqlParameter("@payloadJson", string.Empty));

            var lineNo = 1;
            foreach (var variant in variants)
            {
                variant.ParentSku = parentSku.Trim();
                variant.LineNo = lineNo;
                insertCommand.Parameters["@lineNo"].Value = lineNo++;
                insertCommand.Parameters["@sku"].Value = variant.Sku ?? string.Empty;
                insertCommand.Parameters["@payloadJson"].Value = JsonSerializer.Serialize(variant, SerializerOptions);
                insertCommand.ExecuteNonQuery();
            }
        }

        transaction.Commit();
    }

    private void EnsureSqlTable()
    {
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        SqlPersistenceHelpers.EnsureCustomTable(connection, "ProductVariants", @"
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
END");
    }
}
