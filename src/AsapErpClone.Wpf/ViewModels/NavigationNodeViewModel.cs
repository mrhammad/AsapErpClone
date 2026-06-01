using System.Collections.ObjectModel;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.ViewModels;

public sealed class NavigationNodeViewModel
{
    public NavigationNodeViewModel(NavigationNode node, int depth = 0)
    {
        Title = node.Title;
        ModuleId = node.ModuleId;
        Depth = depth;
        Children = new ObservableCollection<NavigationNodeViewModel>(
            node.Children.Select(child => new NavigationNodeViewModel(child, depth + 1)));
    }

    public string Title { get; }

    public string? ModuleId { get; }

    public int Depth { get; }

    public ObservableCollection<NavigationNodeViewModel> Children { get; }

    public bool IsLeaf => Children.Count == 0;

    public bool IsCategory => string.IsNullOrWhiteSpace(ModuleId) && Children.Count > 0;
}
