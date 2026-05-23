namespace AsapErpClone.Wpf.Models;

public sealed class NavigationNode
{
    public string Title { get; set; } = string.Empty;

    public string? ModuleId { get; set; }

    public List<NavigationNode> Children { get; set; } = [];

    public bool IsLeaf => Children.Count == 0;
}
