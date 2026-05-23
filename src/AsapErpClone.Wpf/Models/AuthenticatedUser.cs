namespace AsapErpClone.Wpf.Models;

public sealed class AuthenticatedUser
{
    public string FullName { get; init; } = string.Empty;

    public string Username { get; init; } = string.Empty;

    public string Email { get; init; } = string.Empty;

    public string Role { get; init; } = string.Empty;

    public bool IsSuperUser { get; init; }

    public string DisplayName =>
        string.IsNullOrWhiteSpace(FullName) ? Username : FullName;
}
