using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace HeaderClickRepro;

public class Row { public string A { get; set; } = "1"; public string B { get; set; } = "2"; }

public partial class App : Application
{
    [STAThread]
    public static void Main()
    {
        var app = new App();
        app.DispatcherUnhandledException += (_, e) =>
        {
            Console.WriteLine("UNHANDLED: " + e.Exception.GetType().Name + ": " + e.Exception.Message);
            e.Handled = true;
        };

        // Mimic ApplicationTheme: new ContextMenu per TextBlock via x:Shared=False equivalent
        var textStyle = new Style(typeof(TextBlock));
        textStyle.Setters.Add(new Setter(FrameworkElement.ContextMenuProperty, new ContextMenu()));

        var window = new Window { Title = "Repro", Width = 500, Height = 300 };
        window.Resources.Add(typeof(TextBlock), textStyle);

        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            ItemsSource = new ObservableCollection<Row> { new(), new() }
        };
        grid.Columns.Add(new DataGridTextColumn { Header = "Qty", Binding = new Binding("A"), Width = 100 });
        grid.Columns.Add(new DataGridTextColumn { Header = "Rate", Binding = new Binding("B"), Width = 100 });

        grid.PreviewMouseLeftButtonDown += (_, e) =>
        {
            Console.WriteLine("Preview OriginalSource=" + e.OriginalSource?.GetType().FullName);
            try
            {
                FindVisualParent<DataGridCell>(e.OriginalSource as DependencyObject);
                Console.WriteLine("FindVisualParent OK");
            }
            catch (Exception ex)
            {
                Console.WriteLine("CRASH: " + ex.GetType().Name + ": " + ex.Message);
                throw;
            }
        };

        // Also test sorting path without our handler by creating second grid
        var reportGrid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            ItemsSource = new ObservableCollection<Row> { new(), new() }
        };
        reportGrid.Columns.Add(new DataGridTextColumn { Header = "Col1", Binding = new Binding("A"), Width = 100 });
        reportGrid.Sorting += (_, e) => Console.WriteLine("Sorting column " + e.Column.Header);

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "Sales-like grid:" });
        panel.Children.Add(grid);
        panel.Children.Add(new TextBlock { Text = "Report-like grid:" });
        panel.Children.Add(reportGrid);
        window.Content = panel;

        window.Loaded += async (_, _) =>
        {
            await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

            // Directly prove Run crash path used by Sales wizard
            var run = new Run("Qty");
            var tb = new TextBlock(run);
            try
            {
                FindVisualParent<DataGridCell>(run);
                Console.WriteLine("Unexpected: Run walk succeeded");
            }
            catch (Exception ex)
            {
                Console.WriteLine("Confirmed Run walk crash: " + ex.Message);
            }

            // Check if header TextBlock got context menu from implicit style
            var header = FindDescendant<DataGridColumnHeader>(grid, h => Equals(h.Content?.ToString(), "Qty"));
            var headerTb = header == null ? null : FindDescendant<TextBlock>(header, _ => true);
            Console.WriteLine("Header TB ContextMenu set: " + (headerTb?.ContextMenu != null));
            if (headerTb != null)
            {
                foreach (var inline in headerTb.Inlines)
                    Console.WriteLine("Inline type: " + inline.GetType().Name);
            }

            // Simulate click with OriginalSource = first Run inside header text
            if (headerTb?.Inlines.FirstInline is Run headerRun)
            {
                var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
                };
                // OriginalSource is set by RaiseEvent from the element that raises - Raise from grid after setting?
                // Manually invoke handler-equivalent:
                try
                {
                    FindVisualParent<DataGridCell>(headerRun);
                    Console.WriteLine("Header Run walk OK");
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Header Run walk CRASH: " + ex.Message);
                }
            }

            // Trigger sort on report grid (native)
            try
            {
                var view = CollectionViewSource.GetDefaultView(reportGrid.ItemsSource);
                view.SortDescriptions.Clear();
                view.SortDescriptions.Add(new System.ComponentModel.SortDescription("A", System.ComponentModel.ListSortDirection.Ascending));
                Console.WriteLine("Report sort OK");
            }
            catch (Exception ex)
            {
                Console.WriteLine("Report sort CRASH: " + ex.Message);
            }

            window.Close();
        };

        app.Run(window);
    }

    static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child != null)
        {
            if (child is T t) return t;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    static T? FindDescendant<T>(DependencyObject root, Func<T, bool> pred) where T : DependencyObject
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t && pred(t)) return t;
            var nested = FindDescendant(child, pred);
            if (nested != null) return nested;
        }
        return null;
    }
}
