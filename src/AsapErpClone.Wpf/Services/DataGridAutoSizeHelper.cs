using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Sizes DataGrid columns to their content and enables horizontal scrolling when needed.
/// </summary>
public static class DataGridAutoSizeHelper
{
    private static readonly DependencyProperty IsItemsSourceHookedProperty =
        DependencyProperty.RegisterAttached(
            "IsItemsSourceHooked",
            typeof(bool),
            typeof(DataGridAutoSizeHelper),
            new PropertyMetadata(false));

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(DataGridAutoSizeHelper),
            new PropertyMetadata(true));

    static DataGridAutoSizeHelper()
    {
        EventManager.RegisterClassHandler(
            typeof(DataGrid),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnGridLoaded));
    }

    public static bool GetIsEnabled(DataGrid grid) => (bool)grid.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DataGrid grid, bool value) => grid.SetValue(IsEnabledProperty, value);

    public static void Apply(DataGrid grid)
    {
        if (!GetIsEnabled(grid))
        {
            return;
        }

        grid.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        grid.CanUserResizeColumns = true;
        // Auto considers both header text and cell text when measuring.
        grid.ColumnWidth = DataGridLength.Auto;

        foreach (var column in grid.Columns)
        {
            NormalizeColumnWidth(column);
        }
    }

    public static void ScheduleApply(DataGrid grid)
    {
        if (!GetIsEnabled(grid))
        {
            return;
        }

        grid.Dispatcher.BeginInvoke(
            () =>
            {
                if (grid.IsLoaded)
                {
                    Apply(grid);
                }
            },
            DispatcherPriority.Loaded);
    }

    private static void OnGridLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DataGrid grid || !GetIsEnabled(grid))
        {
            return;
        }

        HookItemsSourceChanges(grid);
        ScheduleApply(grid);
    }

    private static void HookItemsSourceChanges(DataGrid grid)
    {
        if (grid.ReadLocalValue(IsItemsSourceHookedProperty) is true)
        {
            return;
        }

        grid.SetValue(IsItemsSourceHookedProperty, true);
        DependencyPropertyDescriptor
            .FromProperty(ItemsControl.ItemsSourceProperty, typeof(DataGrid))
            .AddValueChanged(grid, (_, _) => ScheduleApply(grid));
    }

    private static void NormalizeColumnWidth(DataGridColumn column)
    {
        var header = column.Header?.ToString() ?? string.Empty;
        var isAction = header.Contains("Action", StringComparison.OrdinalIgnoreCase);
        var minFloor = isAction ? 80 : 48;
        var wasStar = column.Width.IsStar;
        var wasAbsolute = column.Width.IsAbsolute;

        // Keep action columns compact; all other columns auto-fit header + cell content.
        column.Width = DataGridLength.Auto;
        column.MinWidth = Math.Max(column.MinWidth, minFloor);

        if (wasStar)
        {
            column.Width = DataGridLength.Auto;
            return;
        }

        if (wasAbsolute)
        {
            column.Width = DataGridLength.Auto;
            return;
        }

        if (column.MinWidth < minFloor)
        {
            column.MinWidth = minFloor;
        }
    }
}
