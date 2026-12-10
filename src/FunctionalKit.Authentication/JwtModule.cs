using System.Text;
using FunctionalKit.Authentication;
using FunctionalKit.Hosting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

[assembly: FunctionalKitModule(typeof(JwtModule))]
[assembly: FunctionalKit.Configuration.FunctionalKitSettingsSection("Jwt", typeof(JwtOptions))]

namespace FunctionalKit.Authentication;

/// <summary>
/// Turns on JWT bearer authentication and authorization when an authority or a signing key is configured.
/// </summary>
public sealed class JwtModule : IFunctionalKitModule
{
    private const string Section = "FunctionalKit:Jwt";
    private const string StandardSection = "Authentication:Schemes:Bearer";

    public string Name => "jwt";

    public string? SectionName => "Jwt";

    public Type? OptionsType => typeof(JwtOptions);

    public IEnumerable<string> Validate(FunctionalKitModuleContext context)
    {
        var options = Resolve(context);
        if (!options.Enabled)
        {
            if (options.Required)
                yield return $"{Section}:Required is true, but {Section}:Enabled is false, so JWT authentication is never used.\n" +
                             "Fix: remove one of the two settings.";
            yield break;
        }

        var standard = context.Configuration.GetSection(StandardSection).Exists();
        if (options.Authority is null && options.SigningKey is null)
        {
            if (options.Required && !standard)
                yield return $"JWT authentication is required ({Section}:Required = true) but neither an authority nor a signing key is set.\n" +
                             "Fix: for tokens from an identity provider (Keycloak, Auth0, Entra ID, ...) set the authority and audience:\n" +
                             $"  \"FunctionalKit\": {{ \"Jwt\": {{ \"Authority\": \"https://login.example.com/realms/shop\", \"Audience\": \"shop-api\" }} }}\n" +
                             "For tokens the app signs itself, set a signing key of 32 characters or more, kept out of source control:\n" +
                             $"  dotnet user-secrets set {Section}:SigningKey \"$(openssl rand -base64 48)\"\n" +
                             "For local testing only, `dotnet user-jwts create` sets everything up.";
            yield break;
        }

        if (options.SigningKey is { } key && Encoding.UTF8.GetByteCount(key) < 32)
            yield return $"The JWT signing key is {Encoding.UTF8.GetByteCount(key)} bytes long; HMAC-SHA256 needs at least 32.\n" +
                         $"Fix: use a longer random key, kept out of source control:\n" +
                         $"  dotnet user-secrets set {Section}:SigningKey \"$(openssl rand -base64 48)\"\n" +
                         $"or as an environment variable: FunctionalKit__Jwt__SigningKey=<at least 32 characters>";

        if (options.Authority is { } authority)
        {
            if (!Uri.TryCreate(authority, UriKind.Absolute, out var uri) || (uri.Scheme != "https" && uri.Scheme != "http"))
                yield return $"{Section}:Authority = \"{authority}\" is not a URL.\n" +
                             "Fix: use the identity provider's issuer URL, for example https://login.example.com/realms/shop " +
                             "(Keycloak) or https://your-tenant.auth0.com/.\n" +
                             FunctionalKitConfigurationMessages.SettingFix($"{Section}:Authority", "https://login.example.com/realms/shop");
            else if (uri.Scheme == "http" && RequireHttps(options, context))
                yield return $"{Section}:Authority = \"{authority}\" uses http, which is only allowed in Development.\n" +
                             $"Fix: use https, or set {Section}:RequireHttpsMetadata=false if the network is trusted.";

            if (string.IsNullOrWhiteSpace(options.Audience))
                yield return $"{Section}:Authority is set but {Section}:Audience is not, so every token would be rejected.\n" +
                             "Fix: set the audience your identity provider puts in the tokens' aud claim (often the API's client id).\n" +
                             FunctionalKitConfigurationMessages.SettingFix($"{Section}:Audience", "shop-api");
        }
    }

