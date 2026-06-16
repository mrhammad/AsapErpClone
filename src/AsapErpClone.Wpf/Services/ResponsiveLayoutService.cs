using System.Windows;
using System.Windows.Threading;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Sizes windows and key UI to fit the current monitor work area.
/// </summary>
public static class ResponsiveLayoutService
{
    public const string ProfilePropertyName = "ResponsiveProfile";

    public static readonly DependencyProperty ProfileProperty = DependencyProperty.RegisterAttached(
        ProfilePropertyName,
        typeof(string),
        typeof(ResponsiveLayoutService),
        new PropertyMetadata(string.Empty));

    public static void SetProfile(DependencyObject element, string value) =>
        element.SetValue(ProfileProperty, value);

    public static string GetProfile(DependencyObject element) =>
        element.GetValue(ProfileProperty) as string ?? string.Empty;

    public static void RegisterWindowHandlers()
    {
        // Method group binds as Action<,> when target is Delegate (C# 10+), which throws at runtime.
        EventManager.RegisterClassHandler(
            typeof(Window),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnWindowLoaded),
            true);
    }

    public static void ConfigureMainWindow(Window window)
    {
        var area = GetWorkArea(window);
        window.MinWidth = Math.Min(960, area.Width * 0.72);
        window.MinHeight = Math.Min(600, area.Height * 0.65);

        if (window.WindowState == WindowState.Normal)
        {
            window.Width = Math.Min(area.Width * 0.96, Math.Max(window.MinWidth, 1280));
            window.Height = Math.Min(area.Height * 0.92, Math.Max(window.MinHeight, 720));
        }
    }

    private static void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window || !ReferenceEquals(e.Source, window))
        {
            return;
        }

        if (window is MainWindow)
        {
            ConfigureMainWindow(window);
            return;
        }

        ApplyChildWindowSizing(window);
        ScheduleCenterOnWorkArea(window);
    }

    private static void ApplyChildWindowSizing(Window window)
    {
        var profile = ResolveProfile(window);
        var workArea = GetWorkArea(window);

        if (profile == WindowProfile.Pos)
        {
            ApplyPosSizing(window, workArea);
            return;
        }

        if (window.WindowState == WindowState.Maximized)
        {
            window.MinWidth = Math.Min(window.MinWidth > 0 ? window.MinWidth : 1024, workArea.Width * 0.9);
            window.MinHeight = Math.Min(window.MinHeight > 0 ? window.MinHeight : 600, workArea.Height * 0.85);
            window.MaxWidth = workArea.Width;
            window.MaxHeight = workArea.Height;
            FillWorkArea(window, workArea);
            return;
        }

        switch (profile)
        {
            case WindowProfile.Login:
                ApplyLoginSizing(window, workArea);
                break;
            case WindowProfile.Compact:
                ApplyCompactSizing(window, workArea);
                break;
            case WindowProfile.Large:
                ApplyLargeSizing(window, workArea);
                break;
            default:
                ApplyWizardSizing(window, workArea);
                break;
        }
    }

    private static WindowProfile ResolveProfile(Window window)
    {
        var attached = GetProfile(window);
        if (!string.IsNullOrWhiteSpace(attached) &&
            Enum.TryParse<WindowProfile>(attached, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        var name = window.GetType().Name;
        if (name.Contains("Login", StringComparison.OrdinalIgnoreCase))
        {
            return WindowProfile.Login;
        }

        if (string.Equals(name, "PosWindow", StringComparison.Ordinal))
        {
            return WindowProfile.Pos;
        }

        if (name.StartsWith("Pos", StringComparison.Ordinal) ||
            name.Contains("Cheque", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("RecordEditor", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("OpenRegister", StringComparison.OrdinalIgnoreCase))
        {
            return WindowProfile.Compact;
        }

        if (name.Contains("SalesWizard", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("PurchaseWizard", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("SalesOrder", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("PurchaseOrder", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("ProductWizard", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Ledger", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("DocumentLines", StringComparison.OrdinalIgnoreCase))
        {
            return WindowProfile.Large;
        }

        return WindowProfile.Wizard;
    }

    private static void ApplyLoginSizing(Window window, Rect area)
    {
        window.MinWidth = 760;
        window.MinHeight = 520;
        window.MaxWidth = Math.Min(980, area.Width * 0.92);
        window.MaxHeight = area.Height * 0.92;
        window.Width = Math.Min(window.MaxWidth, Math.Max(window.MinWidth, 920));
        window.Height = Math.Min(window.MaxHeight, Math.Max(window.MinHeight, 560));
        window.SizeToContent = SizeToContent.Manual;
    }

    private static void ApplyCompactSizing(Window window, Rect area)
    {
        var minWidth = window.MinWidth > 0 ? window.MinWidth : 420;
        var minHeight = window.MinHeight > 0 ? window.MinHeight : 360;
        window.MinWidth = Math.Min(minWidth, area.Width * 0.85);
        window.MinHeight = Math.Min(minHeight, area.Height * 0.75);
        window.MaxWidth = area.Width * 0.98;
        window.MaxHeight = area.Height * 0.95;
        var designWidth = window.Width > 0 ? window.Width : 460;
        var designHeight = window.Height > 0 ? window.Height : 300;
        window.Width = Clamp(designWidth, window.MinWidth, window.MaxWidth);
        window.Height = Clamp(designHeight, window.MinHeight, window.MaxHeight);
    }

    private static void ApplyWizardSizing(Window window, Rect area)
    {
        var minWidth = window.MinWidth > 0 ? window.MinWidth : 680;
        var minHeight = window.MinHeight > 0 ? window.MinHeight : 460;
        window.MinWidth = Math.Min(minWidth, area.Width * 0.88);
        window.MinHeight = Math.Min(minHeight, area.Height * 0.72);
        window.MaxWidth = area.Width * 0.98;
        window.MaxHeight = area.Height * 0.96;
        var designWidth = window.Width > 0 ? window.Width : area.Width * 0.78;
        var designHeight = window.Height > 0 ? window.Height : area.Height * 0.82;
        window.Width = Clamp(designWidth, window.MinWidth, window.MaxWidth);
        window.Height = Clamp(designHeight, window.MinHeight, window.MaxHeight);
    }

    private static void ApplyLargeSizing(Window window, Rect area)
    {
        var minWidth = window.MinWidth > 0 ? window.MinWidth : 820;
        var minHeight = window.MinHeight > 0 ? window.MinHeight : 560;
        window.MinWidth = Math.Min(minWidth, area.Width * 0.9);
        window.MinHeight = Math.Min(minHeight, area.Height * 0.75);
        window.MaxWidth = area.Width * 0.99;
        window.MaxHeight = area.Height * 0.97;
        var designWidth = window.Width > 0 ? window.Width : area.Width * 0.9;
        var designHeight = window.Height > 0 ? window.Height : area.Height * 0.88;
        window.Width = Clamp(designWidth, window.MinWidth, window.MaxWidth);
        window.Height = Clamp(designHeight, window.MinHeight, window.MaxHeight);
    }

    private static void ApplyPosSizing(Window window, Rect area)
    {
        window.MinWidth = Math.Min(1024, area.Width * 0.92);
        window.MinHeight = Math.Min(640, area.Height * 0.8);
        window.MaxWidth = area.Width;
        window.MaxHeight = area.Height;
        FillWorkArea(window, area);
    }

    private static void FillWorkArea(Window window, Rect area)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.WindowState = WindowState.Normal;
        window.Left = area.Left;
        window.Top = area.Top;
        window.Width = area.Width;
        window.Height = area.Height;
    }

    private static void CenterOnWorkArea(Window window)
    {
        if (window.WindowState is WindowState.Maximized or WindowState.Minimized)
        {
            return;
        }

        var profile = ResolveProfile(window);
        if (profile == WindowProfile.Pos)
        {
            return;
        }

        var area = GetWorkArea(window);
        var width = window.ActualWidth > 1 ? window.ActualWidth : window.Width;
        var height = window.ActualHeight > 1 ? window.ActualHeight : window.Height;
        if (width <= 1 || double.IsNaN(width))
        {
            width = window.Width > 0 ? window.Width : window.MinWidth;
        }

        if (height <= 1 || double.IsNaN(height))
        {
            height = window.Height > 0 ? window.Height : window.MinHeight;
        }

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = area.Left + Math.Max(0, (area.Width - width) / 2);
        window.Top = area.Top + Math.Max(0, (area.Height - height) / 2);
    }

    private static void ScheduleCenterOnWorkArea(Window window)
    {
        if (ResolveProfile(window) == WindowProfile.Pos)
        {
            return;
        }

        window.Dispatcher.BeginInvoke(CenterOnWorkArea, DispatcherPriority.Loaded, window);
        window.Dispatcher.BeginInvoke(CenterOnWorkArea, DispatcherPriority.Render, window);
    }

    private static Rect GetWorkArea(Window window)
    {
        _ = window;
        return new Rect(
            SystemParameters.WorkArea.Left,
            SystemParameters.WorkArea.Top,
            SystemParameters.WorkArea.Width,
            SystemParameters.WorkArea.Height);
    }

    private static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));

    private enum WindowProfile
    {
        Login,
        Compact,
        Wizard,
        Large,
        Pos
    }
}
