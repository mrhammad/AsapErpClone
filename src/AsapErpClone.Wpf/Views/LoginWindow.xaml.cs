using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class LoginWindow : Window
{
    private static readonly RoutedCommand SignInCommand = new(nameof(SignInCommand), typeof(LoginWindow));

    private readonly UserAuthenticationService _authenticationService;
    private bool _isSigningIn;

    public event EventHandler? AuthenticationSucceeded;

    public LoginWindow()
    {
        InitializeComponent();

        var configurationService = new ConfigurationService(AppContext.BaseDirectory);
        var recordStore = new JsonRecordStore("AsapErpClone");
        var schemaCatalog = configurationService.LoadSchemaCatalog();
        _authenticationService = new UserAuthenticationService(recordStore, schemaCatalog);

        CommandBindings.Add(new CommandBinding(SignInCommand, (_, _) => QueueSignIn()));
        InputBindings.Add(new KeyBinding(SignInCommand, Key.Enter, ModifierKeys.None));
        InputBindings.Add(new KeyBinding(SignInCommand, Key.Return, ModifierKeys.None));

        UsernameTextBox.PreviewKeyDown += CredentialField_OnPreviewKeyDown;
        PasswordBox.PreviewKeyDown += CredentialField_OnPreviewKeyDown;

        Loaded += (_, _) => UsernameTextBox.Focus();
    }

    private void CredentialField_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Return))
        {
            return;
        }

        e.Handled = true;
        QueueSignIn();
    }

    private void QueueSignIn()
    {
        // Read PasswordBox after the current key event finishes (Enter can fire before the password is committed).
        Dispatcher.BeginInvoke(AttemptSignIn, DispatcherPriority.Input);
    }

    private void SignInButton_OnClick(object sender, RoutedEventArgs e) => AttemptSignIn();

    private void AttemptSignIn()
    {
        if (_isSigningIn)
        {
            return;
        }

        _isSigningIn = true;
        try
        {
            ErrorText.Visibility = Visibility.Collapsed;
            ErrorText.Text = string.Empty;

            if (!_authenticationService.TryAuthenticate(
                    UsernameTextBox.Text,
                    PasswordBox.Password,
                    out var user,
                    out var errorMessage))
            {
                ErrorText.Text = errorMessage;
                ErrorText.Visibility = Visibility.Visible;
                PasswordBox.Clear();
                PasswordBox.Focus();
                return;
            }

            AppSession.SignIn(user!);
            AuthenticationSucceeded?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            ErrorText.Text = $"Sign-in failed: {ex.Message}";
            ErrorText.Visibility = Visibility.Visible;
        }
        finally
        {
            _isSigningIn = false;
        }
    }
}
