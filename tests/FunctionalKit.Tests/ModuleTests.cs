using System.Net;
using System.Net.Http.Headers;
using FunctionalKit.Authentication;
using FunctionalKit.Exceptions;
using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using FunctionalKit.MongoDB;
using FunctionalKit.Queue;
using FunctionalKit.Queue.Kafka;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using MongoDB.Driver;

namespace FunctionalKit.Tests;

/// <summary>
/// The optional packages (MongoDB, Kafka, JWT) are found by AddFunctionalKit() with no extra call.
/// </summary>
public class ModuleTests
{
    private static HostApplicationBuilder Builder(Dictionary<string, string?> settings, string environment = "Development")
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = environment,
            ApplicationName = "Shop.Api"
        });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddLogging();
        builder.Services.AddSingleton<CallCounter>();
        builder.Services.AddSingleton<OrderInbox>();
        return builder;
    }

    private static IHost Build(Dictionary<string, string?> settings, Action<FunctionalKitHostingOptions>? configure = null,
        string environment = "Development")
    {
        var builder = Builder(settings, environment);
        builder.AddFunctionalKit(configure);
        return builder.Build();
    }

    private static FunctionalKitConfigurationException Fails(Dictionary<string, string?> settings,
        string environment = "Development") =>
        Assert.Throws<FunctionalKitConfigurationException>(() => Builder(settings, environment).AddFunctionalKit());

    [Fact]
    public void Installed_modules_stay_off_until_configured()
    {
        using var host = Build([]);
        var setup = host.Services.GetRequiredService<FunctionalKitSetup>();

        Assert.Empty(setup.Modules);
        Assert.Equal("in-memory", setup.Queue);
        Assert.Null(host.Services.GetService<IMongoClient>());
    }

    // ---- MongoDB ----

    [Fact]
    public void MongoDB_connection_string_registers_client_and_database_from_the_url()
    {
        using var host = Build(new() { ["ConnectionStrings:MongoDB"] = "mongodb://localhost:27017/shop" });

        Assert.Equal("shop", host.Services.GetRequiredService<IMongoDatabase>().DatabaseNamespace.DatabaseName);
        Assert.Same(host.Services.GetRequiredService<IMongoClient>(), host.Services.GetRequiredService<IMongoClient>());
        var setup = host.Services.GetRequiredService<FunctionalKitSetup>();
        Assert.Equal("shop @ localhost:27017", setup.Modules["mongodb"]);
        Assert.Contains("mongodb", setup.HealthChecks);
    }

    [Fact]
    public void MongoDB_database_defaults_to_the_application_name_and_can_be_overridden()
    {
        using (var host = Build(new() { ["ConnectionStrings:Mongo"] = "mongodb://localhost" }))
            Assert.Equal("Shop_Api", host.Services.GetRequiredService<IMongoDatabase>().DatabaseNamespace.DatabaseName);

        using (var host = Build(new() { ["ConnectionStrings:Mongo"] = "mongodb://localhost", ["FunctionalKit:MongoDB:DatabaseName"] = "orders" }))
            Assert.Equal("orders", host.Services.GetRequiredService<IMongoDatabase>().DatabaseNamespace.DatabaseName);

        using (var host = Build(new() { ["ConnectionStrings:Mongo"] = "mongodb://localhost" }, o => o.MongoDB(m => m.DatabaseName = "billing")))
            Assert.Equal("billing", host.Services.GetRequiredService<IMongoDatabase>().DatabaseNamespace.DatabaseName);
    }

    [Fact]
    public void Invalid_MongoDB_connection_string_says_how_to_fix_it_without_showing_the_password()
    {
        var ex = Fails(new() { ["ConnectionStrings:MongoDB"] = "mongo://admin:hunter2@localhost" });

        Assert.Contains("ConnectionStrings:MongoDB = \"mongo://admin:***@localhost\" is not a valid MongoDB connection string", ex.Message);
        Assert.Contains("docker run -d -p 27017:27017 mongo:8", ex.Message);
        Assert.DoesNotContain("hunter2", ex.Message);
    }

    [Fact]
    public void Required_MongoDB_without_connection_string_fails()
    {
        var ex = Fails(new() { ["FunctionalKit:MongoDB:Required"] = "true" });
        Assert.Contains("Looked for: ConnectionStrings:MongoDB, ConnectionStrings:Mongo", ex.Message);
    }

    [Fact]
    public void Typo_in_a_module_section_is_caught()
    {
        var ex = Fails(new() { ["FunctionalKit:MongoDB:DatabseName"] = "x" });
        Assert.Contains("Did you mean FunctionalKit:MongoDB:DatabaseName?", ex.Message);
    }

    [Fact]
    public async Task Unreachable_MongoDB_reports_unhealthy()
    {
        using var host = Build(new() { ["ConnectionStrings:MongoDB"] = "mongodb://127.0.0.1:1/?serverSelectionTimeoutMS=500" });
        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        Assert.Equal(HealthStatus.Unhealthy, report.Entries["mongodb"].Status);
    }

    // ---- Kafka ----

    [Fact]
    public void Kafka_connection_string_switches_the_queue_to_kafka()
    {
        using var host = Build(new() { ["ConnectionStrings:Kafka"] = "localhost:9092" });

        var setup = host.Services.GetRequiredService<FunctionalKitSetup>();
        Assert.Equal("kafka", setup.Queue);
        Assert.Equal("localhost:9092, group Shop.Api", setup.Modules["kafka"]);
        Assert.Contains("kafka", setup.HealthChecks);
        Assert.IsType<KafkaTransport>(host.Services.GetRequiredService<IMessageTransport>());
    }

    [Fact]
    public void Kafka_connection_string_carries_client_settings()
    {
        var settings = KafkaConnectionSettings.Parse(
            "kafka://b1:9092, b2:9093;security.protocol=SASL_SSL;sasl.username=key;sasl.password=secret");

        Assert.Equal("b1:9092,b2:9093", settings.BootstrapServers);
        Assert.Equal("SASL_SSL", settings.Settings["security.protocol"]);
        Assert.Equal("secret", settings.Settings["sasl.password"]);

        var fromUrl = KafkaConnectionSettings.Parse("PLAINTEXT://127.0.0.1:32770/");
        Assert.Equal("127.0.0.1:32770", fromUrl.BootstrapServers);
        Assert.Equal("plaintext", fromUrl.Settings["security.protocol"]);
    }

    [Fact]
    public void Invalid_Kafka_connection_string_says_how_to_fix_it_without_showing_the_password()
    {
        var ex = Fails(new() { ["ConnectionStrings:Kafka"] = "localhost;sasl.password=hunter2" });

        Assert.Contains("is not a valid Kafka connection string: \"localhost\" is not host:port", ex.Message);
        Assert.DoesNotContain("hunter2", ex.Message);
    }

    [Fact]
    public void Kafka_and_RabbitMQ_together_ask_to_pick_one()
    {
        var ex = Fails(new()
        {
            ["ConnectionStrings:Kafka"] = "localhost:9092",
            ["ConnectionStrings:RabbitMQ"] = "amqp://guest:guest@localhost:5672"
        });
        Assert.Contains("the queue can only use one of them", ex.Message);

        using var host = Build(new()
        {
            ["ConnectionStrings:Kafka"] = "localhost:9092",
            ["ConnectionStrings:RabbitMQ"] = "amqp://guest:guest@localhost:5672",
            ["FunctionalKit:Kafka:Enabled"] = "false"
        });
        Assert.Equal("rabbitmq", host.Services.GetRequiredService<FunctionalKitSetup>().Queue);
    }

    [Fact]
    public void Kafka_in_production_does_not_warn_about_the_in_memory_queue()
    {
        using var host = Build(new() { ["ConnectionStrings:Kafka"] = "localhost:9092" }, environment: "Production");
        Assert.Empty(host.Services.GetRequiredService<FunctionalKitSetup>().Warnings);
    }

    // ---- JWT ----

    [Fact]
    public void Short_signing_key_is_rejected()
    {
        var ex = Fails(new() { ["FunctionalKit:Jwt:SigningKey"] = "too-short" });
        Assert.Contains("HMAC-SHA256 needs at least 32", ex.Message);
        Assert.Contains("openssl rand -base64 48", ex.Message);
    }

    [Fact]
    public void Authority_without_audience_is_rejected()
    {
        var ex = Fails(new() { ["FunctionalKit:Jwt:Authority"] = "https://login.example.com/realms/shop" });
        Assert.Contains("FunctionalKit:Jwt:Audience is not", ex.Message);
    }

    [Fact]
    public void Http_authority_outside_development_is_rejected()
    {
        var ex = Fails(new()
        {
            ["FunctionalKit:Jwt:Authority"] = "http://keycloak:8080/realms/shop",
            ["FunctionalKit:Jwt:Audience"] = "shop-api"
        }, environment: "Production");
        Assert.Contains("uses http, which is only allowed in Development", ex.Message);
    }

    private const string Key = "a-signing-key-that-is-long-enough-1234567890";

    private static async Task<WebApplication> WebApp(Dictionary<string, string?> settings)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddSingleton<CallCounter>();
        builder.Services.AddSingleton<OrderInbox>();
        builder.Services.AddSingleton<FlakyState>();
        builder.AddFunctionalKit();
        builder.Services.AddFunctionalKitAspNetCore();

        var app = builder.Build();
        app.UseFunctionalKit();
        app.MapGet("/me", (HttpContext http) => http.User.FindFirst("sub")?.Value ?? http.User.Identity?.Name)
            .RequireAuthorization();
        app.MapPost("/login", (JwtTokenIssuer tokens) => tokens.CreateToken("alice", roles: ["admin"]));
        await app.StartAsync();
        return app;
    }

    [Theory]
    [InlineData("FunctionalKit:Jwt:SigningKey")]
    [InlineData("Jwt:Key")]
    public async Task Signing_key_alone_turns_on_jwt_and_issued_tokens_are_accepted(string keySetting)
    {
        await using var app = await WebApp(new()
        {
            [keySetting] = Key,
            ["FunctionalKit:Jwt:Issuer"] = "shop",
            ["FunctionalKit:Jwt:Audience"] = "shop-api"
        });
        var client = app.GetTestClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/me")).StatusCode);

        var token = (await client.PostAsync("/login", null).ContinueWith(t => t.Result.Content.ReadAsStringAsync())).Result.Trim('"');
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.GetAsync("/me");
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        Assert.Equal("alice", await response.Content.ReadAsStringAsync());
        Assert.Equal("signing key", app.Services.GetRequiredService<FunctionalKitSetup>().Modules["jwt"]);
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        await using var app = await WebApp(new() { ["FunctionalKit:Jwt:SigningKey"] = Key });
        var other = new JwtTokenIssuer(new JwtOptions { SigningKey = Key.ToUpperInvariant() });
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", other.CreateToken("mallory"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/me")).StatusCode);
    }

    [Fact]
    public async Task Standard_bearer_section_from_dotnet_user_jwts_is_used()
    {
        await using var app = await WebApp(new()
        {
            ["Authentication:Schemes:Bearer:ValidAudiences:0"] = "http://localhost:5000",
            ["Authentication:Schemes:Bearer:ValidIssuer"] = "dotnet-user-jwts"
        });

        Assert.Equal("bearer from Authentication:Schemes:Bearer", app.Services.GetRequiredService<FunctionalKitSetup>().Modules["jwt"]);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.GetTestClient().GetAsync("/me")).StatusCode);
    }
}
