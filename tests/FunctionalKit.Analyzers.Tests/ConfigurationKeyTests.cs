using FunctionalKit.Analyzers.Configuration;
using static FunctionalKit.Analyzers.Tests.AnalyzerHarness;

namespace FunctionalKit.Analyzers.Tests;

public class ConfigurationKeyTests
{
    // Mentions a Hosting type so the snippet's compilation uses (and so references) FunctionalKit.Hosting.
    private const string Source = """
        class Program
        {
            static FunctionalKit.Hosting.FunctionalKitHostingOptions Options = new();
        }
        """;

    private static Task<IReadOnlyList<Found>> Run(string json, string path = "/app/appsettings.json") =>
        Diagnose(new ConfigurationKeyAnalyzer(), Source, (path, json));

    [Fact]
    public async Task Reports_typos_at_every_level_with_a_suggestion()
    {
        var found = await Run("""
            {
              // comments and trailing commas are allowed, like in .NET configuration
              "Logging": { "LogLevel": { "Default": "Information" } },
              "FunctionalKit": {
                "RequireRedis": true,
                "EnableQeue": false,
                "Behaviors": { "EnableRetri": true, "MaxRetries": 3 },
                "HealthChecks": { "Path": "/healthz", },
              }
            }
            """);

        Assert.Equal(2, found.Count);
        Assert.Equal("FK004", found[0].Id);
        Assert.Equal("\"EnableQeue\"", found[0].Text);
        Assert.Equal(6, found[0].Line);
        Assert.Contains("FunctionalKit:EnableQeue is not a FunctionalKit setting", found[0].Message);
        Assert.Contains("Did you mean FunctionalKit:EnableQueue?", found[0].Message);
        Assert.Contains("Did you mean FunctionalKit:Behaviors:EnableRetry?", found[1].Message);
    }

    [Fact]
    public async Task Keys_are_case_insensitive_and_valid_files_are_quiet()
    {
        var found = await Run("""
            { "functionalkit": { "requireredis": true, "openTelemetry": { "serviceName": "api" } } }
            """, "/app/appsettings.Development.json");
        Assert.Empty(found);
    }

    [Fact]
    public async Task Knows_the_cache_section()
    {
        Assert.Empty(await Run("""
            { "FunctionalKit": { "Cache": { "Memory": { "Enabled": false, "Expiration": "00:00:30" } } } }
            """));

        var found = await Run("""{ "FunctionalKit": { "Cache": { "Memory": { "Enable": false } } } }""");
        Assert.Single(found);
        Assert.Contains("Did you mean FunctionalKit:Cache:Memory:Enabled?", found[0].Message);
    }

    [Fact]
    public async Task Ignores_other_json_files_and_invalid_json()
    {
        Assert.Empty(await Run("""{ "FunctionalKit": { "Nope": 1 } }""", "/app/data.json"));
        Assert.Empty(await Run("""{ "FunctionalKit": { "Nope": """));
    }

    [Fact]
    public async Task Does_nothing_without_functionalkit_hosting()
    {
        var found = await DiagnoseWithoutHosting(new ConfigurationKeyAnalyzer(), "class Program { }",
            ("/app/appsettings.json", """{ "FunctionalKit": { "Nope": 1 } }"""));
        Assert.Empty(found);
    }

    [Fact]
    public async Task Accepts_sections_declared_by_module_packages()
    {
        var found = await Diagnose(new ConfigurationKeyAnalyzer(), """
            [assembly: FunctionalKit.Configuration.FunctionalKitSettingsSection("MongoDB", typeof(MongoOptions))]
            public class MongoOptions { public string? Database { get; set; } }
            """ + Source,
            ("/app/appsettings.json", """{ "FunctionalKit": { "MongoDB": { "Database": "shop", "Databse": "x" } } }"""));

        var d = Assert.Single(found);
        Assert.Contains("FunctionalKit:MongoDB:Databse", d.Message);
        Assert.Contains("Did you mean FunctionalKit:MongoDB:Database?", d.Message);
    }
}
