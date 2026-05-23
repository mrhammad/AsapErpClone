using System.Text.Json;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class StockMovementLineStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _rootPath;

    public StockMovementLineStore(string appName)
    {
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _rootPath = Path.Combine(localData, appName, "Data");
        Directory.CreateDirectory(_rootPath);
    }

    public List<StockAdjustmentLine> LoadAdjustmentLines(string adjustmentNo) =>
        Load<StockAdjustmentLine>("stock-adjustment-lines.json", adjustmentNo, item => item.DocumentNo);

    public void SaveAdjustmentLines(string adjustmentNo, IReadOnlyList<StockAdjustmentLine> lines) =>
        Save("stock-adjustment-lines.json", adjustmentNo, lines, item => item.DocumentNo);

    public List<StockTransferLine> LoadTransferLines(string transferNo) =>
        Load<StockTransferLine>("stock-transfer-lines.json", transferNo, item => item.DocumentNo);

    public void SaveTransferLines(string transferNo, IReadOnlyList<StockTransferLine> lines) =>
        Save("stock-transfer-lines.json", transferNo, lines, item => item.DocumentNo);

    private List<T> Load<T>(string storageFile, string documentNo, Func<T, string> documentSelector)
    {
        var fullPath = Path.Combine(_rootPath, storageFile);
        if (!File.Exists(fullPath))
        {
            return [];
        }

        using var stream = File.OpenRead(fullPath);
        var allRows = JsonSerializer.Deserialize<List<T>>(stream, SerializerOptions) ?? [];
        return allRows
            .Where(item => string.Equals(documentSelector(item), documentNo, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private void Save<T>(
        string storageFile,
        string documentNo,
        IReadOnlyList<T> rows,
        Func<T, string> documentSelector)
    {
        var fullPath = Path.Combine(_rootPath, storageFile);
        List<T> allRows;
        if (File.Exists(fullPath))
        {
            using var stream = File.OpenRead(fullPath);
            allRows = JsonSerializer.Deserialize<List<T>>(stream, SerializerOptions) ?? [];
        }
        else
        {
            allRows = [];
        }

        allRows.RemoveAll(item => string.Equals(documentSelector(item), documentNo, StringComparison.OrdinalIgnoreCase));
        allRows.AddRange(rows);

        var json = JsonSerializer.Serialize(allRows, SerializerOptions);
        File.WriteAllText(fullPath, json);
    }
}
