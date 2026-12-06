using System.Diagnostics;

namespace FunctionalKit.Core.Messaging;

/// <summary>
/// Tracing for the messenger: one span per query, command and notification, named after the request type.
/// Listen to <see cref="ActivitySourceName"/> (FunctionalKit.Hosting does this when OpenTelemetry is on).
/// </summary>
public static class MessagingDiagnostics
{
    /// <summary>Name of the <see cref="ActivitySource"/> used by <see cref="Messenger"/>.</summary>
    public const string ActivitySourceName = "FunctionalKit.Messaging";

    internal static readonly ActivitySource Source = new(ActivitySourceName,
        typeof(MessagingDiagnostics).Assembly.GetName().Version?.ToString());

    internal static Task<T> Trace<T>(string kind, Type requestType, Func<Task<T>> run)
    {
        if (!Source.HasListeners())
            return run();
        return TraceAsync(kind, requestType, run);
    }

    private static async Task<T> TraceAsync<T>(string kind, Type requestType, Func<Task<T>> run)
    {
        using var activity = Source.StartActivity($"{kind} {requestType.Name}");
        activity?.SetTag("functionalkit.request.kind", kind);
        activity?.SetTag("functionalkit.request.type", requestType.FullName);
        try
        {
            return await run().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            activity?.AddException(ex);
            throw;
        }
    }
}
