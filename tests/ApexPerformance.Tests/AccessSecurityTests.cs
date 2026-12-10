using System.Security.Claims;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Extensions;
using FastEndpoints;
using FastEndpoints.Security;
using Hangfire;
using Hangfire.Dashboard;
using Hangfire.Storage;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ApexPerformance.Tests;

/// <summary>
/// Jobs dashboard access, login session checks and password hashing.
/// </summary>
public class AccessSecurityTests
{
    // Fake key for tests only.
    private const string JwtKey = "test-jwt-signing-key-not-a-real-secret-0123456789";

    // Creating tokens reads FastEndpoints' settings through its service resolver.
    public AccessSecurityTests() => Factory.RegisterTestServices(s => s.AddHttpContextAccessor());

    private static IConfiguration Configuration(string jwtKey = JwtKey)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["JWTSecretKey"] = jwtKey })
            .Build();

    // Jobs dashboard (Hangfire) -----------------------------------------------------

    // The dashboard filter only needs the HTTP context; storage is never used here.
    private sealed class NoStorage : JobStorage
    {
        public override IMonitoringApi GetMonitoringApi() => throw new NotSupportedException();
        public override IStorageConnection GetConnection() => throw new NotSupportedException();
    }

    private static (bool Allowed, HttpContext Http) Authorize(Action<HttpContext> arrange,
        IConfiguration? configuration = null)
    {
        // Hangfire reads optional services (e.g. antiforgery) from the request; none are needed.
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        arrange(http);

        var context = new AspNetCoreDashboardContext(new NoStorage(), new DashboardOptions(), http);
        var allowed = new HangfireDashboardAuthPolicy(configuration ?? Configuration()).Authorize(context);

        return (allowed, http);
    }

    [Fact]
    public void Super_admin_opens_the_dashboard()
    {
        var (allowed, _) = Authorize(http =>
            http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("role", UserRoles.SuperAdmin)], "test")));

        Assert.True(allowed);
    }

    [Theory]
    [InlineData(UserRoles.Administrator)]
    [InlineData(UserRoles.Coach)]
    [InlineData(UserRoles.Client)]
    public void Other_roles_without_a_token_do_not(string role)
    {
        var (allowed, _) = Authorize(http =>
            http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("role", role)], "test")));

        Assert.False(allowed);
    }

    [Fact]
    public void Dashboard_token_in_the_link_opens_it_and_is_kept_in_a_secure_cookie()
    {
        var token = HangfireDashboardAuthPolicy.CreateToken(Configuration());

        var (allowed, http) = Authorize(x => x.Request.QueryString = new QueryString("?token=" + token));

        Assert.True(allowed);
        var cookie = http.Response.Headers.SetCookie.ToString();
        Assert.StartsWith("jobs_dashboard=", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dashboard_token_in_the_cookie_opens_it()
    {
        var token = HangfireDashboardAuthPolicy.CreateToken(Configuration());

        var (allowed, _) = Authorize(x => x.Request.Headers.Cookie = "jobs_dashboard=" + token);

        Assert.True(allowed);
    }

    [Fact]
    public void Normal_api_token_does_not_open_the_dashboard()
    {
        // Signed with the API key itself, as login and password links are.
        var apiToken = JwtBearer.CreateToken(o =>
        {
            o.SigningKey = JwtKey;
            o.ExpireAt = DateTime.UtcNow.AddMinutes(10);
            o.User.Claims.Add(("purpose", "jobs-dashboard"));
        });

        var (allowed, _) = Authorize(x => x.Request.QueryString = new QueryString("?token=" + apiToken));

        Assert.False(allowed);
    }

    [Fact]
    public void Dashboard_token_of_another_server_key_does_not_open_it()
    {
        var token = HangfireDashboardAuthPolicy.CreateToken(Configuration("another-test-key-0123456789-abcdefghij"));

        var (allowed, _) = Authorize(x => x.Request.QueryString = new QueryString("?token=" + token));

        Assert.False(allowed);
    }

    [Theory]
    [InlineData("?token=")]
    [InlineData("?token=not-a-token")]
    [InlineData("")]
    public void Missing_or_broken_token_does_not_open_it(string query)
    {
        var (allowed, http) = Authorize(x => x.Request.QueryString = new QueryString(query));

        Assert.False(allowed);
        Assert.Empty(http.Response.Headers.SetCookie.ToString());
    }

    // Login session check -----------------------------------------------------------

    private static Task<TokenValidatedContext> Validate(params Claim[] claims)
        => Validate(new DefaultHttpContext(), claims);

    private static async Task<TokenValidatedContext> Validate(HttpContext http, params Claim[] claims)
    {
        var context = new TokenValidatedContext(http,
            new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler)),
            new JwtBearerOptions())
        {
            Principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"))
        };

        await UserSessionTokenValidation.ValidateAsync(context);

        return context;
    }

    [Fact]
    public async Task Old_link_token_without_roles_works_only_on_set_password()
    {
        // Set password links sent before they had a purpose (see PasswordLinkTokenTests).
        var http = new DefaultHttpContext();
        http.Request.Method = "POST";
        http.Request.Path = "/api/users/reset-password";

        Assert.Null((await Validate(http, new Claim("sub", Guid.NewGuid().ToString()))).Result);
        Assert.NotNull((await Validate(new Claim("sub", Guid.NewGuid().ToString()))).Result?.Failure);
    }

    [Fact]
    public async Task Login_token_without_a_session_id_is_rejected()
    {
        var context = await Validate(new Claim("role", UserRoles.Client), new Claim("sub", Guid.NewGuid().ToString()));

        Assert.NotNull(context.Result?.Failure);
    }

    [Theory]
    [InlineData("not-a-guid", "8b0f3a4e-8f43-4a8e-9d6a-3f2b1c0d9e11")]
    [InlineData("8b0f3a4e-8f43-4a8e-9d6a-3f2b1c0d9e11", "not-a-guid")]
    public async Task Login_token_with_invalid_ids_is_rejected(string sessionId, string userId)
    {
        var context = await Validate(new Claim("role", UserRoles.Coach),
            new Claim(UserSessionSettings.SessionIdClaim, sessionId), new Claim("sub", userId));

        Assert.NotNull(context.Result?.Failure);
    }

    // Passwords ---------------------------------------------------------------------

    [Fact]
    public void Password_is_stored_as_a_hash_and_checked_against_it()
    {
        var user = User.Init("ana", "Lozinka-za-test-1", "ana@example.com");

        Assert.NotEqual("Lozinka-za-test-1", user.Password);
        Assert.False(User.IsLegacyHash(user.Password)); // PBKDF2, not the old SHA-512
        Assert.True(user.IsValidPassword("Lozinka-za-test-1"));
        Assert.False(user.IsValidPassword("lozinka-za-test-1"));
        Assert.False(user.IsValidPassword(""));
    }
}
