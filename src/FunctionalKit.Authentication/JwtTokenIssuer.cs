using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace FunctionalKit.Authentication;

/// <summary>
/// Creates tokens signed with <see cref="JwtOptions.SigningKey"/>, which the application then accepts.
/// Registered only when a signing key is configured; inject it into a login endpoint.
/// </summary>
public sealed class JwtTokenIssuer
{
    private readonly JwtOptions _options;
    private readonly SigningCredentials _credentials;
    private readonly JsonWebTokenHandler _handler = new();

    public JwtTokenIssuer(JwtOptions options)
    {
        if (string.IsNullOrEmpty(options.SigningKey))
            throw new InvalidOperationException("JwtTokenIssuer needs FunctionalKit:Jwt:SigningKey.");
        _options = options;
        _credentials = new SigningCredentials(SecurityKey(options.SigningKey), SecurityAlgorithms.HmacSha256);
    }

    internal static SymmetricSecurityKey SecurityKey(string signingKey) => new(Encoding.UTF8.GetBytes(signingKey));

    /// <summary>
    /// A token for <paramref name="subject"/> (the <c>sub</c> claim), with optional roles and extra claims.
    /// </summary>
    public string CreateToken(string subject, IEnumerable<string>? roles = null, IEnumerable<Claim>? claims = null,
        TimeSpan? lifetime = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);

        var identity = new ClaimsIdentity();
        identity.AddClaim(new Claim(JwtRegisteredClaimNames.Sub, subject));
        identity.AddClaim(new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")));
        foreach (var role in roles ?? [])
            identity.AddClaim(new Claim("role", role));
        if (claims is not null)
            identity.AddClaims(claims);

        var now = DateTime.UtcNow;
        return _handler.CreateToken(new SecurityTokenDescriptor
        {
            Subject = identity,
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + (lifetime ?? _options.TokenLifetime),
            SigningCredentials = _credentials
        });
    }
}
