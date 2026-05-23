using System.Text.Json;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class DocumentLineStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _rootPath;

    public DocumentLineStore(string appName)
    {
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _rootPath = Path.Combine(localData, appName, "Data");
        Directory.CreateDirectory(_rootPath);
    }

    public List<DocumentLine> LoadAll(string storageFile)
    {
        var fullPath = Path.Combine(_rootPath, storageFile);
        if (!File.Exists(fullPath))
        {
            return [];
        }

        using var stream = File.OpenRead(fullPath);
        return JsonSerializer.Deserialize<List<DocumentLine>>(stream, SerializerOptions) ?? [];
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
        var fullPath = Path.Combine(_rootPath, storageFile);
        List<DocumentLine> allLines;
        if (File.Exists(fullPath))
        {
            using var stream = File.OpenRead(fullPath);
            allLines = JsonSerializer.Deserialize<List<DocumentLine>>(stream, SerializerOptions) ?? [];
        }
        else
        {
            allLines = [];
        }

        allLines.RemoveAll(line => string.Equals(line.DocumentNo, documentNo, StringComparison.OrdinalIgnoreCase));
        allLines.AddRange(lines);

        var json = JsonSerializer.Serialize(allLines, SerializerOptions);
        File.WriteAllText(fullPath, json);
    }
}
