using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public static class AppSession
{
    public static AuthenticatedUser? CurrentUser { get; private set; }

    public static bool IsAuthenticated => CurrentUser is not null;

    public static bool IsSuperUser =>
        CurrentUser?.IsSuperUser == true ||
        CurrentUser?.Username.Equals("admin", StringComparison.OrdinalIgnoreCase) == true;

    public static void SignIn(AuthenticatedUser user) => CurrentUser = user;

    public static void SignOut() => CurrentUser = null;
}
