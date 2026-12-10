using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FunctionalKit.Core;
using FunctionalKit.Integrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FunctionalKit.Integrations.Tests;

public sealed record CreatePayment(string OrderId, decimal Amount);

public sealed record PaymentResult(string PaymentId, string Status);

public sealed record Order(string Id, decimal Total);

public sealed record SmsMessage(string To, string Text);

/// <summary>Way 1, smallest form: inherit and build the request.</summary>
[Integration("Pay", BaseUrl = "https://pay.test/api/v1")]
public sealed class PayIntegration : HttpIntegration<CreatePayment, PaymentResult>
{
    protected override HttpRequestMessage BuildRequest(CreatePayment request) => Post("/payments", request);
}

/// <summary>No attribute: the name is the class name without "Client".</summary>
public sealed class OrderLookupClient : HttpIntegration<string, Order>
{
    protected override HttpRequestMessage BuildRequest(string id) => Get($"orders/{id}");

    protected override string OperationName(string request) => "GetOrder";
}

/// <summary>A provider that signs requests and answers 200 with an error code in the body.</summary>
[Integration("Momo", BaseUrl = "https://momo.test")]
public sealed class MomoAdapter : HttpIntegration<CreatePayment, PaymentResult>
{
    public const string Secret = "momo-secret";

    protected override HttpRequestMessage BuildRequest(CreatePayment request)
    {
        var message = Post("v2/gateway/api/create", request);
        message.Headers.Add("Idempotency-Key", request.OrderId);
        return message;
    }

    protected override async ValueTask PrepareRequestAsync(HttpRequestMessage message, CreatePayment request, CancellationToken ct)
    {
        var body = await message.Content!.ReadAsStringAsync(ct);
        var signature = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes(body)));
        message.Headers.Add("X-Signature", signature);
    }

    protected override async Task<Result<PaymentResult, IntegrationError>> ReadResponseAsync(HttpResponseMessage response,
        CreatePayment request, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
            return Result<PaymentResult, IntegrationError>.Failure(await MapErrorAsync(response, ct));
        var body = await ReadContentAsync<MomoResponse>(response, ct);
        return body.FlatMap(b => b.ResultCode == 0
            ? Result<PaymentResult, IntegrationError>.Success(new PaymentResult(b.PayId!, "created"))
            : Result<PaymentResult, IntegrationError>.Failure(IntegrationError.Rejected(b.Message ?? "rejected", b.ResultCode.ToString())));
    }

    private sealed record MomoResponse(int ResultCode, string? Message, string? PayId);
}

/// <summary>A provider SDK, faked.</summary>
public sealed class FakeSmsSdk
{
    public int Calls;
    public Func<SmsMessage, Task<string>> Send { get; set; } = m => Task.FromResult("sms-1");
}

public sealed class SmsSdkException(string code) : Exception("SMS provider refused the message")
{
    public string Code { get; } = code;
}

/// <summary>Way 1 without HTTP: wrap an SDK.</summary>
public sealed class SmsAdapter(FakeSmsSdk sdk) : IntegrationBase<SmsMessage, string>
{
    protected override async Task<Result<string, IntegrationError>> ExecuteAsync(SmsMessage request, CancellationToken ct)
    {
        Interlocked.Increment(ref sdk.Calls);
        return Result<string, IntegrationError>.Success(await sdk.Send(request));
    }

    protected override IntegrationError MapException(Exception exception) => exception is SmsSdkException sms
        ? IntegrationError.Rejected(sms.Message, sms.Code)
        : base.MapException(exception);
}

/// <summary>An HttpMessageHandler that records requests and answers from a function.</summary>
public sealed class FakeHttp : HttpMessageHandler
{
    private readonly List<(HttpRequestMessage Request, string? Body)> _requests = [];

    public Func<HttpRequestMessage, int, Task<HttpResponseMessage>> Respond { get; set; } =
        (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

    public IReadOnlyList<(HttpRequestMessage Request, string? Body)> Requests
    {
        get
        {
            lock (_requests)
                return _requests.ToList();
        }
    }

    public IEnumerable<(HttpRequestMessage Request, string? Body)> To(string host) => Requests.Where(r => r.Request.RequestUri!.Host == host);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        int count;
        lock (_requests)
        {
            _requests.Add((request, body));
            count = _requests.Count;
        }

        return await Respond(request, count).WaitAsync(cancellationToken);
    }

    public static HttpResponseMessage Json(HttpStatusCode status, object body) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json")
    };

    public static HttpResponseMessage Status(HttpStatusCode status, string? body = null) =>
        new(status) { Content = new StringContent(body ?? "") };
}

public static class TestServices
{
    /// <summary>A service provider with <paramref name="settings"/> as configuration and every HTTP integration sent to <paramref name="http"/>.</summary>
    public static ServiceProvider Build(FakeHttp http, Dictionary<string, string?> settings, Action<IServiceCollection, IConfiguration> register)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddSingleton<FakeSmsSdk>();
        register(services, configuration);
        services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => http));
        return services.BuildServiceProvider();
    }

    /// <summary>Fast retries and a short timeout, so tests do not wait.</summary>
    public static void Fast(IntegrationOptions o)
    {
        o.Retry.Delay = TimeSpan.FromMilliseconds(1);
        o.Timeout = TimeSpan.FromSeconds(5);
    }
}
