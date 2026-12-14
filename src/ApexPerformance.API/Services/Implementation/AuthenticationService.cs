using System.Linq.Expressions;
using ApexPerformance.API.Constants;
using ApexPerformance.API.Database;
using ApexPerformance.API.Database.Entities;
using ApexPerformance.API.Extensions;
using ApexPerformance.API.Services.Interfaces;
using FastEndpoints.Security;
using Microsoft.EntityFrameworkCore;

namespace ApexPerformance.API.Services.Implementation;

public class AuthenticationService : IAuthenticationService
{
    private readonly ApexPerformanceContext _context;
    private readonly IConfiguration _configuration;
    
    public AuthenticationService(ApexPerformanceContext context, IConfiguration configuration)
    {
        _context = context;
        _configuration = configuration;
    }
    
    public DateTime GetTokenExpiration(bool rememberMe) => DateTime.UtcNow.AddDays(rememberMe ? 30 : 1);

    public async Task<string> GenerateJwtToken(User user, Guid sessionId, DateTime expiresAt,
        IReadOnlyCollection<string>? roles = null)
    {
        List<string> tokenRoles;
        List<Guid> roleIds;

        if (roles is null)
        {
            tokenRoles = user.Roles.Select(r => r.Role.Name).ToList();
            roleIds = user.Roles.Select(r => r.RoleId).ToList();
        }
        else
        {
            tokenRoles = roles.ToList();
            roleIds = await _context.Roles.Where(x => tokenRoles.Contains(x.Name)).Select(x => x.Id)
                .ToListAsync();
        }

        var permissions = await GetUserPermissions(tokenRoles, roleIds);

        var jwtToken = JwtBearer.CreateToken(
            options: o =>
            {
                o.SigningKey = _configuration["JWTSecretKey"] ?? string.Empty;
                o.ExpireAt = expiresAt;
                o.User.Roles.AddRange(tokenRoles);
                o.User.Permissions.AddRange(permissions);
                o.User.Claims.Add(
                    ("name", user.UserName),
                    ("sub", user.Id.ToString()),
                    (UserSessionSettings.SessionIdClaim, sessionId.ToString()));
            });
        return jwtToken;
    }
    
    public string GenerateSetPasswordToken(User user, TimeSpan validFor)
        => PasswordLinkTokens.Create(user, _configuration["JWTSecretKey"] ?? string.Empty, validFor);

    private async Task<List<string>> GetUserPermissions(List<string> roles, List<Guid> roleIds)
    {
        var isSuperAdmin = roles.Contains(UserRoles.SuperAdmin);

        var admin = roles.Contains(UserRoles.Administrator);

        if (isSuperAdmin)
        {
            return await _context.Permissions.Select(x => x.Name)
                .ToListAsync();
        }

        if (admin)
        {
            Expression<Func<Permission, bool>> excludeCertainCategories = x =>
                x.Category != "Users" &&
                x.Category != "UserRoles" &&
                x.Category != "Administrators";
            
            return await _context.Permissions
                .Where(excludeCertainCategories)
                .Select(x => x.Name)
                .ToListAsync();
        }

        var rolesPermissions = await _context.RolePermissions
            .Where(rolePermission => roleIds.Contains(rolePermission.RoleId))
            .ToListAsync();

        var permissions = await _context.Permissions.Where(permission =>
                rolesPermissions.Select(rolePermission => rolePermission.PermissionId).Contains(permission.Id))
            .ToListAsync();

        return permissions.Select(permission => permission.Name).ToList();
    }
}