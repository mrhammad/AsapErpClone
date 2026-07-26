using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public static class AppSession
{
    public static AuthenticatedUser? CurrentUser { get; private set; }

    public static bool IsAuthenticated => CurrentUser is not null;

    public static bool IsSuperUser =>
        CurrentUser?.IsSuperUser == true ||
        CurrentUser?.Username.Equals("admin", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// Whether payment supervision applies to the signed-in user. Super users never go
    /// through supervision; regular users follow their per-user configuration
    /// (defaults to enabled when unknown).
    /// </summary>
    public static bool PaymentSupervisionEnabled =>
        !IsSuperUser && (CurrentUser?.PaymentSupervisionEnabled ?? true);

    /// <summary>
    /// True when the signed-in user should have payments applied/approved immediately
    /// (no supervision queue). Note: purchases always bypass supervision for every user.
    /// </summary>
    public static bool BypassPaymentSupervision =>
        IsSuperUser || CurrentUser?.PaymentSupervisionEnabled == false;

    /// <summary>
    /// Whether the Load Form workflow/features are available to the signed-in user.
    /// Follows the role configuration for every user (including Super Admin).
    /// Defaults to enabled when unknown.
    /// </summary>
    public static bool LoadFormEnabled =>
        CurrentUser?.LoadFormEnabled ?? true;

    public static void SignIn(AuthenticatedUser user) => CurrentUser = user;

    public static void SignOut() => CurrentUser = null;
}
