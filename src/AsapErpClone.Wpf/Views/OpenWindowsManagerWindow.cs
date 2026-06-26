using System.Windows;
using System.Windows.Controls;

namespace AsapErpClone.Wpf.Views;

public sealed class OpenWindowsManagerWindow : Window
{
    private readonly Func<IReadOnlyList<Window>> _windowProvider;
    private readonly ListBox _listBox;

    public OpenWindowsManagerWindow(Func<IReadOnlyList<Window>> windowProvider)
    {
        _windowProvider = windowProvider;
        Title = "Open Windows";
        Width = 520;
        Height = 430;
        MinWidth = 460;
        MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new Grid
        {
            Margin = new Thickness(12)
        };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var title = new TextBlock
        {
            Text = "Open Application Windows",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8)
        };
        Grid.SetRow(title, 0);
        root.Children.Add(title);

        _listBox = new ListBox
        {
            DisplayMemberPath = nameof(WindowItem.DisplayText),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6)
        };
        Grid.SetRow(_listBox, 1);
        root.Children.Add(_listBox);

        var actionPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };
        Grid.SetRow(actionPanel, 2);

        var refreshButton = new Button
        {
            Content = "Refresh",
            MinWidth = 90,
            Margin = new Thickness(0, 0, 8, 0)
        };
        refreshButton.Click += (_, _) => Reload();

        var activateButton = new Button
        {
            Content = "Activate",
            MinWidth = 90,
            Margin = new Thickness(0, 0, 8, 0)
        };
        activateButton.Click += (_, _) => ActivateSelectedWindow();

        var closeButton = new Button
        {
            Content = "Close Window",
            MinWidth = 110,
            Margin = new Thickness(0, 0, 8, 0)
        };
        closeButton.Click += (_, _) => CloseSelectedWindow();

        var doneButton = new Button
        {
            Content = "Done",
            MinWidth = 90
        };
        doneButton.Click += (_, _) => Close();

        actionPanel.Children.Add(refreshButton);
        actionPanel.Children.Add(activateButton);
        actionPanel.Children.Add(closeButton);
        actionPanel.Children.Add(doneButton);
        root.Children.Add(actionPanel);

        Content = root;
        Loaded += (_, _) => Reload();
        Activated += (_, _) => Reload();
    }

    private void Reload()
    {
        var windows = _windowProvider()
            .Where(window => window != this && window.IsVisible)
            .Select(window => new WindowItem(window))
            .OrderBy(item => item.DisplayText)
            .ToList();

        _listBox.ItemsSource = windows;
        if (windows.Count > 0)
        {
            _listBox.SelectedIndex = 0;
        }
    }

    private void ActivateSelectedWindow()
    {
        if (_listBox.SelectedItem is not WindowItem item || !item.Window.IsVisible)
        {
            return;
        }

        if (item.Window.WindowState == WindowState.Minimized)
        {
            item.Window.WindowState = WindowState.Normal;
        }

        item.Window.Activate();
        item.Window.Focus();
    }

    private void CloseSelectedWindow()
    {
        if (_listBox.SelectedItem is not WindowItem item || !item.Window.IsVisible)
        {
            return;
        }

        item.Window.Close();
        Reload();
    }

    private sealed class WindowItem
    {
        public WindowItem(Window window)
        {
            Window = window;
            var title = string.IsNullOrWhiteSpace(window.Title) ? "(Untitled)" : window.Title;
            DisplayText = $"{title}  [{window.GetType().Name}]";
        }

        public Window Window { get; }
        public string DisplayText { get; }
    }
}
