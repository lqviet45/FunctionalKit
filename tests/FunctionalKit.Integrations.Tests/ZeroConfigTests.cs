using System.Net;
using FunctionalKit.Exceptions;
using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using FunctionalKit.Integrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace FunctionalKit.Integrations.Tests;

/// <summary>Installing the package is enough: AddFunctionalKit() finds integration classes and configured entries.</summary>
public class ZeroConfigTests
{
    private static readonly Dictionary<string, string?> Base = new()
    {
        // OrderLookupClient (in this assembly) has no default base URL, so the app must set one.
        ["FunctionalKit:Integrations:OrderLookup:BaseUrl"] = "https://orders.test"
    };

    private static HostApplicationBuilder Builder(Dictionary<string, string?> settings, FakeHttp? http = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = "Development",
            ApplicationName = "Shop.Api"
        });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddSingleton<FakeSmsSdk>();
        if (http is not null)
            builder.Services.ConfigureHttpClientDefaults(b => b.ConfigurePrimaryHttpMessageHandler(() => http));
        return builder;
    }

    [Fact]
    public async Task AddFunctionalKit_registers_integration_classes_and_configured_entries()
    {
        var http = new FakeHttp { Respond = (_, _) => Task.FromResult(FakeHttp.Json(HttpStatusCode.OK, new { id = "7", total = 2 })) };
        var builder = Builder(new(Base) { ["FunctionalKit:Integrations:Weather:BaseUrl"] = "https://weather.test" }, http);
        builder.AddFunctionalKit();
        using var host = builder.Build();
        await host.StartAsync();

        var setup = host.Services.GetRequiredService<FunctionalKitSetup>();
        Assert.Equal("Momo, OrderLookup, Pay, Sms, Weather", setup.Modules["integrations"]);

        Assert.Equal("7", (await host.Services.GetRequiredService<OrderLookupClient>().CallAsync("7")).Value.Id);
        Assert.IsType<SmsAdapter>(host.Services.GetRequiredService<IIntegration<SmsMessage, string>>());
        Assert.True((await host.Services.GetRequiredKeyedService<IHttpIntegration>("Weather").GetAsync<Order>("now")).IsSuccess);
        Assert.Equal("https://weather.test/now", http.Requests.Last().Request.RequestUri!.ToString());
        await host.StopAsync();
    }

    [Fact]
    public async Task A_class_without_a_base_url_stops_the_host_at_startup()
    {
        var builder = Builder([]);
        builder.AddFunctionalKit();
        using var host = builder.Build();

        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        Assert.Contains("Integration \"OrderLookup\" has no base URL", ex.Message);
    }

    [Fact]
    public void A_configured_entry_with_no_base_url_and_no_class_is_reported_with_the_class_names()
    {
        var ex = Assert.Throws<FunctionalKitConfigurationException>(() =>
            Builder(new(Base) { ["FunctionalKit:Integrations:Mom:Timeout"] = "00:00:05" }).AddFunctionalKit());

        Assert.Contains("FunctionalKit:Integrations:Mom has no BaseUrl, and no integration class is named \"Mom\"", ex.Message);
        Assert.Contains("Momo, OrderLookup, Pay, Sms", ex.Message);
    }

    [Fact]
    public void Typos_and_bad_values_inside_an_integration_are_reported()
    {
        var ex = Assert.Throws<FunctionalKitConfigurationException>(() => Builder(new(Base)
        {
            ["FunctionalKit:Integrations:Pay:BaseUri"] = "https://pay.test",
            ["FunctionalKit:Integrations:Pay:Timeout"] = "soon",
            ["FunctionalKit:Integrations:Pay:Auth:Type"] = "Jwt",
            ["FunctionalKit:Integrations:Pay:CircuitBreaker:FailureRatio"] = "2"
        }).AddFunctionalKit());

        Assert.Contains("FunctionalKit:Integrations:Pay:BaseUri", ex.Message);
        Assert.Contains("FunctionalKit:Integrations:Pay:Timeout = \"soon\"", ex.Message);
        Assert.Contains("FunctionalKit:Integrations:Pay:Auth:Type = \"Jwt\"", ex.Message);
    }

    [Fact]
    public void Range_checks_run_on_configured_values()
    {
        var ex = Assert.Throws<FunctionalKitConfigurationException>(() => Builder(new(Base)
        {
            ["FunctionalKit:Integrations:Pay:BaseUrl"] = "pay.test",
            ["FunctionalKit:Integrations:Pay:CircuitBreaker:FailureRatio"] = "2"
        }).AddFunctionalKit());

        Assert.Contains("FunctionalKit:Integrations:Pay:BaseUrl = \"pay.test\" is not an absolute http(s) URL", ex.Message);
        Assert.Contains("FailureRatio is 2", ex.Message);
    }
}
