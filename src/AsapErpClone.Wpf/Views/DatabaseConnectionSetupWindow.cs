using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.SqlClient;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public sealed class DatabaseConnectionSetupWindow : Window
{
    private readonly TextBox _serverTextBox;
    private readonly TextBox _databaseTextBox;
    private readonly ComboBox _authenticationComboBox;
    private readonly TextBox _userNameTextBox;
    private readonly PasswordBox _passwordBox;
    private readonly TextBlock _generatedPreviewText;

    public DatabaseConnectionSetupWindow(string initialConnectionString)
    {
        Title = "Database Setup";
        Width = 760;
        Height = 390;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = (System.Windows.Media.Brush?)Application.Current.TryFindResource("AppBackgroundBrush") ?? System.Windows.Media.Brushes.White;

        var root = new Grid
        {
            Margin = new Thickness(20)
        };

        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var title = new TextBlock
        {
            Text = "Configure SQL Server Connection",
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        };
        Grid.SetRow(title, 0);
        root.Children.Add(title);

        var subtitle = new TextBlock
        {
            Text = "Enter server and credentials. The app will build the connection string automatically.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        };
        Grid.SetRow(subtitle, 1);
        root.Children.Add(subtitle);

        var formGrid = new Grid();
        formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        formGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        formGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        AddLabel(formGrid, 0, "Server / Instance:");
        _serverTextBox = new TextBox
        {
            Text = ".\\SQLEXPRESS"
        };
        AddInput(formGrid, 0, _serverTextBox);

        AddLabel(formGrid, 1, "Database Name:");
        _databaseTextBox = new TextBox
        {
            Text = "AsapErpClone"
        };
        AddInput(formGrid, 1, _databaseTextBox);

        AddLabel(formGrid, 2, "Authentication:");
        _authenticationComboBox = new ComboBox
        {
            ItemsSource = new[] { "SQL Server Authentication", "Windows Authentication" },
            SelectedIndex = 0
        };
        AddInput(formGrid, 2, _authenticationComboBox);

        AddLabel(formGrid, 3, "User Name:");
        _userNameTextBox = new TextBox
        {
            Text = "sa"
        };
        AddInput(formGrid, 3, _userNameTextBox);

        AddLabel(formGrid, 4, "Password:");
        _passwordBox = new PasswordBox();
        AddInput(formGrid, 4, _passwordBox);

        AddLabel(formGrid, 5, "Preview:");
        _generatedPreviewText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = System.Windows.Media.Brushes.DimGray
        };
        AddInput(formGrid, 5, _generatedPreviewText);

        Grid.SetRow(formGrid, 2);
        root.Children.Add(formGrid);

        var buttonPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };

        var cancelButton = new Button
        {
            Content = "Exit",
            MinWidth = 100,
            Margin = new Thickness(0, 0, 8, 0)
        };
        cancelButton.Click += (_, _) =>
        {
            this.CloseWithResult(false);
        };

        var testButton = new Button
        {
            Content = "Test Connection",
            MinWidth = 130,
            Margin = new Thickness(0, 0, 8, 0)
        };
        testButton.Click += (_, _) =>
        {
            var value = BuildConnectionString();
            if (string.IsNullOrWhiteSpace(value))
            {
                MessageBox.Show(
                    "Please enter valid server/database values.",
                    "ASAP ERP",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                _serverTextBox.Focus();
                return;
            }

            if (SqlPersistenceHelpers.CanConnectForSetup(value, out var statusMessage))
            {
                MessageBox.Show(
                    statusMessage,
                    "ASAP ERP",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(
                    statusMessage,
                    "ASAP ERP",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        };

        var saveButton = new Button
        {
            Content = "Save and Continue",
            MinWidth = 160,
            Style = (Style?)Application.Current.TryFindResource("PrimaryActionButtonStyle")
        };
        saveButton.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_serverTextBox.Text) ||
                string.IsNullOrWhiteSpace(_databaseTextBox.Text))
            {
                MessageBox.Show(
                    "Please enter Server and Database name.",
                    "ASAP ERP",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                _serverTextBox.Focus();
                return;
            }

            if (UsesSqlAuthentication() && string.IsNullOrWhiteSpace(_userNameTextBox.Text))
            {
                MessageBox.Show(
                    "Please enter SQL User Name.",
                    "ASAP ERP",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                _userNameTextBox.Focus();
                return;
            }

            this.CloseWithResult(true);
        };

        buttonPanel.Children.Add(cancelButton);
        buttonPanel.Children.Add(testButton);
        buttonPanel.Children.Add(saveButton);
        Grid.SetRow(buttonPanel, 3);
        root.Children.Add(buttonPanel);

        Content = root;
        HookPreviewEvents();
        ApplyInitialConnectionString(initialConnectionString);
        RefreshPreview();
        Loaded += (_, _) => _serverTextBox.Focus();
    }

    public string ConnectionString => BuildConnectionString();

    private void HookPreviewEvents()
    {
        _serverTextBox.TextChanged += (_, _) => RefreshPreview();
        _databaseTextBox.TextChanged += (_, _) => RefreshPreview();
        _userNameTextBox.TextChanged += (_, _) => RefreshPreview();
        _passwordBox.PasswordChanged += (_, _) => RefreshPreview();
        _authenticationComboBox.SelectionChanged += (_, _) =>
        {
            UpdateAuthenticationFieldState();
            RefreshPreview();
        };
    }

    private void ApplyInitialConnectionString(string initialConnectionString)
    {
        if (string.IsNullOrWhiteSpace(initialConnectionString))
        {
            UpdateAuthenticationFieldState();
            return;
        }

        try
        {
            var builder = new SqlConnectionStringBuilder(initialConnectionString);
            _serverTextBox.Text = builder.DataSource;
            _databaseTextBox.Text = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "AsapErpClone" : builder.InitialCatalog;

            var windowsAuth = builder.IntegratedSecurity || builder.ContainsKey("Trusted_Connection") && builder["Trusted_Connection"]?.ToString()?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;
            _authenticationComboBox.SelectedIndex = windowsAuth ? 1 : 0;

            if (!windowsAuth)
            {
                _userNameTextBox.Text = builder.UserID ?? string.Empty;
                _passwordBox.Password = builder.Password ?? string.Empty;
            }
        }
        catch
        {
            // If parsing fails, keep defaults and allow manual entry.
        }

        UpdateAuthenticationFieldState();
    }

    private bool UsesSqlAuthentication() => _authenticationComboBox.SelectedIndex == 0;

    private void UpdateAuthenticationFieldState()
    {
        var isSqlAuth = UsesSqlAuthentication();
        _userNameTextBox.IsEnabled = isSqlAuth;
        _passwordBox.IsEnabled = isSqlAuth;
    }

    private string BuildConnectionString()
    {
        var server = _serverTextBox.Text.Trim();
        var database = _databaseTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(database))
        {
            return string.Empty;
        }

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = server,
            InitialCatalog = database,
            PersistSecurityInfo = true,
            Pooling = true,
            MultipleActiveResultSets = false,
            ConnectTimeout = 30,
            Encrypt = false,
            TrustServerCertificate = false
        };

        if (UsesSqlAuthentication())
        {
            builder.IntegratedSecurity = false;
            builder.UserID = _userNameTextBox.Text.Trim();
            builder.Password = _passwordBox.Password;
        }
        else
        {
            builder.IntegratedSecurity = true;
        }

        return builder.ConnectionString;
    }

    private void RefreshPreview()
    {
        var built = BuildConnectionString();
        if (string.IsNullOrWhiteSpace(built))
        {
            _generatedPreviewText.Text = "(Enter server and database to generate connection string)";
            return;
        }

        if (UsesSqlAuthentication() && !string.IsNullOrWhiteSpace(_passwordBox.Password))
        {
            var masked = built.Replace(_passwordBox.Password, "********", StringComparison.Ordinal);
            _generatedPreviewText.Text = masked;
            return;
        }

        _generatedPreviewText.Text = built;
    }

    private static void AddLabel(Grid grid, int row, string text)
    {
        var label = new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 8, 10, 6),
            FontWeight = FontWeights.SemiBold
        };
        Grid.SetColumn(label, 0);
        Grid.SetRow(label, row);
        grid.Children.Add(label);
    }

    private static void AddInput(Grid grid, int row, FrameworkElement control)
    {
        control.Margin = new Thickness(0, 6, 0, 6);
        Grid.SetColumn(control, 1);
        Grid.SetRow(control, row);
        grid.Children.Add(control);
    }
}
