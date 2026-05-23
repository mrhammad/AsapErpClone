using System.Collections.ObjectModel;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.ViewModels;

public sealed class NavigationNodeViewModel
{
    public NavigationNodeViewModel(NavigationNode node)
    {
        Title = node.Title;
        ModuleId = node.ModuleId;
        Children = new ObservableCollection<NavigationNodeViewModel>(
            node.Children.Select(child => new NavigationNodeViewModel(child)));
    }

    public string Title { get; }

    public string? ModuleId { get; }

    public ObservableCollection<NavigationNodeViewModel> Children { get; }

    public bool IsLeaf => Children.Count == 0;
}
