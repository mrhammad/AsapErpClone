using System.Windows;
using System.Windows.Controls;

namespace AsapErpClone.Wpf.Controls;

public partial class BrandingLogoView : UserControl
{
    public static readonly DependencyProperty LogoHeightProperty =
        DependencyProperty.Register(
            nameof(LogoHeight),
            typeof(double),
            typeof(BrandingLogoView),
            new PropertyMetadata(56.0));

    public static readonly DependencyProperty MaxLogoWidthProperty =
        DependencyProperty.Register(
            nameof(MaxLogoWidth),
            typeof(double),
            typeof(BrandingLogoView),
            new PropertyMetadata(280.0));

    public static readonly DependencyProperty PlacementProperty =
        DependencyProperty.Register(
            nameof(Placement),
            typeof(LogoPlacement),
            typeof(BrandingLogoView),
            new PropertyMetadata(LogoPlacement.Login, OnPlacementChanged));

    public BrandingLogoView()
    {
        InitializeComponent();
        ApplyPlacement();
    }

    public double LogoHeight
    {
        get => (double)GetValue(LogoHeightProperty);
        set => SetValue(LogoHeightProperty, value);
    }

    public double MaxLogoWidth
    {
        get => (double)GetValue(MaxLogoWidthProperty);
        set => SetValue(MaxLogoWidthProperty, value);
    }

    public LogoPlacement Placement
    {
        get => (LogoPlacement)GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    private static void OnPlacementChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is BrandingLogoView view)
        {
            view.ApplyPlacement();
        }
    }

    private void ApplyPlacement()
    {
        var isSidebar = Placement == LogoPlacement.Sidebar;
        SidebarFrame.Visibility = isSidebar ? Visibility.Visible : Visibility.Collapsed;
        LoginLogoImage.Visibility = isSidebar ? Visibility.Collapsed : Visibility.Visible;
    }
}

public enum LogoPlacement
{
    Login,
    Sidebar
}
