using System.Security.Claims;
using System.Text;
using AttendAI.Application.Auth;
using AttendAI.Application.Common;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace AttendAI.Api.Security;

public sealed class JwtSettings
{
    public string Key { get; init; } = "";
    public string Issuer { get; init; } = "AttendAI";
    public string Audience { get; init; } = "AttendAI";
    public int LifetimeMinutes { get; init; } = 60;

    public SymmetricSecurityKey GetSigningKey()
    {
        var bytes = Encoding.UTF8.GetBytes(Key);
        return bytes.Length >= 32
            ? new SymmetricSecurityKey(bytes)
            : throw new InvalidOperationException("Set Jwt:Key to a random value of at least 32 bytes. See the README.");
    }
}

internal static class JwtClaims
{
    public const string Organization = "org";
    public const string Department = "dept";
    public const string Role = "role";
}

internal sealed class JwtTokenIssuer(JwtSettings settings, TimeProvider clock) : ITokenIssuer
{
    public TokenResponse Issue(CurrentUser user)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now.AddMinutes(settings.LifetimeMinutes);
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Audience = settings.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(settings.GetSigningKey(), SecurityAlgorithms.HmacSha256),
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.EmployeeId.ToString()),
                new Claim(JwtClaims.Organization, user.OrganizationId.ToString()),
                new Claim(JwtClaims.Department, user.DepartmentId.ToString()),
                .. user.Roles.Select(role => new Claim(JwtClaims.Role, role))
            ])
        });
        return new TokenResponse(token, expires);
    }
}

internal static class JwtAuthenticationExtensions
{
    public static IServiceCollection AddJwtAuthentication(this IServiceCollection services, JwtSettings settings)
    {
        var signingKey = settings.GetSigningKey();
        services.AddSingleton(settings).AddSingleton<ITokenIssuer, JwtTokenIssuer>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<TimeProvider>((options, clock) =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = settings.Issuer,
                    ValidAudience = settings.Audience,
                    IssuerSigningKey = signingKey,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    RoleClaimType = JwtClaims.Role,
                    // Tokens are issued and checked against the same clock.
                    LifetimeValidator = (_, expires, _, _) => expires > clock.GetUtcNow().UtcDateTime
                };
            });

        // Every endpoint needs a signed-in user unless it opts out with [AllowAnonymous].
        services.AddAuthorizationBuilder().SetFallbackPolicy(
            new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        return services;
    }

    public static CurrentUser ToCurrentUser(this ClaimsPrincipal principal)
    {
        Guid Id(string claim) => Guid.Parse(principal.FindFirstValue(claim)!);
        return new CurrentUser(
            Id(JwtRegisteredClaimNames.Sub),
            Id(JwtClaims.Organization),
            Id(JwtClaims.Department),
            principal.FindAll(JwtClaims.Role).Select(c => c.Value).ToArray());
    }
}
