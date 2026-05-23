namespace AsapErpClone.Wpf.Models;

public sealed class ModuleSchema
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string StorageFile { get; set; } = string.Empty;

    public List<FieldSchema> Fields { get; set; } = [];

    public List<string>? SearchFields { get; set; }

    public List<string>? FilterFields { get; set; }

    public List<SummaryMetric>? SummaryMetrics { get; set; }
}

public sealed class FieldSchema
{
    public string Key { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public string Type { get; set; } = "string";

    public bool Required { get; set; }

    public string? DefaultValue { get; set; }

    public List<string>? Options { get; set; }
}

public sealed class SummaryMetric
{
    public string Key { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public string Type { get; set; } = "count";

    public string? Field { get; set; }

    public string? Equals { get; set; }
}
