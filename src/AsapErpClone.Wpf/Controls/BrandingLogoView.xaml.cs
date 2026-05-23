using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AsapErpClone.Wpf.Controls;

public partial class BrandingLogoView : UserControl
{
    public static readonly DependencyProperty VariantProperty =
        DependencyProperty.Register(
            nameof(Variant),
            typeof(BrandingVariant),
            typeof(BrandingLogoView),
            new PropertyMetadata(BrandingVariant.Light, OnVariantChanged));

    public static readonly DependencyProperty ShowTitleProperty =
        DependencyProperty.Register(
            nameof(ShowTitle),
            typeof(bool),
            typeof(BrandingLogoView),
            new PropertyMetadata(true, OnVariantChanged));

    public static readonly DependencyProperty MarkSizeProperty =
        DependencyProperty.Register(
            nameof(MarkSize),
            typeof(double),
            typeof(BrandingLogoView),
            new PropertyMetadata(44.0, OnVariantChanged));

    public BrandingLogoView()
    {
        InitializeComponent();
        ApplyVariant();
    }

    public BrandingVariant Variant
    {
        get => (BrandingVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    public bool ShowTitle
    {
        get => (bool)GetValue(ShowTitleProperty);
        set => SetValue(ShowTitleProperty, value);
    }

    public double MarkSize
    {
        get => (double)GetValue(MarkSizeProperty);
        set => SetValue(MarkSizeProperty, value);
    }

    private static void OnVariantChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is BrandingLogoView view)
        {
            view.ApplyVariant();
        }
    }

    private void ApplyVariant()
    {
        MarkBorder.Width = MarkSize;
        MarkBorder.Height = MarkSize;
        TitlePanel.Visibility = ShowTitle ? Visibility.Visible : Visibility.Collapsed;

        if (Variant == BrandingVariant.DarkSidebar)
        {
            BrandTitleText.Foreground = Brushes.White;
            BrandSubtitleText.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            BrandTitleText.FontSize = 18;
            return;
        }

        BrandTitleText.Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42));
        BrandSubtitleText.Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139));
        BrandTitleText.FontSize = 20;
    }
}

public enum BrandingVariant
{
    Light,
    DarkSidebar
}