    public string? Register(FunctionalKitModuleContext context)
    {
        var options = Resolve(context);
        if (!options.Enabled)
            return null;

        var standard = context.Configuration.GetSection(StandardSection).Exists();
        if (options.Authority is null && options.SigningKey is null && !standard)
            return null;

        var services = context.Services;
        services.TryAddSingleton(options);
        var authentication = services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme);
        string description;

        if (options.Authority is null && options.SigningKey is null)
        {
            // Authentication:Schemes:Bearer (dotnet user-jwts): JwtBearer reads it on its own.
            authentication.AddJwtBearer();
            description = $"bearer from {StandardSection}";
        }
        else
        {
            var requireHttps = RequireHttps(options, context);
            authentication.AddJwtBearer(jwt =>
            {
                jwt.Authority = options.Authority;
                jwt.Audience = options.Audience;
                jwt.RequireHttpsMetadata = requireHttps;
                jwt.TokenValidationParameters.ClockSkew = options.ClockSkew;
                jwt.TokenValidationParameters.ValidAudience = options.Audience;
                jwt.TokenValidationParameters.ValidateAudience = options.Audience is not null;
                if (options.Issuer is not null)
                    jwt.TokenValidationParameters.ValidIssuer = options.Issuer;
                else if (options.Authority is null)
                    jwt.TokenValidationParameters.ValidateIssuer = false;
                if (options.SigningKey is not null)
                    jwt.TokenValidationParameters.IssuerSigningKey = JwtTokenIssuer.SecurityKey(options.SigningKey);
                // Keep claim names as they are in the token (sub, role, name) instead of long WS-* URIs.
                jwt.MapInboundClaims = false;
                jwt.TokenValidationParameters.NameClaimType = "name";
                jwt.TokenValidationParameters.RoleClaimType = "role";
            });
            if (options.SigningKey is not null)
                services.TryAddSingleton<JwtTokenIssuer>();
            description = options.Authority is not null ? $"authority {options.Authority}" : "signing key";
        }

        var authorization = services.AddAuthorizationBuilder();
        if (options.RequireAuthenticatedUser)
            authorization.SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        if (context.IsProduction && options.SigningKey is not null && (options.Issuer is null || options.Audience is null))
            context.AddWarning($"JWT tokens are checked with a signing key but without {(options.Issuer is null ? "an issuer" : "an audience")}, " +
                               $"so a token signed with the same key for another app is accepted. Set {Section}:Issuer and {Section}:Audience.");

        context.AddMeters("Microsoft.AspNetCore.Authentication", "Microsoft.AspNetCore.Authorization");
        return description + (options.RequireAuthenticatedUser ? ", every endpoint requires a user" : "");
    }

    /// <summary>FunctionalKit:Jwt, with gaps filled from the common Jwt section (Jwt:Key, Jwt:Issuer, ...).</summary>
    private static JwtOptions Resolve(FunctionalKitModuleContext context)
    {
        var options = context.GetOptions<JwtOptions>();
        var common = context.Configuration.GetSection("Jwt");
        options.Authority = Empty(options.Authority) ?? Empty(common["Authority"]);
        options.Audience = Empty(options.Audience) ?? Empty(common["Audience"]);
        options.Issuer = Empty(options.Issuer) ?? Empty(common["Issuer"]);
        options.SigningKey = Empty(options.SigningKey) ?? Empty(common["SigningKey"]) ?? Empty(common["Key"]) ?? Empty(common["Secret"]);
        return options;
    }

    private static bool RequireHttps(JwtOptions options, FunctionalKitModuleContext context) =>
        options.RequireHttpsMetadata ?? !string.Equals(context.EnvironmentName, "Development", StringComparison.OrdinalIgnoreCase);

    private static string? Empty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>
/// <c>builder.AddFunctionalKit(o =&gt; o.Jwt(j =&gt; j.RequireAuthenticatedUser = true))</c>
/// </summary>
public static class JwtHostingOptionsExtensions
{
    /// <summary>Changes the JWT settings in code, after the <c>FunctionalKit:Jwt</c> section is read.</summary>
    public static FunctionalKitHostingOptions Jwt(this FunctionalKitHostingOptions options, Action<JwtOptions> configure)
    {
        configure(options.Module<JwtOptions>());
        return options;
    }
}
