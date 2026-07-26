namespace AsapErpClone.Wpf.Models;

public sealed class AuthenticatedUser
{
    public string FullName { get; init; } = string.Empty;

    public string Username { get; init; } = string.Empty;

    public string Email { get; init; } = string.Empty;

    public string Role { get; init; } = string.Empty;

    public bool IsSuperUser { get; init; }

    /// <summary>
    /// When enabled (default), this user's payments (except purchases) go through the
    /// payment supervision queue. When disabled, supervision is bypassed for the user
    /// and their payments are applied/approved immediately across all modules.
    /// </summary>
    public bool PaymentSupervisionEnabled { get; init; } = true;

    /// <summary>
    /// When enabled (default), the Load Form workflow and invoice delivery-status features
    /// are visible to this user. Controlled per role via the Roles settings module.
    /// </summary>
    public bool LoadFormEnabled { get; init; } = true;

    public string DisplayName =>
        string.IsNullOrWhiteSpace(FullName) ? Username : FullName;
}
