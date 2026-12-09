using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ApexPerformance.API.Database.Entities;
using FastEndpoints.Security;

namespace ApexPerformance.API.Extensions;

/// <summary>
/// Tokens in emailed links for setting a password (new client or coach,
/// registration, forgot password). They are signed with the API key,
/// so they carry a purpose claim: <see cref="UserSessionTokenValidation"/>
/// accepts them only on the set password endpoint, never as a login.
/// A stamp of the user's current password makes the link single use:
/// once the password is set, the stamp no longer matches.
/// </summary>
public static class PasswordLinkTokens
{
    public const string PurposeClaim = "purpose";
    public const string Purpose = "set-password";
    public const string PasswordStampClaim = "pwd_stamp";

    /// <summary>The only endpoint a password link token works on.</summary>
    public const string SetPasswordPath = "/api/users/reset-password";

    public static string Create(User user, string signingKey, TimeSpan validFor)
        => JwtBearer.CreateToken(o =>
        {
            o.SigningKey = signingKey;
            o.ExpireAt = DateTime.UtcNow.Add(validFor);
            o.User.Claims.Add(
                ("name", user.UserName),
                ("sub", user.Id.ToString()),
                (PurposeClaim, Purpose),
                (PasswordStampClaim, PasswordStamp(user.Password, signingKey)));
        });

    /// <summary>
    /// Changes whenever the password changes. Keyed with the server
    /// key, so the token does not reveal anything about the hash.
    /// </summary>
    public static string PasswordStamp(string passwordHash, string signingKey)
    {
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(signingKey + ":" + Purpose),
            Encoding.UTF8.GetBytes(passwordHash));

        return Convert.ToHexString(hash, 0, 16);
    }

    public static bool IsSetPasswordRequest(HttpRequest request)
        => HttpMethods.IsPost(request.Method) &&
           string.Equals(request.Path.Value?.TrimEnd('/'), SetPasswordPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>Tokens with any purpose claim are never logins.</summary>
    public static bool HasPurpose(ClaimsPrincipal principal)
        => principal.HasClaim(x => x.Type == PurposeClaim);

    /// <summary>
    /// Link tokens sent before purpose claims existed: only name and sub,
    /// no roles. They expire within 72 hours of being sent.
    /// </summary>
    public static bool IsLegacyLinkToken(ClaimsPrincipal principal)
        => !HasPurpose(principal) && !principal.HasClaim(x => x.Type == "role");
}
