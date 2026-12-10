using System.Net;
using System.Text;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Integrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FunctionalKit.Integrations.Tests;

/// <summary>Way 1: inherit a base class and override.</summary>
public class InheritedIntegrationTests
{
    [Fact]
    public async Task Http_integration_posts_json_under_the_base_url_and_reads_the_answer()
    {
        var http = new FakeHttp { Respond = (_, _) => Task.FromResult(FakeHttp.Json(HttpStatusCode.OK, new { paymentId = "p-1", status = "ok" })) };
        using var sp = TestServices.Build(http, [], (s, _) => s.AddIntegration<PayIntegration>(TestServices.Fast));

        var pay = sp.GetRequiredService<IIntegration<CreatePayment, PaymentResult>>();
        var result = await pay.CallAsync(new CreatePayment("o-1", 10m));

        Assert.True(result.IsSuccess, result.ToString());
        Assert.Equal(new PaymentResult("p-1", "ok"), result.Value);
        Assert.Equal("Pay", pay.Name);
        var (request, body) = Assert.Single(http.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://pay.test/api/v1/payments", request.RequestUri!.ToString());
        Assert.Contains("\"orderId\":\"o-1\"", body);
    }

    [Fact]
    public async Task Name_comes_from_the_class_and_settings_from_configuration()
    {
        var http = new FakeHttp { Respond = (_, _) => Task.FromResult(FakeHttp.Json(HttpStatusCode.OK, new { id = "42", total = 5 })) };
        using var sp = TestServices.Build(http,
            new() { ["FunctionalKit:Integrations:OrderLookup:BaseUrl"] = "https://orders.test/v2" },
            (s, _) => s.AddIntegration<OrderLookupClient>());

        var lookup = sp.GetRequiredService<OrderLookupClient>();
        var result = await lookup.CallAsync("42");

        Assert.Equal("OrderLookup", lookup.Name);
        Assert.Equal(new Order("42", 5), result.Value);
        Assert.Equal("https://orders.test/v2/orders/42", http.Requests[0].Request.RequestUri!.ToString());
        Assert.Same(lookup.GetType(), sp.GetRequiredKeyedService<IIntegration>("OrderLookup").GetType());
    }

    [Fact]
    public async Task Transient_failures_of_a_get_are_retried()
    {
        var http = new FakeHttp
        {
            Respond = (_, n) => Task.FromResult(n < 3
                ? FakeHttp.Status(HttpStatusCode.ServiceUnavailable)
                : FakeHttp.Json(HttpStatusCode.OK, new { id = "1", total = 1 }))
        };
        using var sp = TestServices.Build(http, new() { ["FunctionalKit:Integrations:OrderLookup:BaseUrl"] = "https://orders.test" },
            (s, _) => s.AddIntegration<OrderLookupClient>(TestServices.Fast));

        var result = await sp.GetRequiredService<OrderLookupClient>().CallAsync("1");

        Assert.True(result.IsSuccess);
        Assert.Equal(3, http.Requests.Count);
    }

    [Fact]
    public async Task A_post_without_idempotency_key_is_not_retried()
    {
        var http = new FakeHttp { Respond = (_, _) => Task.FromResult(FakeHttp.Status(HttpStatusCode.BadGateway, "upstream down")) };
        using var sp = TestServices.Build(http, [], (s, _) => s.AddIntegration<PayIntegration>(TestServices.Fast));

        var result = await sp.GetRequiredService<PayIntegration>().CallAsync(new CreatePayment("o-1", 1));

        Assert.True(result.IsFailure);
        Assert.Equal(IntegrationErrorKind.Unavailable, result.Error.Kind);
        Assert.True(result.Error.IsTransient);
        Assert.Equal(502, result.Error.StatusCode);
        Assert.Equal("Pay", result.Error.Integration);
        Assert.Contains("upstream down", result.Error.Message);
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task A_post_with_idempotency_key_is_retried_and_signed()
    {
        var http = new FakeHttp
        {
            Respond = (_, n) => Task.FromResult(n == 1
                ? FakeHttp.Status(HttpStatusCode.ServiceUnavailable)
                : FakeHttp.Json(HttpStatusCode.OK, new { resultCode = 0, payId = "m-1" }))
        };
        using var sp = TestServices.Build(http, [], (s, _) => s.AddIntegration<MomoAdapter>(TestServices.Fast));

        var result = await sp.GetRequiredService<MomoAdapter>().CallAsync(new CreatePayment("o-9", 99));

        Assert.Equal(new PaymentResult("m-1", "created"), result.Value);
        Assert.Equal(2, http.Requests.Count);
        Assert.All(http.Requests, r => Assert.True(r.Request.Headers.Contains("X-Signature")));
        Assert.Equal("o-9", http.Requests[1].Request.Headers.GetValues("Idempotency-Key").Single());
    }

    [Fact]
    public async Task A_business_error_in_a_200_answer_becomes_a_rejected_error()
    {
        var http = new FakeHttp { Respond = (_, _) => Task.FromResult(FakeHttp.Json(HttpStatusCode.OK, new { resultCode = 1006, message = "Declined" })) };
        using var sp = TestServices.Build(http, [], (s, _) => s.AddIntegration<MomoAdapter>(TestServices.Fast));

        var result = await sp.GetRequiredService<MomoAdapter>().CallAsync(new CreatePayment("o-9", 99));

        Assert.Equal(IntegrationErrorKind.Rejected, result.Error.Kind);
        Assert.Equal("1006", result.Error.Code);
        Assert.False(result.Error.IsTransient);
        Assert.Single(http.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, IntegrationErrorKind.Validation)]
    [InlineData(HttpStatusCode.Unauthorized, IntegrationErrorKind.Unauthorized)]
    [InlineData(HttpStatusCode.NotFound, IntegrationErrorKind.NotFound)]
    [InlineData(HttpStatusCode.Conflict, IntegrationErrorKind.Conflict)]
    public async Task Client_errors_map_to_a_kind_and_are_not_retried(HttpStatusCode status, IntegrationErrorKind kind)
    {
        var http = new FakeHttp { Respond = (_, _) => Task.FromResult(FakeHttp.Status(status, "{\"error\":\"nope\"}")) };
        using var sp = TestServices.Build(http, new() { ["FunctionalKit:Integrations:OrderLookup:BaseUrl"] = "https://orders.test" },
            (s, _) => s.AddIntegration<OrderLookupClient>(TestServices.Fast));

        var result = await sp.GetRequiredService<OrderLookupClient>().CallAsync("1");

        Assert.Equal(kind, result.Error.Kind);
        Assert.Contains("nope", result.Error.Message);
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task Rate_limit_waits_for_retry_after()
    {
        var http = new FakeHttp
        {
            Respond = (_, n) =>
            {
                if (n > 1)
                    return Task.FromResult(FakeHttp.Json(HttpStatusCode.OK, new { id = "1", total = 1 }));
                var limited = FakeHttp.Status(HttpStatusCode.TooManyRequests);
                limited.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMilliseconds(300));
                return Task.FromResult(limited);
            }
        };
        using var sp = TestServices.Build(http, new() { ["FunctionalKit:Integrations:OrderLookup:BaseUrl"] = "https://orders.test" },
            (s, _) => s.AddIntegration<OrderLookupClient>(TestServices.Fast));

        var started = DateTime.UtcNow;
        var result = await sp.GetRequiredService<OrderLookupClient>().CallAsync("1");

        Assert.True(result.IsSuccess);
        Assert.True(DateTime.UtcNow - started >= TimeSpan.FromMilliseconds(250));
    }

    [Fact]
    public async Task A_slow_answer_times_out_per_attempt()
    {
        var http = new FakeHttp
        {
            Respond = async (_, _) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
                return FakeHttp.Status(HttpStatusCode.OK);
            }
        };
        using var sp = TestServices.Build(http, new() { ["FunctionalKit:Integrations:OrderLookup:BaseUrl"] = "https://orders.test" },
            (s, _) => s.AddIntegration<OrderLookupClient>(o =>
            {
                o.Timeout = TimeSpan.FromMilliseconds(100);
                o.Retry.MaxRetries = 1;
                o.Retry.Delay = TimeSpan.FromMilliseconds(1);
            }));

        var result = await sp.GetRequiredService<OrderLookupClient>().CallAsync("1");

        Assert.Equal(IntegrationErrorKind.Timeout, result.Error.Kind);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task Cancelling_the_caller_throws_instead_of_returning_an_error()
    {
        var http = new FakeHttp
        {
            Respond = async (_, _) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
                return FakeHttp.Status(HttpStatusCode.OK);
            }
        };
        using var sp = TestServices.Build(http, [], (s, _) => s.AddIntegration<PayIntegration>(TestServices.Fast));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sp.GetRequiredService<PayIntegration>().CallAsync(new CreatePayment("o", 1), cts.Token));
    }

