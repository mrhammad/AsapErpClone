using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AsapErpClone.Wpf.Behaviors;
using AsapErpClone.Wpf.Services;
using AsapErpClone.Wpf.Views;
using QuestPDF.Infrastructure;

namespace AsapErpClone.Wpf;

public partial class App : Application
{
    static App()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }
    private void Application_Startup(object sender, StartupEventArgs e)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        CopyTextMenuRegistration.Register();
        ResponsiveLayoutService.RegisterWindowHandlers();
        if (!EnsureSqlConnectionConfigured())
        {
            Shutdown();
            return;
        }

        InitializePersistence();
        EnsureBuiltInSuperAdminExists();
        EnsureDefaultSqlSettingsSeeded();
        PresentLoginWindow();
    }

    private static void EnsureBuiltInSuperAdminExists()
    {
        var configurationService = new ConfigurationService(AppContext.BaseDirectory);
        var recordStore = new JsonRecordStore(DataPersistenceRuntime.Options.AppName);
        var schemaCatalog = configurationService.LoadSchemaCatalog();
        var bootstrap = new SystemUserBootstrapService(recordStore, schemaCatalog);
        bootstrap.EnsureSuperAdminExists();

        var roleLookup = new RoleLookupService(recordStore, schemaCatalog);
        roleLookup.EnsureDefaultRoles();
    }

    private static void EnsureDefaultSqlSettingsSeeded()
    {
        var configurationService = new ConfigurationService(AppContext.BaseDirectory);
        var recordStore = new JsonRecordStore(DataPersistenceRuntime.Options.AppName);
        var schemaCatalog = configurationService.LoadSchemaCatalog();

        // Seeds into MS SQL module tables (e.g. mod_settings_expiry_alerts) on any fresh database.
        new ExpiryAlertSettingsService(recordStore, schemaCatalog).EnsureDefaultPersisted();
    }

    private static void InitializePersistence()
    {
        DataPersistenceRuntime.Reset();
        var options = DataPersistenceRuntime.Options;
        var configurationService = new ConfigurationService(AppContext.BaseDirectory);
        var schemaCatalog = configurationService.LoadSchemaCatalog();
        ExportSchemaScript(options, schemaCatalog);

        var migrationRunner = new SqlSchemaMigrationRunner(options, schemaCatalog);
        migrationRunner.Run();

        if (options.AutoImportFromJsonOnFirstRun && SqlPersistenceHelpers.CanUseSql(options))
        {
            var importer = new JsonToSqlImporterService(options, schemaCatalog);
            importer.ImportAll();
        }
    }

    private static bool EnsureSqlConnectionConfigured()
    {
        DataPersistenceRuntime.Reset();
        var options = DataPersistenceRuntime.Options;

        var seedConnectionString = options.SqlConnectionString;
        if (!string.IsNullOrWhiteSpace(seedConnectionString) &&
            SqlPersistenceHelpers.CanConnectForSetup(seedConnectionString, out _) &&
            SqlPersistenceHelpers.TargetDatabaseExists(seedConnectionString))
        {
            return true;
        }

        while (true)
        {
            var setupWindow = new DatabaseConnectionSetupWindow(seedConnectionString);
            var accepted = ModelessDialogRunner.Show(setupWindow);
            if (accepted != true)
            {
                return false;
            }

            var input = setupWindow.ConnectionString;
            if (!SqlPersistenceHelpers.CanConnectForSetup(input, out var statusMessage))
            {
                MessageBox.Show(
                    $"Unable to connect using the provided connection string.\n\n{statusMessage}",
                    "ASAP ERP",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                seedConnectionString = input;
                continue;
            }

            var optionsForValidation = new DataPersistenceOptions
            {
                AppName = options.AppName,
                Mode = options.Mode,
                SqlConnectionString = input,
                AutoMigrateSchema = options.AutoMigrateSchema,
                AutoImportFromJsonOnFirstRun = options.AutoImportFromJsonOnFirstRun
            };

            try
            {
                SqlPersistenceHelpers.EnsureDatabaseExists(optionsForValidation);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Connected to SQL Server, but the application could not create/access the target database.\n\n" +
                    "Please verify that this SQL login has permission to create/open databases or use an existing database.\n\n" +
                    $"Details: {ex.Message}",
                    "ASAP ERP",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                seedConnectionString = input;
                continue;
            }

            if (!SqlPersistenceHelpers.EnsureCurrentLoginCanAccessTargetDatabase(input, out var accessSetupMessage))
            {
                MessageBox.Show(
                    "Connected to SQL Server and database exists, but the app could not grant DB access for this login.\n\n" +
                    accessSetupMessage,
                    "ASAP ERP",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                seedConnectionString = input;
                continue;
            }

            if (!SqlPersistenceHelpers.CanOpenTargetDatabase(input, out var targetOpenMessage))
            {
                if (!TryOpenTargetDatabaseWithRetry(input, out targetOpenMessage))
                {
                    MessageBox.Show(
                        "Connection string is accepted, but the target database is still not accessible.\n\n" +
                        "Please verify database name, SQL login permissions, and SQL authentication mode.\n\n" +
                        targetOpenMessage,
                        "ASAP ERP",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    seedConnectionString = input;
                    continue;
                }
            }

            DataPersistenceRuntime.SaveSqlConnectionString(input);
            DataPersistenceRuntime.Reset();
            return true;
        }
    }

    private static bool TryOpenTargetDatabaseWithRetry(string connectionString, out string message)
    {
        const int maxAttempts = 15;
        const int initialDelayMs = 500;
        const int maxDelayMs = 2000;
        message = "Target database is not accessible.";
        using var progress = ShowFinalizingDatabaseSetupWindow();
        var delayMs = initialDelayMs;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            if (SqlPersistenceHelpers.CanOpenTargetDatabase(connectionString, out message))
            {
                return true;
            }

            if (attempt < maxAttempts)
            {
                Thread.Sleep(delayMs);
                ProcessUiEvents();
                delayMs = Math.Min(maxDelayMs, delayMs + 200);
            }
        }

        return false;
    }

    private static IDisposable ShowFinalizingDatabaseSetupWindow()
    {
        var window = new Window
        {
            Title = "ASAP ERP",
            Width = 370,
            Height = 120,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ShowInTaskbar = false,
            Topmost = true,
            Content = new Border
            {
                Padding = new Thickness(18),
                Child = new TextBlock
                {
                    Text = "Finalizing database setup...\nPlease wait.",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 14,
                    VerticalAlignment = System.Windows.VerticalAlignment.Center
                }
            }
        };
        window.Show();
        ProcessUiEvents();
        return new WindowLifetime(window);
    }

    private static void ProcessUiEvents()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new DispatcherOperationCallback(_ =>
            {
                frame.Continue = false;
                return null;
            }),
            null);
        Dispatcher.PushFrame(frame);
    }

    private sealed class WindowLifetime : IDisposable
    {
        private readonly Window _window;

        public WindowLifetime(Window window)
        {
            _window = window;
        }

        public void Dispose()
        {
            _window.Close();
        }
    }

    private static void ExportSchemaScript(DataPersistenceOptions options, ModuleSchemaCatalog schemaCatalog)
    {
        try
        {
            var builder = new SqlMigrationScriptBuilder();
            var sqlDirectory = Path.Combine(AppContext.BaseDirectory, "Sql");
            Directory.CreateDirectory(sqlDirectory);
            var scriptPath = Path.Combine(sqlDirectory, "AsapErpClone.FullSchema.sql");
            var databaseName = ResolveDatabaseName(options.SqlConnectionString) ?? "AsapErpClone";
            var script = builder.BuildFullSchemaScript(schemaCatalog, databaseName);
            File.WriteAllText(scriptPath, script);
        }
        catch
        {
            // non-blocking export
        }
    }

    private static string? ResolveDatabaseName(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        var parts = connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            var index = part.IndexOf('=');
            if (index <= 0 || index >= part.Length - 1)
            {
                continue;
            }

            var key = part[..index].Trim();
            if (!key.Equals("Database", StringComparison.OrdinalIgnoreCase) &&
                !key.Equals("Initial Catalog", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return part[(index + 1)..].Trim();
        }

        return null;
    }

    public void PresentLoginWindow()
    {
        AppSession.SignOut();
        MainWindow = null;

        var loginWindow = new LoginWindow();
        loginWindow.AuthenticationSucceeded += (_, _) =>
        {
            try
            {
                var mainWindow = new MainWindow();
                MainWindow = mainWindow;
                mainWindow.Show();
                loginWindow.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"The application could not start.\n\n{ex.Message}",
                    "ASAP ERP",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                AppSession.SignOut();
                Shutdown();
            }
        };

        loginWindow.Closed += (_, _) =>
        {
            if (MainWindow is null)
            {
                Shutdown();
            }
        };

        loginWindow.Show();
    }
}
