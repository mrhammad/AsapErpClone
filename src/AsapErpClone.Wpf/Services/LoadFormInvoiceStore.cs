using System.Text.Json;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class LoadFormInvoiceStore
{
    private const string StorageFile = "load-form-invoices.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _rootPath;

    public LoadFormInvoiceStore(string appName)
    {
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _rootPath = Path.Combine(localData, appName, "Data");
        Directory.CreateDirectory(_rootPath);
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
        var allEntries = LoadAll();
        allEntries.RemoveAll(entry => entry.LoadFormNo.Equals(loadFormNo, StringComparison.OrdinalIgnoreCase));

        var lineNo = 1;
        foreach (var entry in entries)
        {
            entry.LoadFormNo = loadFormNo;
            entry.LineNo = lineNo++;
            allEntries.Add(entry);
        }

        var json = JsonSerializer.Serialize(allEntries, SerializerOptions);
        File.WriteAllText(Path.Combine(_rootPath, StorageFile), json);
    }

    public void DeleteForLoadForm(string loadFormNo)
    {
        var allEntries = LoadAll();
        var removed = allEntries.RemoveAll(entry =>
            entry.LoadFormNo.Equals(loadFormNo, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            return;
        }

        var json = JsonSerializer.Serialize(allEntries, SerializerOptions);
        File.WriteAllText(Path.Combine(_rootPath, StorageFile), json);
    }

    private List<LoadFormInvoiceEntry> LoadAll()
    {
        var fullPath = Path.Combine(_rootPath, StorageFile);
        if (!File.Exists(fullPath))
        {
            return [];
        }

        using var stream = File.OpenRead(fullPath);
        return JsonSerializer.Deserialize<List<LoadFormInvoiceEntry>>(stream, SerializerOptions) ?? [];
    }
}
