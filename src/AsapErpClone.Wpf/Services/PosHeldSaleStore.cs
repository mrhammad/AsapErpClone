using System.Text.Json;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class PosHeldSaleStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _filePath;

    public PosHeldSaleStore(string appName)
    {
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var rootPath = Path.Combine(localData, appName, "Data");
        Directory.CreateDirectory(rootPath);
        _filePath = Path.Combine(rootPath, "pos-held-sales.json");
    }

    public IReadOnlyList<PosHeldSale> LoadAll()
    {
        if (!File.Exists(_filePath))
        {
            return [];
        }

        using var stream = File.OpenRead(_filePath);
        return JsonSerializer.Deserialize<List<PosHeldSale>>(stream, SerializerOptions) ?? [];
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
        var ordered = holds
            .OrderByDescending(item => item.HeldAt)
            .ToList();
        var json = JsonSerializer.Serialize(ordered, SerializerOptions);
        File.WriteAllText(_filePath, json);
    }
}
