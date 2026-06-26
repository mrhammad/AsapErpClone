using System.Text.Json;

namespace AsapErpClone.Wpf.Services;

public sealed class SqlCutoverService
{
    private readonly string _databaseConfigPath;
    private readonly DataPersistenceOptions _options;

    public SqlCutoverService(DataPersistenceOptions options)
    {
        _options = options;
        _databaseConfigPath = Path.Combine(AppContext.BaseDirectory, "Config", "database.json");
    }

    public void SetSqlOnlyMode()
    {
        if (!File.Exists(_databaseConfigPath))
        {
            return;
        }

        var payload = new
        {
            appName = _options.AppName,
            providerMode = "sql",
            sqlConnectionString = _options.SqlConnectionString,
            autoMigrateSchema = true,
            autoImportFromJsonOnFirstRun = false
        };

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = true
        });
        File.WriteAllText(_databaseConfigPath, json);
    }

    public void BackupJsonDataDirectory()
    {
        var source = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            _options.AppName,
            "Data");
        if (!Directory.Exists(source))
        {
            return;
        }

        var backup = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            _options.AppName,
            "DataBackup",
            DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(backup);
        foreach (var file in Directory.EnumerateFiles(source, "*.json", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(file);
            File.Copy(file, Path.Combine(backup, name), overwrite: true);
        }
    }
}
