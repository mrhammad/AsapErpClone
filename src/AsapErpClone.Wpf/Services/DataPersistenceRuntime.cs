using System.Text.Json;

namespace AsapErpClone.Wpf.Services;

public enum PersistenceProviderMode
{
    Sql
}

public sealed class DataPersistenceOptions
{
    public string AppName { get; init; } = "AsapErpClone";

    public PersistenceProviderMode Mode { get; init; } = PersistenceProviderMode.Sql;

    public string SqlConnectionString { get; init; } = string.Empty;

    public bool AutoMigrateSchema { get; init; } = true;

    /// <summary>
    /// One-time migration: import legacy JSON files from %LocalAppData% into SQL, then mark complete.
    /// </summary>
    public bool AutoImportFromJsonOnFirstRun { get; init; } = false;
}

public static class DataPersistenceRuntime
{
    public const string SqlProviderMode = "sql";

    private static readonly object Sync = new();
    private static readonly string ConfigPath = Path.Combine(AppContext.BaseDirectory, "Config", "database.json");
    private static DataPersistenceOptions? _options;

    public static DataPersistenceOptions Options
    {
        get
        {
            lock (Sync)
            {
                _options ??= LoadOptions();
                return _options;
            }
        }
    }

    public static void Reset()
    {
        lock (Sync)
        {
            _options = null;
        }
    }

    public static void SaveSqlConnectionString(string connectionString)
    {
        lock (Sync)
        {
            var model = LoadModel();
            model.SqlConnectionString = connectionString?.Trim() ?? string.Empty;
            WriteModel(model);
            _options = null;
        }
    }

    private static DataPersistenceOptions LoadOptions()
    {
        EnsureConfigFileExists();
        try
        {
            var model = LoadModel();
            return model.ToOptions();
        }
        catch
        {
            return new DataPersistenceOptions();
        }
    }

    private static void EnsureConfigFileExists()
    {
        if (File.Exists(ConfigPath))
        {
            return;
        }

        WriteModel(new DatabaseConfigModel());
    }

    private static DatabaseConfigModel LoadModel()
    {
        if (!File.Exists(ConfigPath))
        {
            return new DatabaseConfigModel();
        }

        try
        {
            using var stream = File.OpenRead(ConfigPath);
            var model = JsonSerializer.Deserialize<DatabaseConfigModel>(stream, JsonOptions) ?? new DatabaseConfigModel();
            if (!IsSqlProviderMode(model.ProviderMode))
            {
                model.ProviderMode = SqlProviderMode;
                WriteModel(model);
            }

            return model;
        }
        catch
        {
            return new DatabaseConfigModel();
        }
    }

    private static void WriteModel(DatabaseConfigModel model)
    {
        model.ProviderMode = SqlProviderMode;

        var directory = Path.GetDirectoryName(ConfigPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(model, new JsonSerializerOptions
        {
            WriteIndented = true
        });
        File.WriteAllText(ConfigPath, json);
    }

    private static bool IsSqlProviderMode(string? value) =>
        string.Equals(value?.Trim(), SqlProviderMode, StringComparison.OrdinalIgnoreCase);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private sealed class DatabaseConfigModel
    {
        public string AppName { get; set; } = "AsapErpClone";

        public string ProviderMode { get; set; } = SqlProviderMode;

        public string SqlConnectionString { get; set; } = string.Empty;

        public bool AutoMigrateSchema { get; set; } = true;

        public bool AutoImportFromJsonOnFirstRun { get; set; } = false;

        public DataPersistenceOptions ToOptions() =>
            new()
            {
                AppName = string.IsNullOrWhiteSpace(AppName) ? "AsapErpClone" : AppName.Trim(),
                Mode = PersistenceProviderMode.Sql,
                SqlConnectionString = SqlConnectionString?.Trim() ?? string.Empty,
                AutoMigrateSchema = AutoMigrateSchema,
                AutoImportFromJsonOnFirstRun = AutoImportFromJsonOnFirstRun
            };
    }
}
