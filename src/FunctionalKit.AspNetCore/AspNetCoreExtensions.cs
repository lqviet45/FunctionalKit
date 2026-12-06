using System.Text.Json;
using FunctionalKit.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Trace;

namespace FunctionalKit.Extensions;

/// <summary>
/// Wires FunctionalKit into ASP.NET Core.
/// </summary>
public static class AspNetCoreExtensions
{
    private const string HealthSection = "FunctionalKit:HealthChecks:";

    /// <summary>
    /// Adds ProblemDetails, the FunctionalKit exception handler and, when OpenTelemetry is on (see
    /// <c>AddFunctionalKit()</c>), tracing of incoming requests. Health check requests are not traced.
    /// </summary>
    public static IServiceCollection AddFunctionalKitAspNetCore(this IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddExceptionHandler<FunctionalKitExceptionHandler>();

        // Only takes effect when an OpenTelemetry tracer provider is registered (AddFunctionalKit does that).
        services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddAspNetCoreInstrumentation());
        services.AddOptions<AspNetCoreTraceInstrumentationOptions>()
            .Configure<IConfiguration>((options, configuration) =>
            {
                var healthPath = new PathString(HealthPath(configuration));
                var previous = options.Filter;
                options.Filter = context =>
                    !context.Request.Path.StartsWithSegments(healthPath) && (previous?.Invoke(context) ?? true);
            });
        return services;
    }

    /// <summary>
    /// Turns unhandled exceptions into ProblemDetails responses, mapping FunctionalKit exceptions to the right status code,
    /// and serves the registered health checks as JSON:
    /// <list type="bullet">
    /// <item><c>/health</c>: every check;</item>
    /// <item><c>/health/ready</c>: checks tagged "ready" (databases, Redis, RabbitMQ), for readiness probes;</item>
    /// <item><c>/health/live</c>: no checks, answers as long as the process runs, for liveness probes.</item>
    /// </list>
    /// Change the base path with <c>FunctionalKit:HealthChecks:Path</c>, turn the endpoints off with
    /// <c>FunctionalKit:HealthChecks:Enabled=false</c>. Call it early in the pipeline.
    /// </summary>
    public static IApplicationBuilder UseFunctionalKit(this IApplicationBuilder app)
    {
        app.UseExceptionHandler();
        app.UseStatusCodePages();

        var configuration = app.ApplicationServices.GetService<IConfiguration>();
        var enabled = !string.Equals(configuration?[HealthSection + "Enabled"], "false", StringComparison.OrdinalIgnoreCase);
        if (enabled && app.ApplicationServices.GetService<HealthCheckService>() is not null)
        {
            var path = HealthPath(configuration);
            app.UseHealthChecks(path + "/live", new HealthCheckOptions { Predicate = _ => false, ResponseWriter = WriteJson });
            app.UseHealthChecks(path + "/ready", new HealthCheckOptions { Predicate = r => r.Tags.Contains("ready"), ResponseWriter = WriteJson });
            app.UseHealthChecks(path, new HealthCheckOptions { ResponseWriter = WriteJson });
        }

        return app;
    }

    private static string HealthPath(IConfiguration? configuration) =>
        (configuration?[HealthSection + "Path"] is { Length: > 0 } path ? path : "/health").TrimEnd('/');

    /// <summary>
    /// Writes the overall status and each check's status, duration and description. Exceptions are left out:
    /// they can contain host names or credentials, and are logged by the health check service instead.
    /// </summary>
    private static Task WriteJson(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        var body = new
        {
            status = report.Status.ToString(),
            totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 1),
            checks = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => new
                {
                    status = entry.Value.Status.ToString(),
                    durationMs = Math.Round(entry.Value.Duration.TotalMilliseconds, 1),
                    description = entry.Value.Description,
                    tags = entry.Value.Tags
                })
        };
        return context.Response.WriteAsync(JsonSerializer.Serialize(body, JsonOptions));
    }

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
}
