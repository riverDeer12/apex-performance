using System.Security.Claims;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Extensions;
using ApexPerformance.API.Features.Authentication;
using ApexPerformance.API.Hubs;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using FastEndpoints.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ApexPerformance.Tests;

/// <summary>
/// The web app's login in an HttpOnly cookie (see SessionCookie), run through the same JWT
/// handler setup as Program.cs, with the session check against an in-memory database.
/// </summary>
public class SessionCookieTests
{
    // Fake key for tests only.
    private const string JwtKey = "test-jwt-signing-key-not-a-real-secret-0123456789";

    private const string Host = "apex-performance.fit";

    private readonly ServiceProvider _services;
    private readonly string _database = Guid.NewGuid().ToString();

    public SessionCookieTests()
    {
        // Creating tokens and endpoints reads FastEndpoints' services through its resolver.
        Factory.RegisterTestServices(s => s.AddHttpContextAccessor());

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["JWTSecretKey"] = JwtKey })
            .Build());
        services.AddSingleton(RecordingProxy<ICurrentUserService>.Create().Fake);
        services.AddDbContext<ApexPerformanceContext>(o => o.UseInMemoryDatabase(_database));

        // As in Program.cs.
        services
            .AddAuthenticationJwtBearer(s => s.SigningKey = JwtKey,
                o => o.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context => SessionCookie.OnMessageReceived(context, ChatHub.Path),
                    OnTokenValidated = UserSessionTokenValidation.ValidateAsync
                });

        _services = services.BuildServiceProvider();
    }

    private (Guid UserId, string Token) Login(bool revoked = false)
    {
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();

        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApexPerformanceContext>();
            db.UserSessions.Add(new UserSession
            {
                Id = sessionId,
                UserId = userId,
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
                RevokedAt = revoked ? DateTimeOffset.UtcNow.AddMinutes(-1) : null
            });
            // Without the audit of SaveChangesAsync, which needs a logged-in user.
            db.SaveChanges();
        }

        // Claims as AuthenticationService.GenerateJwtToken makes them.
        var token = JwtBearer.CreateToken(o =>
        {
            o.SigningKey = JwtKey;
            o.ExpireAt = DateTime.UtcNow.AddDays(1);
            o.User.Roles.Add(UserRoles.Client);
            o.User.Claims.Add(("sub", userId.ToString()),
                (UserSessionSettings.SessionIdClaim, sessionId.ToString()));
        });

        return (userId, token);
    }

    private HttpContext Request(string method = "GET", string path = "/api/clients/current-client",
        string? cookie = null, string? header = null, string? fetchSite = "same-origin", string? origin = null,
        string? query = null)
    {
        var http = new DefaultHttpContext { RequestServices = _services.CreateScope().ServiceProvider };
        http.Request.Method = method;
        http.Request.Scheme = "https";
        http.Request.Host = new HostString(Host);
        http.Request.Path = path;

        if (query is not null)
            http.Request.QueryString = new QueryString(query);
        if (cookie is not null)
            http.Request.Headers.Cookie = SessionCookie.Name + "=" + cookie;
        if (header is not null)
            http.Request.Headers.Authorization = "Bearer " + header;
        if (fetchSite is not null)
            http.Request.Headers["Sec-Fetch-Site"] = fetchSite;
        if (origin is not null)
            http.Request.Headers.Origin = origin;

        return http;
    }

    private static async Task<AuthenticateResult> Authenticate(HttpContext http)
        => await http.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);

    private static string? Sub(AuthenticateResult result) => result.Principal?.FindFirst("sub")?.Value;

    [Fact]
    public void Login_sets_an_http_only_secure_strict_host_cookie_until_the_token_expires()
    {
        var http = new DefaultHttpContext();
        var expiresAt = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);

        SessionCookie.Append(http.Response, "the.login.token", expiresAt);

        var cookie = http.Response.Headers.SetCookie.ToString();
        Assert.StartsWith("__Host-apex_session=the.login.token;", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("expires=Sat, 12 Dec 2026 10:00:00 GMT", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Request_with_only_the_cookie_is_logged_in()
    {
        var (userId, token) = Login();

        var result = await Authenticate(Request(cookie: token));

        Assert.True(result.Succeeded);
        Assert.Equal(userId.ToString(), Sub(result));
    }

    [Fact]
    public async Task Cookie_of_an_ended_session_is_not_a_login()
    {
        var (_, token) = Login(revoked: true);

        var result = await Authenticate(Request(cookie: token));

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
    }

    [Fact]
    public async Task Session_of_a_deleted_user_is_not_a_login()
    {
        var (userId, token) = Login();

        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApexPerformanceContext>();
            var user = User.Init("deleted", "test-password", "deleted@example.com");
            user.Id = userId;
            db.Users.Add(user);
            db.SaveChanges();

            Assert.True((await Authenticate(Request(header: token))).Succeeded);

            user.Delete();
            db.SaveChanges();
        }

        Assert.False((await Authenticate(Request(header: token))).Succeeded);
        Assert.False((await Authenticate(Request(cookie: token))).Succeeded);
    }

    [Theory]
    // Another subdomain is the same site for SameSite, but not the same origin.
    [InlineData("same-site", null)]
    [InlineData("cross-site", null)]
    [InlineData("none", null)]
    // Browsers without Sec-Fetch-Site: the Origin must be this host.
    [InlineData(null, "https://test.apex-performance.fit")]
    [InlineData(null, "http://apex-performance.fit")]
    [InlineData(null, null)]
    public async Task Cookie_is_not_used_on_requests_from_another_origin(string? fetchSite, string? origin)
    {
        var (_, token) = Login();

        var result = await Authenticate(Request("POST", cookie: token, fetchSite: fetchSite, origin: origin));

        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Cookie_is_used_when_an_older_browser_sends_this_origin()
    {
        var (userId, token) = Login();

        var result = await Authenticate(Request("POST", cookie: token, fetchSite: null, origin: "https://" + Host));

        Assert.Equal(userId.ToString(), Sub(result));
    }

    [Fact]
    public async Task Authorization_header_wins_over_the_cookie()
    {
        var (headerUser, headerToken) = Login();
        var (_, cookieToken) = Login();

        var result = await Authenticate(Request(cookie: cookieToken, header: headerToken));
        Assert.Equal(headerUser.ToString(), Sub(result));

        // An ended session in the header is not replaced by a valid cookie.
        var (_, revokedToken) = Login(revoked: true);
        Assert.False((await Authenticate(Request(cookie: cookieToken, header: revokedToken))).Succeeded);
    }

    [Fact]
    public async Task Password_link_token_in_the_cookie_is_not_a_login()
    {
        var user = User.Init("ana", "Lozinka-za-test-1", "ana@example.com");
        var linkToken = PasswordLinkTokens.Create(user, JwtKey, TimeSpan.FromMinutes(10));

        var result = await Authenticate(Request(cookie: linkToken));

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Failure);
    }

    [Fact]
    public async Task Chat_hub_takes_access_token_first_then_the_cookie()
    {
        var (queryUser, queryToken) = Login();
        var (cookieUser, cookieToken) = Login();

        var withQuery = await Authenticate(Request(path: ChatHub.Path, cookie: cookieToken,
            query: "?access_token=" + queryToken));
        Assert.Equal(queryUser.ToString(), Sub(withQuery));

        var cookieOnly = await Authenticate(Request(path: ChatHub.Path, cookie: cookieToken));
        Assert.Equal(cookieUser.ToString(), Sub(cookieOnly));

        // access_token is the hub's only: elsewhere it is ignored.
        Assert.False((await Authenticate(Request(query: "?access_token=" + queryToken))).Succeeded);
    }

    [Fact]
    public async Task Logout_deletes_the_cookie_also_when_its_session_has_ended()
    {
        var (_, token) = Login(revoked: true);
        var request = Request("POST", "/api/authentication/logout", cookie: token);
        var db = request.RequestServices.GetRequiredService<ApexPerformanceContext>();

        var endpoint = Factory.Create<LogoutEndpoint>(ctx =>
        {
            ctx.RequestServices = request.RequestServices;
            ctx.Request.Method = request.Request.Method;
            ctx.Request.Scheme = request.Request.Scheme;
            ctx.Request.Host = request.Request.Host;
            ctx.Request.Path = request.Request.Path;
            foreach (var header in request.Request.Headers)
                ctx.Request.Headers[header.Key] = header.Value;
        }, db);
        var http = endpoint.HttpContext;

        await endpoint.HandleAsync(CancellationToken.None);

        var cookie = http.Response.Headers.SetCookie.ToString();
        Assert.StartsWith("__Host-apex_session=;", cookie);
        Assert.Contains("expires=Thu, 01 Jan 1970", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(StatusCodes.Status204NoContent, http.Response.StatusCode);
    }

    [Fact]
    public void Logout_is_open_without_a_valid_login_so_it_can_delete_the_cookie()
    {
        var endpoint = Factory.Create<LogoutEndpoint>((ApexPerformanceContext)null!);

        Assert.Contains(Http.POST.ToString(), endpoint.Definition.AnonymousVerbs ?? []);
    }
}
