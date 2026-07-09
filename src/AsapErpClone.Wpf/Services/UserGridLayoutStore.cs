using Microsoft.Data.SqlClient;

namespace AsapErpClone.Wpf.Services;

public sealed class UserGridLayoutStore
{
    private const string SqlScopeKeyPrefix = "grid-layout:";
    private readonly DataPersistenceOptions _options;

    public UserGridLayoutStore(string appName)
    {
        _options = DataPersistenceRuntime.Options;
    }

    public GridLayoutDefinition? Load(string userKey, string moduleId)
    {
        if (string.IsNullOrWhiteSpace(userKey) || string.IsNullOrWhiteSpace(moduleId))
        {
            return null;
        }

        EnsureSqlAvailable();
        EnsureSqlTable();

        var layout = new GridLayoutDefinition
        {
            UserKey = userKey.Trim(),
            ModuleId = moduleId.Trim()
        };

        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = @"
SELECT [ColumnHeader], [HeaderOccurrence], [DisplayIndex], [Width]
FROM [dbo].[UserGridLayouts]
WHERE [UserKey] = @userKey
  AND [ModuleId] = @moduleId
ORDER BY [DisplayIndex], [ColumnHeader], [HeaderOccurrence]";
        command.Parameters.AddWithValue("@userKey", layout.UserKey);
        command.Parameters.AddWithValue("@moduleId", layout.ModuleId);

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            layout.Columns.Add(new GridColumnLayoutDefinition
            {
                Header = reader.IsDBNull(0) ? string.Empty : reader.GetString(0),
                HeaderOccurrence = reader.IsDBNull(1) ? 1 : reader.GetInt32(1),
                DisplayIndex = reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                Width = reader.IsDBNull(3) ? null : reader.GetDouble(3)
            });
        }

        return layout.Columns.Count == 0 ? null : layout;
    }

    public void Save(string userKey, string moduleId, IReadOnlyList<GridColumnLayoutDefinition> columns)
    {
        if (string.IsNullOrWhiteSpace(userKey) || string.IsNullOrWhiteSpace(moduleId) || columns.Count == 0)
        {
            return;
        }

        EnsureSqlAvailable();
        EnsureSqlTable();

        var normalizedUser = userKey.Trim();
        var normalizedModule = moduleId.Trim();
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        using var transaction = connection.BeginTransaction();
        SqlPersistenceHelpers.AcquireAppLock(connection, transaction, SqlScopeKeyPrefix + normalizedUser + ":" + normalizedModule);

        using (var deleteCommand = connection.CreateCommand())
        {
            deleteCommand.Transaction = transaction;
            deleteCommand.CommandText = @"
DELETE FROM [dbo].[UserGridLayouts]
WHERE [UserKey] = @userKey
  AND [ModuleId] = @moduleId";
            deleteCommand.Parameters.AddWithValue("@userKey", normalizedUser);
            deleteCommand.Parameters.AddWithValue("@moduleId", normalizedModule);
            deleteCommand.ExecuteNonQuery();
        }

        using var insertCommand = connection.CreateCommand();
        insertCommand.Transaction = transaction;
        insertCommand.CommandText = @"
INSERT INTO [dbo].[UserGridLayouts] (
    [UserKey],
    [ModuleId],
    [ColumnHeader],
    [HeaderOccurrence],
    [DisplayIndex],
    [Width],
    [UpdatedAt]
)
VALUES (
    @userKey,
    @moduleId,
    @columnHeader,
    @headerOccurrence,
    @displayIndex,
    @width,
    SYSUTCDATETIME()
)";
        insertCommand.Parameters.Add(new SqlParameter("@userKey", System.Data.SqlDbType.NVarChar));
        insertCommand.Parameters.Add(new SqlParameter("@moduleId", System.Data.SqlDbType.NVarChar));
        insertCommand.Parameters.Add(new SqlParameter("@columnHeader", System.Data.SqlDbType.NVarChar));
        insertCommand.Parameters.Add(new SqlParameter("@headerOccurrence", System.Data.SqlDbType.Int));
        insertCommand.Parameters.Add(new SqlParameter("@displayIndex", System.Data.SqlDbType.Int));
        insertCommand.Parameters.Add(new SqlParameter("@width", System.Data.SqlDbType.Float));

        foreach (var column in columns)
        {
            insertCommand.Parameters["@userKey"].Value = normalizedUser;
            insertCommand.Parameters["@moduleId"].Value = normalizedModule;
            insertCommand.Parameters["@columnHeader"].Value = column.Header?.Trim() ?? string.Empty;
            insertCommand.Parameters["@headerOccurrence"].Value = column.HeaderOccurrence;
            insertCommand.Parameters["@displayIndex"].Value = column.DisplayIndex;
            insertCommand.Parameters["@width"].Value = column.Width is > 0 ? column.Width.Value : DBNull.Value;
            insertCommand.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    private void EnsureSqlAvailable()
    {
        if (!SqlPersistenceHelpers.CanUseSql(_options))
        {
            throw new InvalidOperationException(
                "SQL Server is required for grid layout persistence. Configure a valid sqlConnectionString.");
        }
    }

    private void EnsureSqlTable()
    {
        using var connection = SqlPersistenceHelpers.CreateConnection(_options);
        connection.Open();
        SqlPersistenceHelpers.EnsureCustomTable(connection, "UserGridLayouts", @"
IF OBJECT_ID(N'[dbo].[UserGridLayouts]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[UserGridLayouts](
        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        [UserKey] NVARCHAR(160) NOT NULL,
        [ModuleId] NVARCHAR(160) NOT NULL,
        [ColumnHeader] NVARCHAR(260) NOT NULL,
        [HeaderOccurrence] INT NOT NULL,
        [DisplayIndex] INT NOT NULL,
        [Width] FLOAT NULL,
        [UpdatedAt] DATETIME2 NOT NULL
    );
    CREATE UNIQUE INDEX UX_UserGridLayouts_Column
        ON [dbo].[UserGridLayouts]([UserKey], [ModuleId], [ColumnHeader], [HeaderOccurrence]);
    CREATE INDEX IX_UserGridLayouts_Module
        ON [dbo].[UserGridLayouts]([UserKey], [ModuleId], [DisplayIndex]);
END");
    }
}

public sealed class GridLayoutDefinition
{
    public string UserKey { get; set; } = string.Empty;

    public string ModuleId { get; set; } = string.Empty;

    public List<GridColumnLayoutDefinition> Columns { get; set; } = [];
}

public sealed class GridColumnLayoutDefinition
{
    public string Header { get; set; } = string.Empty;

    public int HeaderOccurrence { get; set; }

    public int DisplayIndex { get; set; }

    public double? Width { get; set; }
}

