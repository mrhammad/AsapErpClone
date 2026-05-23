using System.Collections;
using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Refreshes DataGrid rows without throwing during an active ICollectionView edit transaction.
/// </summary>
public static class DataGridRefreshHelper
{
    public static void BindAndRefresh(DataGrid grid, object? itemsSource)
    {
        if (itemsSource is null)
        {
            return;
        }

        if (!ReferenceEquals(grid.ItemsSource, itemsSource))
        {
            grid.ItemsSource = (IEnumerable)itemsSource;
            return;
        }

        RefreshItems(grid, itemsSource);
    }

    public static void RefreshItems(DataGrid grid, object? itemsSource)
    {
        if (itemsSource is null)
        {
            return;
        }

        if (!ReferenceEquals(grid.ItemsSource, itemsSource))
        {
            grid.ItemsSource = (IEnumerable)itemsSource;
            return;
        }

        if (IsInEditTransaction(itemsSource))
        {
            return;
        }

        try
        {
            grid.Items.Refresh();
        }
        catch (InvalidOperationException)
        {
            // Grid or collection view is still committing an edit.
        }
    }

    public static void ScheduleRefresh(DataGrid grid, object? itemsSource, Dispatcher dispatcher)
    {
        dispatcher.BeginInvoke(
            () => RefreshItems(grid, itemsSource),
            DispatcherPriority.ApplicationIdle);
    }

    private static bool IsInEditTransaction(object itemsSource)
    {
        if (CollectionViewSource.GetDefaultView(itemsSource) is IEditableCollectionView editableView)
        {
            return editableView.IsAddingNew || editableView.IsEditingItem;
        }

        return false;
    }
}
