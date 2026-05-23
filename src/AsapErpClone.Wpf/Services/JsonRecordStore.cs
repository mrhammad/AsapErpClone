using System.Data;
using System.Text.Json;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class JsonRecordStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _rootPath;

    public JsonRecordStore(string appName)
    {
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _rootPath = Path.Combine(localData, appName, "Data");
        Directory.CreateDirectory(_rootPath);
    }

    public DataTable Load(ModuleSchema schema)
    {
        var table = new DataTable(schema.Title);
        foreach (var field in schema.Fields)
        {
            table.Columns.Add(field.Key, typeof(string));
        }

        var fullPath = ResolveDataPath(schema);
        if (!File.Exists(fullPath))
        {
            return table;
        }

        using var stream = File.OpenRead(fullPath);
        using var document = JsonDocument.Parse(stream);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            return table;
        }

        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var tableRow = table.NewRow();
            foreach (var field in schema.Fields)
            {
                tableRow[field.Key] = ReadJsonProperty(element, field.Key);
            }

            table.Rows.Add(tableRow);
        }

        return table;
    }

    public void Save(ModuleSchema schema, DataTable table)
    {
        var rows = new List<Dictionary<string, string?>>();
        foreach (DataRow tableRow in table.Rows)
        {
            var record = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in schema.Fields)
            {
                record[field.Key] = tableRow[field.Key]?.ToString();
            }

            rows.Add(record);
        }

        var json = JsonSerializer.Serialize(rows, SerializerOptions);
        File.WriteAllText(ResolveDataPath(schema), json);
    }

    public string ResolveDataPath(ModuleSchema schema)
    {
        var fileName = string.IsNullOrWhiteSpace(schema.StorageFile)
            ? $"{schema.Id}.json"
            : schema.StorageFile;

        return Path.Combine(_rootPath, fileName);
    }

    private static string ReadJsonProperty(JsonElement element, string key)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!property.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return ConvertJsonValue(property.Value);
        }

        return string.Empty;
    }

    private static string ConvertJsonValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? string.Empty,
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null => string.Empty,
        _ => value.ToString()
    };
}