    [Fact]
    public async Task The_circuit_opens_after_repeated_failures_and_stops_calling()
    {
        var http = new FakeHttp { Respond = (_, _) => Task.FromResult(FakeHttp.Status(HttpStatusCode.InternalServerError)) };
        using var sp = TestServices.Build(http, new() { ["FunctionalKit:Integrations:OrderLookup:BaseUrl"] = "https://orders.test" },
            (s, _) => s.AddIntegration<OrderLookupClient>(o =>
            {
                o.Retry.MaxRetries = 0;
                o.CircuitBreaker.MinimumThroughput = 2;
                o.CircuitBreaker.BreakDuration = TimeSpan.FromMinutes(1);
            }));
        var lookup = sp.GetRequiredService<OrderLookupClient>();

        await lookup.CallAsync("1");
        await lookup.CallAsync("2");
        var result = await lookup.CallAsync("3");

        Assert.Equal(IntegrationErrorKind.Unavailable, result.Error.Kind);
        Assert.Equal("circuit_open", result.Error.Code);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task Sdk_integration_maps_its_exceptions_and_retries_transient_ones()
    {
        using var sp = TestServices.Build(new FakeHttp(), [], (s, _) => s.AddIntegration<SmsAdapter>(TestServices.Fast));
        var sdk = sp.GetRequiredService<FakeSmsSdk>();
        var sms = sp.GetRequiredService<IIntegration<SmsMessage, string>>();

        sdk.Send = _ => throw new SmsSdkException("INVALID_PHONE");
        var rejected = await sms.CallAsync(new SmsMessage("x", "hi"));
        Assert.Equal(IntegrationErrorKind.Rejected, rejected.Error.Kind);
        Assert.Equal("INVALID_PHONE", rejected.Error.Code);
        Assert.Equal("Sms", rejected.Error.Integration);
        Assert.IsType<SmsSdkException>(rejected.Error.Exception);
        Assert.Equal(1, sdk.Calls);

        sdk.Calls = 0;
        sdk.Send = m => sdk.Calls < 2 ? throw new HttpRequestException("connection reset") : Task.FromResult("sms-2");
        var sent = await sms.CallAsync(new SmsMessage("0900", "hi"));
        Assert.Equal("sms-2", sent.Value);
        Assert.Equal(2, sdk.Calls);
    }

    [Fact]
    public async Task An_integration_created_with_new_says_how_to_get_one()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new PayIntegration().CallAsync(new CreatePayment("o", 1)));
        Assert.Contains("AddIntegration<PayIntegration>", ex.Message);
    }

    [Fact]
    public void Two_classes_with_the_same_name_are_refused()
    {
        var services = new ServiceCollection();
        services.AddIntegration<PayIntegration>();
        var ex = Assert.Throws<InvalidOperationException>(() => services.AddIntegration<OtherPay>());
        Assert.Contains("Two integrations are named \"Pay\"", ex.Message);
    }

    [Integration("Pay")]
    [SkipIntegrationDiscovery]
    private sealed class OtherPay : HttpIntegration<string, string>
    {
        protected override HttpRequestMessage BuildRequest(string request) => Get(request);
    }
}

