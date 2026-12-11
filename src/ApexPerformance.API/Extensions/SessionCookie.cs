using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace ApexPerformance.API.Extensions;

/// <summary>
/// The web app's login lives in an HttpOnly cookie instead of localStorage, so a script
/// injected into the page can't read the token. The cookie holds the same login token
/// the login response has in its body (the mobile apps and the webshop keep sending it
/// as a Bearer header). __Host- makes the browser keep it to this host only (Secure,
/// Path=/, no Domain); SameSite=Strict keeps it off requests from other sites.
/// <para>
/// Which token a request uses (<see cref="SelectToken"/>):
/// an Authorization header always wins (the web sends emailed link tokens that way);
/// then the chat hub's access_token query parameter; then the cookie. The cookie is
/// used only on requests the browser marks as coming from the API's own origin:
/// SameSite counts test.apex-performance.fit and apex-performance.fit as the same site,
/// so without this a page on another subdomain could send requests (a form, an image,
/// a WebSocket to the chat hub) that carry the cookie. CORS stays without
/// AllowCredentials, so other origins can't read responses either.
/// </para>
/// Link token rules (<see cref="PasswordLinkTokens"/>, <see cref="UserSessionTokenValidation"/>)
/// apply to a token from the cookie the same as to one from the header.
/// </summary>
public static class SessionCookie
{
    public const string Name = "__Host-apex_session";

    private const string AccessTokenQuery = "access_token";

    public static CookieOptions Options(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = "/",
        IsEssential = true,
        Expires = expires
    };

    /// <summary>Sets the cookie with the login token, until the token expires.</summary>
    public static void Append(HttpResponse response, string loginToken, DateTime expiresAtUtc)
        => response.Cookies.Append(Name, loginToken,
            Options(new DateTimeOffset(DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc))));

    public static void Delete(HttpResponse response)
        => response.Cookies.Delete(Name, Options(null));

    /// <summary>JwtBearerEvents.OnMessageReceived of the API (Program.cs).</summary>
    public static Task OnMessageReceived(MessageReceivedContext context, PathString chatHubPath)
    {
        var token = SelectToken(context.Request, chatHubPath);

        if (token is not null)
            context.Token = token;

        return Task.CompletedTask;
    }

    /// <summary>
    /// The token for the JWT handler to validate, or null to let it read the Authorization
    /// header itself (or to treat the request as anonymous).
    /// </summary>
    public static string? SelectToken(HttpRequest request, PathString chatHubPath)
    {
        // An explicit header always wins: the handler reads it when no token is given.
        if (!string.IsNullOrEmpty(request.Headers.Authorization.ToString()))
            return null;

        // Browsers can't send headers on WebSocket connections, so apps give
        // the chat hub the token in the query string.
        if (request.Path.StartsWithSegments(chatHubPath))
        {
            var queryToken = request.Query[AccessTokenQuery].ToString();

            if (!string.IsNullOrEmpty(queryToken))
                return queryToken;
        }

        var cookieToken = request.Cookies[Name];

        if (string.IsNullOrEmpty(cookieToken) || !IsSameOrigin(request))
            return null;

        return cookieToken;
    }

    /// <summary>
    /// Whether the browser says the request comes from the API's own origin.
    /// Sec-Fetch-Site is sent by current browsers on every request; without it
    /// (older browsers) the Origin header must name this host, which browsers send
    /// on POST, PUT, DELETE and WebSocket requests, but not on a same-origin GET.
    /// </summary>
    public static bool IsSameOrigin(HttpRequest request)
    {
        var fetchSite = request.Headers["Sec-Fetch-Site"].ToString();

        if (!string.IsNullOrEmpty(fetchSite))
            return string.Equals(fetchSite, "same-origin", StringComparison.OrdinalIgnoreCase);

        var origin = request.Headers.Origin.ToString();

        return !string.IsNullOrEmpty(origin) &&
               Uri.TryCreate(origin, UriKind.Absolute, out var originUri) &&
               originUri.Scheme == Uri.UriSchemeHttps &&
               string.Equals(originUri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
    }
}
