using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace FunctionalKit.IntegrationTests;

/// <summary>
/// Builds a host the way an application would: only connection strings, then <c>AddFunctionalKit()</c>.
/// </summary>
internal static class TestHost
{
    public static IHost Create(IDictionary<string, string?> settings, Action<IServiceCollection>? services = null,
        Action<FunctionalKitHostingOptions>? configure = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            ApplicationName = "fk-it"
        });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Services.AddLogging();
        services?.Invoke(builder.Services);
        builder.AddFunctionalKit(configure, typeof(TestHost).Assembly);
        return builder.Build();
    }
}
