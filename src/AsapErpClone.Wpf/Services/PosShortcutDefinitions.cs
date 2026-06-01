using System.Windows.Input;

namespace AsapErpClone.Wpf.Services;

public sealed record PosShortcut(
    Key Key,
    ModifierKeys Modifiers,
    string Title,
    string Description)
{
    public string DisplayKey => PosShortcutDefinitions.FormatDisplayKey(Key, Modifiers);

    public string ButtonLabel(string actionName) => $"{actionName} ({DisplayKey})";

    public bool Matches(KeyEventArgs e) =>
        e.Key == Key && Keyboard.Modifiers == Modifiers;
}

public static class PosShortcutDefinitions
{
    public static PosShortcut Search { get; } = new(Key.F2, ModifierKeys.None, "Search", "Focus product search / barcode scan");
    public static PosShortcut Customer { get; } = new(Key.F3, ModifierKeys.None, "Customer", "Select customer");
    public static PosShortcut Hold { get; } = new(Key.F4, ModifierKeys.None, "Hold", "Hold current sale, or recall held sales when cart is empty");
    public static PosShortcut Discount { get; } = new(Key.F5, ModifierKeys.None, "Discount", "Focus discount field");
    public static PosShortcut MultiplePay { get; } = new(Key.F6, ModifierKeys.None, "Multiple", "Checkout with multiple payment methods");
    public static PosShortcut SalesPerson { get; } = new(Key.F7, ModifierKeys.None, "Sales Person", "Select sales person");
    public static PosShortcut Pay { get; } = new(Key.F8, ModifierKeys.None, "Pay", "Checkout and take payment");
    public static PosShortcut Reprint { get; } = new(Key.F9, ModifierKeys.None, "Reprint", "Reprint last POS receipt");
    public static PosShortcut RemoveLine { get; } = new(Key.Delete, ModifierKeys.None, "Remove", "Remove selected cart line");
    public static PosShortcut NewCart { get; } = new(Key.N, ModifierKeys.Control, "New Cart", "Clear cart and start a new sale");
    public static PosShortcut Close { get; } = new(Key.Escape, ModifierKeys.None, "Close", "Close POS");

    public static IReadOnlyList<PosShortcut> LegendShortcuts { get; } =
    [
        Search,
        Customer,
        Hold,
        Discount,
        MultiplePay,
        SalesPerson,
        Pay,
        Reprint,
        RemoveLine,
        NewCart,
        Close
    ];

    public static string BuildLegendText() =>
        "Keyboard shortcuts: " + string.Join("   ·   ", LegendShortcuts.Select(shortcut => $"{shortcut.DisplayKey} {shortcut.Title}"));

    public static string FormatDisplayKey(Key key, ModifierKeys modifiers)
    {
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            parts.Add("Ctrl");
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            parts.Add("Shift");
        }

        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            parts.Add("Alt");
        }

        parts.Add(key switch
        {
            Key.Delete => "Del",
            Key.Escape => "Esc",
            _ => key.ToString()
        });

        return string.Join("+", parts);
    }
}
