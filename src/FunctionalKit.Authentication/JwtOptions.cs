namespace FunctionalKit.Authentication;

/// <summary>
/// JWT settings, read from the <c>FunctionalKit:Jwt</c> section, or from the common <c>Jwt</c> section
/// (<c>Jwt:Key</c>, <c>Jwt:Issuer</c>, <c>Jwt:Audience</c>, <c>Jwt:Authority</c>). Set either
/// <see cref="Authority"/> (tokens from an identity provider) or <see cref="SigningKey"/> (tokens the app signs itself).
/// The standard <c>Authentication:Schemes:Bearer</c> section, which <c>dotnet user-jwts</c> writes, works too.
/// </summary>
public sealed class JwtOptions
{
    /// <summary>Turn JWT authentication on when it is configured. Default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Fail at startup when no JWT settings are found. Default false.</summary>
    public bool Required { get; set; }

    /// <summary>
    /// Identity provider URL, for example <c>https://login.example.com/realms/shop</c>. Signing keys and the issuer
    /// are read from its <c>/.well-known/openid-configuration</c>.
    /// </summary>
    public string? Authority { get; set; }

    /// <summary>Expected <c>aud</c> claim. Required with <see cref="Authority"/>.</summary>
    public string? Audience { get; set; }

    /// <summary>Expected <c>iss</c> claim, and the issuer of tokens from <see cref="JwtTokenIssuer"/>.</summary>
    public string? Issuer { get; set; }

    /// <summary>
    /// Shared secret for HMAC-SHA256 tokens, at least 32 characters. Keep it out of source control:
    /// <c>dotnet user-secrets set FunctionalKit:Jwt:SigningKey "$(openssl rand -base64 48)"</c>.
    /// </summary>
    public string? SigningKey { get; set; }

    /// <summary>Require https for <see cref="Authority"/>. Default: true, except in Development.</summary>
    public bool? RequireHttpsMetadata { get; set; }

    /// <summary>
    /// Require a signed-in user on every endpoint unless it allows anonymous access. Default false: endpoints opt in
    /// with <c>.RequireAuthorization()</c>.
    /// </summary>
    public bool RequireAuthenticatedUser { get; set; }

    /// <summary>Lifetime of tokens created by <see cref="JwtTokenIssuer"/>. Default one hour.</summary>
    public TimeSpan TokenLifetime { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Tolerance for clock differences when checking expiry. Default 30 seconds.</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromSeconds(30);
}
