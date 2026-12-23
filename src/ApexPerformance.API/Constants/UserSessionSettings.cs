namespace ApexPerformance.API.Constants;

public static class UserSessionSettings
{
    /// <summary>
    /// Claim in login token with id of the user session
    /// it belongs to, so revoked sessions can be rejected.
    /// </summary>
    public const string SessionIdClaim = "session_id";
}

public static class SessionRevokeReasons
{
    /// <summary>User logged in on another device.</summary>
    public const string NewLogin = "NewLogin";

    /// <summary>Session revoked through administration.</summary>
    public const string Administrator = "Administrator";

    /// <summary>User logged out.</summary>
    public const string Logout = "Logout";

    /// <summary>User set a new password on another device or from an emailed link.</summary>
    public const string PasswordChanged = "PasswordChanged";
}

public static class UserSessionChannels
{
    /// <summary>Login in the webshop (shop.apex-performance.fit).</summary>
    public const string Shop = "Shop";
}
