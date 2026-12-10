namespace ApexPerformance.API.Constants;

public static class AuthenticationSettings
{
    /// <summary>
    /// How long the set password link sent
    /// to newly created clients and coaches is valid.
    /// </summary>
    public const int SetPasswordLinkValidHours = 72;

    /// <summary>
    /// Minimum length of a new password (creating a user, setting or
    /// resetting a password). Logins still accept older, shorter passwords.
    /// </summary>
    public const int MinPasswordLength = 8;
}
