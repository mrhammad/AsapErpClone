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
            DataGridAutoSizeHelper.ScheduleApply(grid);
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
            DataGridAutoSizeHelper.ScheduleApply(grid);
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

    public static void CommitEditAndRefresh(DataGrid grid, object? itemsSource)
    {
        if (itemsSource is null)
        {
            return;
        }

        EndEditTransaction(grid, itemsSource);
        RefreshItems(grid, itemsSource);
    }

    /// <summary>
    /// Ends any active cell/row edit so items can be removed or refreshed safely.
    /// </summary>
    public static void EndEditTransaction(DataGrid grid, object? itemsSource)
    {
        try
        {
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
        }
        catch (InvalidOperationException)
        {
            // Row is not in edit mode.
        }

        if (itemsSource is null || !IsInEditTransaction(itemsSource))
        {
            return;
        }

        try
        {
            grid.CancelEdit(DataGridEditingUnit.Cell);
            grid.CancelEdit(DataGridEditingUnit.Row);
        }
        catch (InvalidOperationException)
        {
            // Already out of edit mode.
        }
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
