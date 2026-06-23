using System.Windows;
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
        ResponsiveLayoutService.RegisterWindowHandlers();
        EnsureBuiltInSuperAdminExists();
        PresentLoginWindow();
    }

    private static void EnsureBuiltInSuperAdminExists()
    {
        var configurationService = new ConfigurationService(AppContext.BaseDirectory);
        var recordStore = new JsonRecordStore("AsapErpClone");
        var schemaCatalog = configurationService.LoadSchemaCatalog();
        var bootstrap = new SystemUserBootstrapService(recordStore, schemaCatalog);
        bootstrap.EnsureSuperAdminExists();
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
