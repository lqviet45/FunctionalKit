using System.Diagnostics;
using System.Net;
using FunctionalKit.Core.Messaging;
using FunctionalKit.Exceptions;
using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace FunctionalKit.Tests;

public class ZeroConfigTests
{
    private static HostApplicationBuilder Builder(Dictionary<string, string?> settings, string environment = "Development")
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = environment
        });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddLogging();
        builder.Services.AddSingleton<CallCounter>();
        builder.Services.AddSingleton<OrderInbox>();
        return builder;
    }

    private static FunctionalKitConfigurationException Fails(Dictionary<string, string?> settings,
        Action<FunctionalKitHostingOptions>? configure = null) =>
        Assert.Throws<FunctionalKitConfigurationException>(() => Builder(settings).AddFunctionalKit(configure));

    // ---- configuration errors ----

    [Fact]
    public void Typo_in_the_FunctionalKit_section_suggests_the_right_key()
    {
        var ex = Fails(new() { ["FunctionalKit:Behaviours:EnableRetry"] = "true" });

        Assert.Contains("FunctionalKit:Behaviours is not a FunctionalKit setting", ex.Message);
        Assert.Contains("Did you mean FunctionalKit:Behaviors?", ex.Message);
    }

    [Fact]
    public void Nested_typo_lists_the_allowed_keys()
    {
        var ex = Fails(new() { ["FunctionalKit:Queue:MaxConcurency"] = "4" });

        Assert.Contains("Did you mean FunctionalKit:Queue:MaxConcurrency?", ex.Message);
        Assert.Contains("Settings allowed in FunctionalKit:Queue: MaxRetries, RetryDelay, MaxConcurrency, PrefetchCount", ex.Message);
    }

    [Fact]
    public void Wrong_value_type_says_what_is_expected_and_how_to_write_it()
    {
        var ex = Fails(new()
        {
            ["FunctionalKit:Behaviors:MaxRetries"] = "three",
            ["FunctionalKit:Queue:RetryDelay"] = "5 seconds"
        });

        Assert.Equal(2, ex.Problems.Count);
        Assert.Contains("FunctionalKit:Behaviors:MaxRetries = \"three\" is not a whole number", ex.Message);
        Assert.Contains("FunctionalKit__Behaviors__MaxRetries=1", ex.Message);
        Assert.Contains("\"FunctionalKit\": { \"Queue\": { \"RetryDelay\": \"00:00:05\" } }", ex.Message);
    }

    [Fact]
    public void Out_of_range_values_set_in_code_are_reported()
    {
        var ex = Fails([], o => o.Queue.MaxConcurrency = 0);

        Assert.Contains("FunctionalKit:Queue:MaxConcurrency is 0; it must be 1 or more", ex.Message);
    }

    [Fact]
    public void Malformed_rabbitmq_connection_string_shows_the_expected_form_without_the_password()
    {
        var ex = Fails(new() { ["ConnectionStrings:RabbitMQ"] = "host=localhost;user=admin" });

        Assert.Contains("ConnectionStrings:RabbitMQ", ex.Message);
        Assert.Contains("amqp://guest:guest@localhost:5672", ex.Message);
        Assert.Contains("ConnectionStrings__RabbitMQ=", ex.Message);

        var withPassword = Fails(new() { ["ConnectionStrings:Queue"] = "http://admin:s3cret@localhost:5672" });
        Assert.DoesNotContain("s3cret", withPassword.Message);
    }

    [Fact]
    public void Malformed_redis_connection_string_is_reported()
    {
        var ex = Fails(new() { ["ConnectionStrings:Redis"] = "localhost:6379,password=hunter2,connectTimeout=soon" });

        Assert.Contains("ConnectionStrings:Redis", ex.Message);
        Assert.Contains("not a valid Redis connection string", ex.Message);
        Assert.DoesNotContain("hunter2", ex.Message);
    }

    [Theory]
    [InlineData("redis://localhost:6379", "localhost:6379")]
    [InlineData("rediss://default:p%40ss@cache.example.com:6380/2", "cache.example.com:6380,user=default,password=p@ss,defaultDatabase=2,ssl=true")]
    [InlineData("redis://secret@host", "host:6379,password=secret")]
    [InlineData("localhost:6379,password=x", "localhost:6379,password=x")]
    public void Redis_urls_are_understood(string input, string expected) =>
        Assert.Equal(expected, RedisServiceCollectionExtensions.NormalizeConnectionString(input));

    [Fact]
    public void Unsupported_redis_url_is_reported_without_the_password()
    {
        var ex = Fails(new() { ["ConnectionStrings:Cache"] = "redis://:topsecret@host:6379/main" });

        Assert.Contains("ConnectionStrings:Cache", ex.Message);
        Assert.Contains("not a database number", ex.Message);
        Assert.DoesNotContain("topsecret", ex.Message);
    }

    [Fact]
    public void Required_services_without_a_connection_string_fail_with_instructions()
    {
        var ex = Fails(new()
        {
            ["FunctionalKit:RequireRedis"] = "true",
            ["FunctionalKit:RequireRabbitMq"] = "true"
        });

        Assert.Equal(2, ex.Problems.Count);
        Assert.Contains("Looked for: ConnectionStrings:Redis, ConnectionStrings:Cache", ex.Message);
        Assert.Contains("docker run -d -p 6379:6379", ex.Message);
        Assert.Contains("ConnectionStrings:RabbitMQ, ConnectionStrings:Queue, ConnectionStrings:MessageBroker", ex.Message);
    }

    [Fact]
    public void Invalid_otlp_endpoint_is_reported()
    {
        var ex = Fails(new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "localhost:4317" });

        Assert.Contains("OTEL_EXPORTER_OTLP_ENDPOINT = \"localhost:4317\" is not a valid OTLP endpoint", ex.Message);
    }

    [Fact]
    public void Valid_configuration_does_not_throw()
    {
        var builder = Builder(new()
        {
            ["FunctionalKit:Behaviors:EnableRetry"] = "true",
            ["FunctionalKit:Behaviors:RetryDelay"] = "00:00:02",
            ["FunctionalKit:queue:maxConcurrency"] = "4",
            ["FunctionalKit:HealthChecks:Path"] = "/status",
            ["FunctionalKit:OpenTelemetry:ServiceName"] = "orders",
            ["ConnectionStrings:Redis"] = "redis://:x@localhost:6379/1",
            ["ConnectionStrings:RabbitMQ"] = "amqps://u:p@rabbit.example.com:5671/prod",
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://localhost:4317"
        });
        builder.AddFunctionalKit();

        using var host = builder.Build();
        var setup = host.Services.GetRequiredService<FunctionalKitSetup>();
        Assert.Equal("otlp http://localhost:4317", setup.OpenTelemetry);
        Assert.Equal(["redis", "rabbitmq"], setup.HealthChecks);
    }

    // ---- defaults ----

    [Fact]
    public void Health_checks_and_opentelemetry_are_on_by_default()
    {
        var builder = Builder([]);
        builder.AddFunctionalKit();

        using var host = builder.Build();
        var setup = host.Services.GetRequiredService<FunctionalKitSetup>();
        Assert.Equal("on (not exported)", setup.OpenTelemetry);
        Assert.NotNull(host.Services.GetService<HealthCheckService>());
        Assert.NotNull(host.Services.GetService<TracerProvider>());
        Assert.NotNull(host.Services.GetService<MeterProvider>());
    }

    [Fact]
    public void Health_checks_and_opentelemetry_can_be_turned_off()
    {
        var builder = Builder(new()
        {
            ["FunctionalKit:HealthChecks:Enabled"] = "false",
            ["FunctionalKit:OpenTelemetry:Enabled"] = "false"
        });
        builder.AddFunctionalKit();

        using var host = builder.Build();
        Assert.Equal("off", host.Services.GetRequiredService<FunctionalKitSetup>().OpenTelemetry);
        Assert.Null(host.Services.GetService<HealthCheckService>());
        Assert.Null(host.Services.GetService<TracerProvider>());
    }

    [Fact]
    public void In_memory_queue_in_production_logs_a_warning()
    {
        var builder = Builder([], environment: "Production");
        builder.AddFunctionalKit();

        using var host = builder.Build();
        var warning = Assert.Single(host.Services.GetRequiredService<FunctionalKitSetup>().Warnings);
        Assert.Contains("ConnectionStrings__RabbitMQ", warning);
    }

    [Fact]
    public async Task Unreachable_redis_reports_unhealthy()
    {
        var builder = Builder(new() { ["ConnectionStrings:Redis"] = "127.0.0.1:1,connectTimeout=500" });
        builder.AddFunctionalKit();

        using var host = builder.Build();
        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        Assert.Equal(HealthStatus.Unhealthy, report.Entries["redis"].Status);
    }

    [Fact]
    public async Task Queries_are_traced()
    {
        var spans = new List<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MessagingDiagnostics.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity => { lock (spans) spans.Add(activity.DisplayName); }
        };
        ActivitySource.AddActivityListener(listener);

        var builder = Builder([]);
        builder.AddFunctionalKit();
        using var host = builder.Build();
        using var scope = host.Services.CreateScope();

        Assert.Equal("pong t", await scope.ServiceProvider.GetRequiredService<IMessenger>().QueryAsync(new Ping("t")));
        lock (spans) Assert.Contains("query Ping", spans);
    }

    // ---- HTTP ----

    [Fact]
    public async Task UseFunctionalKit_serves_health_endpoints()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<CallCounter>();
        builder.Services.AddSingleton<OrderInbox>();
        builder.AddFunctionalKit();
        builder.Services.AddFunctionalKitAspNetCore();
        builder.Services.AddHealthChecks().AddCheck("custom", () => HealthCheckResult.Degraded("slow"), tags: ["ready"]);

        await using var app = builder.Build();
        app.UseFunctionalKit();
        await app.StartAsync();
        var client = app.GetTestClient();

        var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.DoesNotContain("custom", await live.Content.ReadAsStringAsync());

        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode); // Degraded still answers 200
        var body = await ready.Content.ReadAsStringAsync();
        Assert.Contains("\"status\": \"Degraded\"", body);
        Assert.Contains("\"custom\"", body);
        Assert.Equal("application/json", ready.Content.Headers.ContentType?.MediaType);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task Health_path_set_in_code_is_used_by_UseFunctionalKit()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton<CallCounter>();
        builder.Services.AddSingleton<OrderInbox>();
        builder.AddFunctionalKit(o => o.HealthChecks.Path = "/status");
        builder.Services.AddFunctionalKitAspNetCore();

        await using var app = builder.Build();
        app.UseFunctionalKit();
        await app.StartAsync();
        var client = app.GetTestClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/status/live")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/health/live")).StatusCode);
    }
}
