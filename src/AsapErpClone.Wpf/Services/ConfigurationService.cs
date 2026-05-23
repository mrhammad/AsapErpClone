using System.Text.Json;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ConfigurationService
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly string _navigationPath;
    private readonly string _moduleSchemaPath;

    public ConfigurationService(string applicationBasePath)
    {
        _navigationPath = Path.Combine(applicationBasePath, "Config", "navigation.json");
        _moduleSchemaPath = Path.Combine(applicationBasePath, "Schemas", "modules.json");
    }

    public IReadOnlyList<NavigationNode> LoadNavigation()
    {
        using var stream = File.OpenRead(_navigationPath);
        var nodes = JsonSerializer.Deserialize<List<NavigationNode>>(stream, SerializerOptions);
        return nodes ?? [];
    }

    public ModuleSchemaCatalog LoadSchemaCatalog()
    {
        using var stream = File.OpenRead(_moduleSchemaPath);
        var catalog = JsonSerializer.Deserialize<ModuleSchemaCatalog>(stream, SerializerOptions);
        return catalog ?? new ModuleSchemaCatalog();
    }
}

public sealed class ModuleSchemaCatalog
{
    public List<ModuleSchema> Modules { get; set; } = [];

    public ModuleSchema GetSchemaOrDefault(string moduleId, string title)
    {
        var existing = Modules.FirstOrDefault(item =>
            string.Equals(item.Id, moduleId, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            EnsureSearchAndFilterDefaults(existing);
            EnsureSummaryDefaults(existing);
            return existing;
        }

        return ModuleSchemaTemplateFactory.Create(moduleId, title);
    }

    private static void EnsureSearchAndFilterDefaults(ModuleSchema schema)
    {
        if (schema.SearchFields is null || schema.SearchFields.Count == 0)
        {
            schema.SearchFields = schema.Fields.Take(4).Select(field => field.Key).ToList();
        }

        if (schema.FilterFields is null || schema.FilterFields.Count == 0)
        {
            schema.FilterFields = schema.Fields
                .Where(field => field.Type.Equals("enum", StringComparison.OrdinalIgnoreCase))
                .Take(4)
                .Select(field => field.Key)
                .ToList();
        }
    }

    private static void EnsureSummaryDefaults(ModuleSchema schema)
    {
        if (schema.SummaryMetrics is null || schema.SummaryMetrics.Count == 0)
        {
            schema.SummaryMetrics =
            [
                new SummaryMetric
                {
                    Key = "total",
                    Label = "Total",
                    Type = "count"
                }
            ];
        }
    }
}
