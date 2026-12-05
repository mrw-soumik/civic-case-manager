using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using CaseManager.Api.Domain;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CaseManager.Api.Auth;

public sealed record DirectoryUser(string UserName, string DisplayName, string Role, string? Department);

/// <summary>
/// Demo staff and residents. In production this is the identity provider (Microsoft Entra ID),
/// which supplies the same claims: user name, role and department.
/// </summary>
public sealed class UserDirectory
{
    public static readonly IReadOnlyList<DirectoryUser> Users =
    [
        new("resident.alex", "Alex Morgan", Roles.Resident, null),
        new("resident.casey", "Casey Brown", Roles.Resident, null),
        new("agent.priya", "Priya Nair", Roles.Agent, "Public Works"),
        new("agent.sam", "Sam O'Brien", Roles.Agent, "Waste Management"),
        new("agent.lee", "Lee Walsh", Roles.Agent, "Bylaw Enforcement"),
        new("agent.morgan", "Morgan Reid", Roles.Agent, "Water and Wastewater"),
        new("supervisor.jordan", "Jordan Taylor", Roles.Supervisor, null),
    ];

    public DirectoryUser? Find(string userName) =>
        Users.FirstOrDefault(u => string.Equals(u.UserName, userName, StringComparison.OrdinalIgnoreCase));
}

public sealed class JwtOptions
{
    public string Issuer { get; set; } = "civic-case-manager";
    public string Audience { get; set; } = "civic-case-manager";
    public string SigningKey { get; set; } = "";
    public int LifetimeMinutes { get; set; } = 480;

    public SymmetricSecurityKey Key() => new(Encoding.UTF8.GetBytes(SigningKey));
}

public sealed class DemoLoginOptions
{
    public bool Enabled { get; set; }
    public string Password { get; set; } = "";

    public bool PasswordMatches(string candidate) =>
        Password.Length > 0 && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(candidate), Encoding.UTF8.GetBytes(Password));
}

public sealed class TokenService(IOptions<JwtOptions> options, TimeProvider clock)
{
    private readonly JsonWebTokenHandler _handler = new();

    public (string Token, DateTime ExpiresAt) Issue(DirectoryUser user)
    {
        var o = options.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now.AddMinutes(o.LifetimeMinutes);
        var claims = new Dictionary<string, object>
        {
            ["sub"] = user.UserName,
            ["name"] = user.DisplayName,
            ["role"] = user.Role,
        };
        if (user.Department is not null) claims["department"] = user.Department;
        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            Claims = claims,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(o.Key(), SecurityAlgorithms.HmacSha256),
        });
        return (token, expires);
    }
}

public static class ClaimsExtensions
{
    public static Actor ToActor(this ClaimsPrincipal user) => new(
        user.FindFirstValue("sub") ?? throw new InvalidOperationException("Token has no subject"),
        user.FindFirstValue("role") ?? "",
        user.FindFirstValue("department"));
}