/// <summary>Way 2: the ready-made HTTP integration, configured only from settings.</summary>
public class ConfiguredIntegrationTests
{
    [Fact]
    public async Task Configured_http_integration_with_api_key_header_and_extra_headers()
    {
        var http = new FakeHttp { Respond = (_, _) => Task.FromResult(FakeHttp.Json(HttpStatusCode.OK, new { id = "a", total = 3 })) };
        using var sp = TestServices.Build(http, new()
        {
            ["FunctionalKit:Integrations:Weather:BaseUrl"] = "https://weather.test/v1",
            ["FunctionalKit:Integrations:Weather:Auth:Type"] = "ApiKey",
            ["FunctionalKit:Integrations:Weather:Auth:Value"] = "k-123",
            ["FunctionalKit:Integrations:Weather:Headers:X-Partner"] = "shop"
        }, (s, c) => s.AddFunctionalKitIntegrations(c, typeof(string).Assembly));

        var weather = sp.GetRequiredKeyedService<IHttpIntegration>("Weather");
        var result = await weather.GetAsync<Order>("/forecast?city=hanoi");

        Assert.Equal(new Order("a", 3), result.Value);
        var request = http.Requests.Single().Request;
        Assert.Equal("https://weather.test/v1/forecast?city=hanoi", request.RequestUri!.ToString());
        Assert.Equal("k-123", request.Headers.GetValues("X-Api-Key").Single());
        Assert.Equal("shop", request.Headers.GetValues("X-Partner").Single());
    }

