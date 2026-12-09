using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Extensions;
using ApexPerformance.API.Features.Fcm;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints;
using FastEndpoints.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace ApexPerformance.Tests;

/// <summary>
/// Emailed password links (new client/coach, registration, forgot password)
/// are not logins: they work only on api/users/reset-password, and only
/// until the password is set. Also: free push sending is super admin only.
/// </summary>
public class PasswordLinkTokenTests
{
    // Fake key for tests only.
    private const string JwtKey = "test-jwt-signing-key-not-a-real-secret-0123456789";
    private const string SetPasswordPath = "/api/users/reset-password";

    // Creating tokens reads FastEndpoints' settings through its service resolver.
    public PasswordLinkTokenTests() => Factory.RegisterTestServices(s => s.AddHttpContextAccessor());

    private sealed class Fixture
    {
        public required IServiceProvider Services { get; init; }
        public required User User { get; init; }

        public ApexPerformanceContext Db => Services.GetRequiredService<ApexPerformanceContext>();
    }

    private static Fixture CreateFixture()
    {
        var (currentUser, _) = RecordingProxy<ICurrentUserService>.Create();

        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["JWTSecretKey"] = JwtKey })
                .Build())
            .AddSingleton(currentUser)
            .AddDbContext<ApexPerformanceContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()),
                ServiceLifetime.Singleton)
            .BuildServiceProvider();

        var user = User.Init("ana", Guid.NewGuid().ToString("N"), "ana@example.com");
        var db = services.GetRequiredService<ApexPerformanceContext>();
        db.Users.Add(user);
        db.SaveChanges();

        return new Fixture { Services = services, User = user };
    }

    /// <summary>Reads the token the way the API does (signature, lifetime, raw claim names).</summary>
    private static ClaimsPrincipal Read(string token)
        => new JwtSecurityTokenHandler { MapInboundClaims = false }.ValidateToken(token,
            new TokenValidationParameters
            {
                ValidateIssuer = false,
                ValidateAudience = false,
                ValidateLifetime = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtKey)),
                ClockSkew = TimeSpan.Zero
            }, out _);

    private static async Task<TokenValidatedContext> Validate(Fixture fixture, string token, string path,
        string method = "POST")
    {
        var http = new DefaultHttpContext { RequestServices = fixture.Services };
        http.Request.Method = method;
        http.Request.Path = path;

        var context = new TokenValidatedContext(http,
            new AuthenticationScheme(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler)),
            new JwtBearerOptions())
        {
            Principal = Read(token)
        };

        await UserSessionTokenValidation.ValidateAsync(context);

        return context;
    }

    private static string LinkToken(User user, TimeSpan? validFor = null)
        => PasswordLinkTokens.Create(user, JwtKey, validFor ?? TimeSpan.FromHours(72));

    /// <summary>Link token as sent before this change: name and sub only.</summary>
    private static string LegacyLinkToken(User user)
        => JwtBearer.CreateToken(o =>
        {
            o.SigningKey = JwtKey;
            o.ExpireAt = DateTime.UtcNow.AddHours(72);
            o.User.Claims.Add(("name", user.UserName), ("sub", user.Id.ToString()));
        });

    private static bool Rejected(TokenValidatedContext context) => context.Result?.Failure is not null;

    // Issued tokens --------------------------------------------------------------------

    [Fact]
    public void Link_token_has_a_purpose_and_a_password_stamp_but_no_roles()
    {
        var user = User.Init("ana", "Lozinka-1", "ana@example.com");

        var principal = Read(LinkToken(user));

        Assert.Equal(PasswordLinkTokens.Purpose, principal.FindFirst(PasswordLinkTokens.PurposeClaim)?.Value);
        Assert.Equal(user.Id.ToString(), principal.FindFirst("sub")?.Value);
        Assert.False(principal.HasClaim(x => x.Type == "role"));
        Assert.False(principal.HasClaim(x => x.Type == "permissions"));

        var stamp = principal.FindFirst(PasswordLinkTokens.PasswordStampClaim)?.Value;
        Assert.False(string.IsNullOrEmpty(stamp));
        Assert.DoesNotContain(stamp!, user.Password, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Password_stamp_changes_with_the_password_and_the_server_key()
    {
        var first = User.HashPassword("Lozinka-1");
        var second = User.HashPassword("Lozinka-2");

        Assert.Equal(PasswordLinkTokens.PasswordStamp(first, JwtKey), PasswordLinkTokens.PasswordStamp(first, JwtKey));
        Assert.NotEqual(PasswordLinkTokens.PasswordStamp(first, JwtKey), PasswordLinkTokens.PasswordStamp(second, JwtKey));
        Assert.NotEqual(PasswordLinkTokens.PasswordStamp(first, JwtKey),
            PasswordLinkTokens.PasswordStamp(first, "another-test-key-0123456789-abcdefghij"));
    }

    // Where a link token works -----------------------------------------------------------

    [Theory]
    [InlineData(SetPasswordPath)]
    [InlineData("/api/users/reset-password/")]
    [InlineData("/API/Users/Reset-Password")]
    public async Task Link_token_sets_the_password(string path)
    {
        var fixture = CreateFixture();

        var context = await Validate(fixture, LinkToken(fixture.User), path);

        Assert.False(Rejected(context));
    }

    [Theory]
    [InlineData("POST", "/api/notifications/send")]
    [InlineData("GET", "/api/profile")]
    [InlineData("GET", "/api/notifications")]
    [InlineData("POST", "/api/authentication/change-username")]
    [InlineData("GET", "/api/authentication/mail-confirmation")]
    [InlineData("GET", SetPasswordPath)]
    [InlineData("POST", "/api/users/reset-password/extra")]
    public async Task Link_token_is_not_a_login_anywhere_else(string method, string path)
    {
        var fixture = CreateFixture();

        var context = await Validate(fixture, LinkToken(fixture.User), path, method);

        Assert.True(Rejected(context));
    }

    [Fact]
    public async Task Link_stops_working_once_the_password_is_set()
    {
        var fixture = CreateFixture();
        var token = LinkToken(fixture.User);

        Assert.False(Rejected(await Validate(fixture, token, SetPasswordPath)));

        // What api/users/reset-password does.
        fixture.User.Password = User.HashPassword("Nova-lozinka-1");
        fixture.Db.SaveChanges();

        Assert.True(Rejected(await Validate(fixture, token, SetPasswordPath)));

        // A new link (e.g. forgot password again) works.
        Assert.False(Rejected(await Validate(fixture, LinkToken(fixture.User), SetPasswordPath)));
    }

    [Fact]
    public async Task Link_token_of_a_deleted_user_is_rejected()
    {
        var fixture = CreateFixture();
        var token = LinkToken(fixture.User);

        fixture.Db.Users.Remove(fixture.User);
        fixture.Db.SaveChanges();

        Assert.True(Rejected(await Validate(fixture, token, SetPasswordPath)));
    }

    [Fact]
    public async Task Link_token_without_a_stamp_or_with_a_forged_one_is_rejected()
    {
        var fixture = CreateFixture();

        var noStamp = JwtBearer.CreateToken(o =>
        {
            o.SigningKey = JwtKey;
            o.ExpireAt = DateTime.UtcNow.AddHours(1);
            o.User.Claims.Add(("sub", fixture.User.Id.ToString()),
                (PasswordLinkTokens.PurposeClaim, PasswordLinkTokens.Purpose));
        });
        var forged = JwtBearer.CreateToken(o =>
        {
            o.SigningKey = JwtKey;
            o.ExpireAt = DateTime.UtcNow.AddHours(1);
            o.User.Claims.Add(("sub", fixture.User.Id.ToString()),
                (PasswordLinkTokens.PurposeClaim, PasswordLinkTokens.Purpose),
                (PasswordLinkTokens.PasswordStampClaim, "00000000000000000000000000000000"));
        });

        Assert.True(Rejected(await Validate(fixture, noStamp, SetPasswordPath)));
        Assert.True(Rejected(await Validate(fixture, forged, SetPasswordPath)));
    }

    [Fact]
    public async Task Token_with_another_purpose_is_not_accepted_anywhere()
    {
        var fixture = CreateFixture();

        var token = JwtBearer.CreateToken(o =>
        {
            o.SigningKey = JwtKey;
            o.ExpireAt = DateTime.UtcNow.AddHours(1);
            o.User.Claims.Add(("sub", fixture.User.Id.ToString()), (PasswordLinkTokens.PurposeClaim, "jobs-dashboard"));
        });

        Assert.True(Rejected(await Validate(fixture, token, SetPasswordPath)));
        Assert.True(Rejected(await Validate(fixture, token, "/api/profile", "GET")));
    }

    [Fact]
    public async Task Purpose_wins_over_roles()
    {
        var fixture = CreateFixture();

        // A token can't be both: a purpose claim makes it a link token even with a role.
        var token = JwtBearer.CreateToken(o =>
        {
            o.SigningKey = JwtKey;
            o.ExpireAt = DateTime.UtcNow.AddHours(1);
            o.User.Roles.Add(UserRoles.SuperAdmin);
            o.User.Claims.Add(("sub", fixture.User.Id.ToString()),
                (PasswordLinkTokens.PurposeClaim, PasswordLinkTokens.Purpose));
        });

        Assert.True(Rejected(await Validate(fixture, token, "/api/notifications/send")));
    }

    // Links sent before the deploy ---------------------------------------------------------

    [Fact]
    public async Task Old_link_token_still_sets_the_password()
    {
        var fixture = CreateFixture();

        Assert.False(Rejected(await Validate(fixture, LegacyLinkToken(fixture.User), SetPasswordPath)));
    }

    [Theory]
    [InlineData("POST", "/api/notifications/send")]
    [InlineData("GET", "/api/profile")]
    [InlineData("GET", "/api/authentication/mail-confirmation")]
    [InlineData("GET", SetPasswordPath)]
    public async Task Old_link_token_is_not_a_login(string method, string path)
    {
        var fixture = CreateFixture();

        Assert.True(Rejected(await Validate(fixture, LegacyLinkToken(fixture.User), path, method)));
    }

    // Normal logins are unchanged -------------------------------------------------------------

    [Fact]
    public async Task Login_token_still_goes_through_the_session_check_on_any_endpoint()
    {
        var fixture = CreateFixture();
        var sessionId = Guid.NewGuid();

        fixture.Db.UserSessions.Add(new UserSession
        {
            Id = sessionId,
            UserId = fixture.User.Id,
            ExpiresAt = DateTimeOffset.UtcNow.AddDays(1)
        });
        fixture.Db.SaveChanges();

        var token = JwtBearer.CreateToken(o =>
        {
            o.SigningKey = JwtKey;
            o.ExpireAt = DateTime.UtcNow.AddDays(1);
            o.User.Roles.Add(UserRoles.Client);
            o.User.Claims.Add(("name", "ana"), ("sub", fixture.User.Id.ToString()),
                (UserSessionSettings.SessionIdClaim, sessionId.ToString()));
        });

        Assert.False(Rejected(await Validate(fixture, token, "/api/profile", "GET")));
        Assert.False(Rejected(await Validate(fixture, token, SetPasswordPath)));

        fixture.Db.UserSessions.Single().RevokedAt = DateTimeOffset.UtcNow;
        fixture.Db.SaveChanges();

        Assert.True(Rejected(await Validate(fixture, token, "/api/profile", "GET")));
    }

    // Free push sending -----------------------------------------------------------------------

    [Fact]
    public void Free_push_sending_is_super_admin_only()
    {
        var (notifications, _) = RecordingProxy<INotificationService>.Create();
        // Factory.Create runs Configure().
        var endpoint = Factory.Create<SendNotificationEndpoint>(notifications, CreateFixture().Db);

        Assert.Equal([UserRoles.SuperAdmin], endpoint.Definition.AllowedRoles);
        Assert.False(endpoint.Definition.AnonymousVerbs?.Length > 0);
    }
}
