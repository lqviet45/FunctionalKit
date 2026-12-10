using System.Reflection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Bson;
using MongoDB.Driver;

namespace FunctionalKit.MongoDB;

/// <summary>
/// Sets the collection name used by <c>database.GetCollection&lt;T&gt;()</c>. Without it, the type's name is used.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class MongoCollectionAttribute(string name) : Attribute
{
    public string Name { get; } = name;

    internal static string NameFor(Type type) => type.GetCustomAttribute<MongoCollectionAttribute>()?.Name ?? type.Name;
}

/// <summary>
/// Runs MongoDB's <c>ping</c> command with the application's client.
/// </summary>
internal sealed class MongoDbHealthCheck(IMongoClient client) : IHealthCheck
{
    private static readonly BsonDocumentCommand<BsonDocument> Ping = new(new BsonDocument("ping", 1));

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            await client.GetDatabase("admin").RunCommandAsync(Ping, cancellationToken: cancellationToken).ConfigureAwait(false);
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
            return HealthCheckResult.Healthy($"MongoDB answered in {elapsed.TotalMilliseconds:0} ms");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "MongoDB is not reachable", ex);
        }
    }
}
