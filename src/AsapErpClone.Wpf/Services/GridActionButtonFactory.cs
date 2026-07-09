using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AsapErpClone.Wpf.Services;

public static class GridActionButtonFactory
{
    public const string ViewGlyph = "\uE890";
    public const string EditGlyph = "\uE70F";
    public const string DeleteGlyph = "\uE74D";

    public static FrameworkElementFactory CreateViewButton(RoutedEventHandler handler) =>
        CreateIconButton(ViewGlyph, "View", 59, 130, 246, 37, 99, 235, handler);

    public static FrameworkElementFactory CreateEditButton(RoutedEventHandler handler, Style? style = null) =>
        CreateIconButton(EditGlyph, "Edit", 245, 158, 11, 217, 119, 6, handler, style: style);

    public static FrameworkElementFactory CreateDeleteButton(RoutedEventHandler handler, Style? style = null) =>
        CreateIconButton(DeleteGlyph, "Delete", 239, 68, 68, 220, 38, 38, handler, style: style);

    public static FrameworkElementFactory CreateIconButton(
        string glyph,
        string tooltip,
        byte backgroundR,
        byte backgroundG,
        byte backgroundB,
        byte borderR,
        byte borderG,
        byte borderB,
        RoutedEventHandler handler,
        Style? style = null,
        Thickness? margin = null)
    {
        var button = new FrameworkElementFactory(typeof(Button));
        button.SetValue(Button.ContentProperty, glyph);
        button.SetValue(Button.FontFamilyProperty, new FontFamily("Segoe MDL2 Assets"));
        button.SetValue(Button.FontSizeProperty, 12.0);
        button.SetValue(Button.WidthProperty, 28.0);
        button.SetValue(Button.HeightProperty, 24.0);
        button.SetValue(Button.PaddingProperty, new Thickness(0));
        button.SetValue(Button.MarginProperty, margin ?? new Thickness(0, 0, 4, 0));
        button.SetValue(Button.ForegroundProperty, Brushes.White);
        button.SetValue(Button.BackgroundProperty, new SolidColorBrush(Color.FromRgb(backgroundR, backgroundG, backgroundB)));
        button.SetValue(Button.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(borderR, borderG, borderB)));
        button.SetValue(Button.ToolTipProperty, tooltip);

        if (style is not null)
        {
            button.SetValue(FrameworkElement.StyleProperty, style);
        }

        button.AddHandler(Button.ClickEvent, handler);
        return button;
    }
}
