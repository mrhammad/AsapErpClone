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
        IconGlyph = ResolveIconGlyph(Title, ModuleId);
    }

    public string Title { get; }

    public string? ModuleId { get; }

    public int Depth { get; }

    public string IconGlyph { get; }

    public ObservableCollection<NavigationNodeViewModel> Children { get; }

    public bool IsLeaf => Children.Count == 0;

    public bool IsCategory => string.IsNullOrWhiteSpace(ModuleId) && Children.Count > 0;

    public bool IsSettingsRoot =>
        Depth == 0 && Title.Equals("Settings", StringComparison.OrdinalIgnoreCase);

    private static string ResolveIconGlyph(string title, string? moduleId)
    {
        var key = $"{title}|{moduleId}".ToLowerInvariant();

        if (key.Contains("dashboard"))
        {
            return "\uE80F"; // Home
        }

        if (key.Contains("contact"))
        {
            return "\uE77B"; // Contact
        }

        if (key.Contains("purchase"))
        {
            return "\uE7BF"; // Shop
        }

        if (key.Contains("sale") || key.Contains("invoice") || key.Contains("pos"))
        {
            return "\uE8C7"; // Payment/card
        }

        if (key.Contains("product") || key.Contains("brand") || key.Contains("categor") || key.Contains("unit"))
        {
            return "\uE7B8"; // Package
        }

        if (key.Contains("stock") || key.Contains("location") || key.Contains("transfer") || key.Contains("adjust"))
        {
            return "\uE81E"; // Warehouse-ish / OEM
        }

        if (key.Contains("finance") || key.Contains("payment supervision"))
        {
            return "\uE9D2"; // Chart
        }

        if (key.Contains("account") || key.Contains("journal") || key.Contains("fiscal") || key.Contains("tax"))
        {
            return "\uE8C8"; // Calculator
        }

        if (key.Contains("report"))
        {
            return "\uE9F9"; // Report document
        }

        if (key.Contains("setting") || key.Contains("admin") || key.Contains("role") || key.Contains("prefix") || key.Contains("company"))
        {
            return "\uE713"; // Settings
        }

        if (key.Contains("load form") || key.Contains("delivery"))
        {
            return "\uE7C3"; // Truck
        }

        return "\uE8A5"; // Generic document
    }
}
