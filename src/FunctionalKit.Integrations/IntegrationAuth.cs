using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;

namespace FunctionalKit.Integrations;

/// <summary>Adds the configured headers and credentials to every request of an HTTP integration.</summary>
internal sealed class IntegrationAuthHandler(IntegrationRuntime runtime, IHttpClientFactory clients) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var options = runtime.Options;
        foreach (var (name, value) in options.Headers)
        {
            if (!request.Headers.Contains(name))
                request.Headers.TryAddWithoutValidation(name, value);
        }

        var auth = options.Auth;
        switch (auth.Type)
        {
            case IntegrationAuthType.ApiKey when auth.In == ApiKeyLocation.Query:
                request.RequestUri = AddQuery(request.RequestUri!, auth.Name ?? "api_key", auth.Value ?? "");
                break;
            case IntegrationAuthType.ApiKey:
                var header = auth.Name ?? "X-Api-Key";
                if (!request.Headers.Contains(header))
                    request.Headers.TryAddWithoutValidation(header, auth.Value);
                break;
            case IntegrationAuthType.Bearer:
                request.Headers.Authorization ??= new AuthenticationHeaderValue("Bearer", auth.Token);
                break;
            case IntegrationAuthType.Basic:
                request.Headers.Authorization ??= new AuthenticationHeaderValue("Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes($"{auth.Username}:{auth.Password}")));
                break;
            case IntegrationAuthType.OAuth2 when request.Headers.Authorization is null:
                var token = await runtime.TokenCache.GetAsync(runtime, clients, cancellationToken).ConfigureAwait(false);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                    runtime.TokenCache.Invalidate(token);
                return response;
        }

        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static Uri AddQuery(Uri uri, string name, string value)
    {
        var builder = new UriBuilder(uri);
        var pair = $"{Uri.EscapeDataString(name)}={Uri.EscapeDataString(value)}";
        builder.Query = string.IsNullOrEmpty(builder.Query) || builder.Query == "?" ? pair : builder.Query.TrimStart('?') + "&" + pair;
        return builder.Uri;
    }
}

/// <summary>OAuth2 client-credentials tokens for one integration, cached until shortly before they expire.</summary>
internal sealed class OAuth2TokenCache
{
    private static readonly TimeSpan Skew = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private string? _token;
    private DateTimeOffset _expires;

    public async ValueTask<string> GetAsync(IntegrationRuntime runtime, IHttpClientFactory clients, CancellationToken cancellationToken)
    {
        if (_token is { } cached && DateTimeOffset.UtcNow < _expires)
            return cached;

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_token is { } again && DateTimeOffset.UtcNow < _expires)
                return again;
            var (token, lifetime) = await RequestAsync(runtime, clients, cancellationToken).ConfigureAwait(false);
            _token = token;
            _expires = DateTimeOffset.UtcNow + (lifetime > Skew * 2 ? lifetime - Skew : lifetime / 2);
            return token;
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Invalidate(string token)
    {
        if (_token == token)
            _expires = DateTimeOffset.MinValue;
    }

    private static async Task<(string Token, TimeSpan Lifetime)> RequestAsync(IntegrationRuntime runtime,
        IHttpClientFactory clients, CancellationToken cancellationToken)
    {
        var auth = runtime.Options.Auth;
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = auth.ClientId ?? "",
            ["client_secret"] = auth.ClientSecret ?? ""
        };
        if (!string.IsNullOrWhiteSpace(auth.Scope))
            form["scope"] = auth.Scope;

        var client = clients.CreateClient(IntegrationNames.TokenClientFor(runtime.Name));
        using var request = new HttpRequestMessage(HttpMethod.Post, IntegrationHttp.RelativeUri(auth.TokenUrl ?? ""))
        {
            Content = new FormUrlEncodedContent(form)
        };
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            throw new IntegrationAuthException(
                $"OAuth2 token request to {auth.TokenUrl} failed with HTTP {status}: {IntegrationError.Truncate(body, 300)}",
                isTransient: status >= 500 || status == 429);
        }

        var payload = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(payload?.AccessToken))
            throw new IntegrationAuthException($"OAuth2 token response from {auth.TokenUrl} has no access_token.");
        return (payload.AccessToken, TimeSpan.FromSeconds(payload.ExpiresIn is > 0 ? payload.ExpiresIn.Value : 300));
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string? AccessToken { get; set; }

        [JsonPropertyName("expires_in")]
        public int? ExpiresIn { get; set; }
    }
}