    [Fact]
    public async Task Api_key_in_query_bearer_and_basic()
    {
        var http = new FakeHttp { Respond = (_, _) => Task.FromResult(FakeHttp.Status(HttpStatusCode.NoContent)) };
        using var sp = TestServices.Build(http, new()
        {
            ["FunctionalKit:Integrations:Maps:BaseUrl"] = "https://maps.test",
            ["FunctionalKit:Integrations:Maps:Auth:Type"] = "ApiKey",
            ["FunctionalKit:Integrations:Maps:Auth:In"] = "Query",
            ["FunctionalKit:Integrations:Maps:Auth:Name"] = "key",
            ["FunctionalKit:Integrations:Maps:Auth:Value"] = "m k",
            ["FunctionalKit:Integrations:Crm:BaseUrl"] = "https://crm.test",
            ["FunctionalKit:Integrations:Crm:Auth:Type"] = "Bearer",
            ["FunctionalKit:Integrations:Crm:Auth:Token"] = "t-1",
            ["FunctionalKit:Integrations:Erp:BaseUrl"] = "https://erp.test",
            ["FunctionalKit:Integrations:Erp:Auth:Type"] = "Basic",
            ["FunctionalKit:Integrations:Erp:Auth:Username"] = "u",
            ["FunctionalKit:Integrations:Erp:Auth:Password"] = "p"
        }, (s, c) => s.AddFunctionalKitIntegrations(c, typeof(string).Assembly));

        Assert.True((await sp.GetRequiredKeyedService<IHttpIntegration>("Maps").GetAsync<Unit>("geo?q=1")).IsSuccess);
        Assert.True((await sp.GetRequiredKeyedService<IHttpIntegration>("Crm").DeleteAsync<Unit>("contacts/1")).IsSuccess);
        Assert.True((await sp.GetRequiredKeyedService<IHttpIntegration>("Erp").PutAsync<Unit>("items/1", new { a = 1 })).IsSuccess);

        Assert.Equal("https://maps.test/geo?q=1&key=m%20k", http.To("maps.test").Single().Request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer t-1", http.To("crm.test").Single().Request.Headers.Authorization!.ToString());
        Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("u:p")),
            http.To("erp.test").Single().Request.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task OAuth2_client_credentials_token_is_fetched_once_and_reused()
    {
        var http = new FakeHttp
        {
            Respond = (request, _) => Task.FromResult(request.RequestUri!.AbsolutePath == "/oauth/token"
                ? FakeHttp.Json(HttpStatusCode.OK, new Dictionary<string, object> { ["access_token"] = "tok-1", ["expires_in"] = 3600 })
                : FakeHttp.Json(HttpStatusCode.OK, new { id = "1", total = 1 }))
        };
        using var sp = TestServices.Build(http, new()
        {
            ["FunctionalKit:Integrations:Partner:BaseUrl"] = "https://partner.test/api",
            ["FunctionalKit:Integrations:Partner:Auth:Type"] = "OAuth2",
            ["FunctionalKit:Integrations:Partner:Auth:TokenUrl"] = "https://partner.test/oauth/token",
            ["FunctionalKit:Integrations:Partner:Auth:ClientId"] = "id",
            ["FunctionalKit:Integrations:Partner:Auth:ClientSecret"] = "secret",
            ["FunctionalKit:Integrations:Partner:Auth:Scope"] = "orders"
        }, (s, c) => s.AddFunctionalKitIntegrations(c, typeof(string).Assembly));

        var partner = sp.GetRequiredKeyedService<IHttpIntegration>("Partner");
        await partner.GetAsync<Order>("orders/1");
        await partner.GetAsync<Order>("orders/2");

        var token = Assert.Single(http.Requests, r => r.Request.RequestUri!.AbsolutePath == "/oauth/token");
        Assert.Contains("grant_type=client_credentials", token.Body);
        Assert.Contains("scope=orders", token.Body);
        Assert.All(http.Requests.Where(r => r.Request.RequestUri!.AbsolutePath.StartsWith("/api/")),
            r => Assert.Equal("Bearer tok-1", r.Request.Headers.Authorization!.ToString()));
    }

    [Fact]
    public async Task OAuth2_token_failure_is_an_unauthorized_error()
    {
        var http = new FakeHttp { Respond = (_, _) => Task.FromResult(FakeHttp.Status(HttpStatusCode.BadRequest, "invalid_client")) };
        using var sp = TestServices.Build(http, new()
        {
            ["FunctionalKit:Integrations:Partner:BaseUrl"] = "https://partner.test",
            ["FunctionalKit:Integrations:Partner:Auth:Type"] = "OAuth2",
            ["FunctionalKit:Integrations:Partner:Auth:TokenUrl"] = "oauth/token",
            ["FunctionalKit:Integrations:Partner:Auth:ClientId"] = "id",
            ["FunctionalKit:Integrations:Partner:Auth:ClientSecret"] = "bad"
        }, (s, c) => s.AddFunctionalKitIntegrations(c, typeof(string).Assembly));

        var result = await sp.GetRequiredKeyedService<IHttpIntegration>("Partner").GetAsync<Order>("orders/1");

        Assert.Equal(IntegrationErrorKind.Unauthorized, result.Error.Kind);
        Assert.Contains("invalid_client", result.Error.Message);
        Assert.Equal("https://partner.test/oauth/token", http.Requests.Single().Request.RequestUri!.ToString());
    }

    [Fact]
    public async Task An_answer_that_is_not_the_expected_json_is_an_unexpected_error()
    {
        var http = new FakeHttp { Respond = (_, _) => Task.FromResult(FakeHttp.Status(HttpStatusCode.OK, "<html>maintenance</html>")) };
        using var sp = TestServices.Build(http, new() { ["FunctionalKit:Integrations:Weather:BaseUrl"] = "https://weather.test" },
            (s, c) => s.AddFunctionalKitIntegrations(c, typeof(string).Assembly));

        var result = await sp.GetRequiredKeyedService<IHttpIntegration>("Weather").GetAsync<Order>("x");

        Assert.Equal(IntegrationErrorKind.Unexpected, result.Error.Kind);
        Assert.Contains("maintenance", result.Error.Message);
    }

    [Fact]
    public void Missing_base_url_fails_with_a_fix()
    {
        using var sp = TestServices.Build(new FakeHttp(), [], (s, _) => s.AddIntegration<OrderLookupClient>());

        var ex = Assert.Throws<OptionsValidationException>(() => sp.GetRequiredService<OrderLookupClient>());

        Assert.Contains("Integration \"OrderLookup\" has no base URL", ex.Message);
        Assert.Contains("FunctionalKit__Integrations__OrderLookup__BaseUrl=", ex.Message);
    }

    [Fact]
    public void Missing_auth_settings_fail_with_a_fix()
    {
        using var sp = TestServices.Build(new FakeHttp(), new()
        {
            ["FunctionalKit:Integrations:Partner:BaseUrl"] = "https://partner.test",
            ["FunctionalKit:Integrations:Partner:Auth:Type"] = "OAuth2"
        }, (s, c) => s.AddFunctionalKitIntegrations(c, typeof(string).Assembly));

        var ex = Assert.Throws<OptionsValidationException>(() => sp.GetRequiredKeyedService<IHttpIntegration>("Partner"));

        Assert.Contains("FunctionalKit:Integrations:Partner:Auth:TokenUrl is not set", ex.Message);
        Assert.Contains("ClientSecret", ex.Message);
    }
}
