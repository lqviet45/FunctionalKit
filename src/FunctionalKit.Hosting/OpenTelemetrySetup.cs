using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace FunctionalKit.Hosting;

/// <summary>
/// Default OpenTelemetry setup: traces, metrics and logs from the libraries a FunctionalKit app typically uses,
/// exported over OTLP when an endpoint is configured.
/// </summary>
internal static class OpenTelemetrySetup
{
    /// <summary>Activity sources traced by default. Wildcards are allowed.</summary>
    internal static readonly string[] Sources =
    [
        "FunctionalKit.*",       // messaging and queue spans
        "System.Net.Http",       // HttpClient (built into .NET 9+)
        "RabbitMQ.Client.*",     // RabbitMQ.Client 7 publish/consume
        "Npgsql"                 // PostgreSQL
    ];

    /// <summary>Meters collected by default. All of them are built into .NET or the client libraries.</summary>
    internal static readonly string[] Meters =
    [
        "FunctionalKit.*",
        "Microsoft.AspNetCore.Hosting",
        "Microsoft.AspNetCore.Server.Kestrel",
        "Microsoft.AspNetCore.Routing",
        "Microsoft.AspNetCore.Diagnostics",
        "Microsoft.AspNetCore.RateLimiting",
        "System.Net.Http",
        "System.Net.NameResolution",
        "System.Runtime",
        "Microsoft.EntityFrameworkCore",
        "Npgsql"
    ];

    public static string Add(IServiceCollection services, IConfiguration configuration, string? applicationName,
        FunctionalKitOpenTelemetryOptions options, IEnumerable<string>? extraSources = null,
        IEnumerable<string>? extraMeters = null)
    {
        var serviceName = FirstNonEmpty(options.ServiceName, configuration["OTEL_SERVICE_NAME"], applicationName,
                              Assembly.GetEntryAssembly()?.GetName().Name) ?? "unknown_service";
        var serviceVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString();

        var otel = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName, serviceVersion: serviceVersion))
            .WithTracing(tracing => tracing.AddSource([.. Sources, .. extraSources ?? []]))
            .WithMetrics(metrics => metrics.AddMeter([.. Meters, .. extraMeters ?? []]))
            .WithLogging(configureBuilder: null, configureOptions: logging =>
            {
                logging.IncludeFormattedMessage = true;
                logging.IncludeScopes = true;
            });

        if (!string.IsNullOrWhiteSpace(options.OtlpEndpoint))
        {
            var protocol = string.Equals(configuration["OTEL_EXPORTER_OTLP_PROTOCOL"], "http/protobuf", StringComparison.OrdinalIgnoreCase)
                ? OtlpExportProtocol.HttpProtobuf
                : OtlpExportProtocol.Grpc;
            otel.UseOtlpExporter(protocol, new Uri(options.OtlpEndpoint));
            return $"otlp {options.OtlpEndpoint}";
        }

        var fromEnvironment = configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            // Reads OTEL_EXPORTER_OTLP_ENDPOINT, _PROTOCOL, _HEADERS and the per-signal variants itself.
            otel.UseOtlpExporter();
            return $"otlp {fromEnvironment}";
        }

        return "on (not exported)";
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}
