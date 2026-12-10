using Confluent.Kafka;
using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using FunctionalKit.Queue.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

[assembly: FunctionalKitModule(typeof(KafkaModule))]
[assembly: FunctionalKit.Configuration.FunctionalKitSettingsSection("Kafka", typeof(KafkaOptions))]

namespace FunctionalKit.Queue.Kafka;

/// <summary>
/// Finds <c>ConnectionStrings:Kafka</c> and uses Kafka for <see cref="IMessageBus"/>, with a "kafka" health check.
/// </summary>
public sealed class KafkaModule : IFunctionalKitModule
{
    /// <summary>Connection string names tried, in order.</summary>
    public static readonly IReadOnlyList<string> ConventionalNames = ["Kafka"];

    private const string Example = "localhost:9092";
    private const string Docker = "docker run -d -p 9092:9092 apache/kafka:4.1.0";

    public string Name => "kafka";

    public string? SectionName => "Kafka";

    public Type? OptionsType => typeof(KafkaOptions);

    public IEnumerable<string> Validate(FunctionalKitModuleContext context)
    {
        var options = context.GetOptions<KafkaOptions>();
        var found = context.FindConnectionString(ConventionalNames);

        if (options.Required && (!options.Enabled || !context.Options.EnableQueue))
        {
            yield return "FunctionalKit:Kafka:Required is true, but Kafka is never used because " +
                         (options.Enabled ? "FunctionalKit:EnableQueue" : "FunctionalKit:Kafka:Enabled") +
                         " is false.\nFix: remove one of the two settings.";
            yield break;
        }

        if (found is null)
        {
            if (options.Required)
                yield return "Kafka is required (FunctionalKit:Kafka:Required = true) but no Kafka connection string was found. " +
                             "Looked for: ConnectionStrings:Kafka.\n" +
                             FunctionalKitConfigurationMessages.ConnectionStringFix("Kafka", Example, Docker);
            yield break;
        }

        if (!options.Enabled || !context.Options.EnableQueue)
            yield break;

        var (name, value) = found.Value;
        string? error = null;
        try
        {
            KafkaConnectionSettings.Parse(value);
        }
        catch (FormatException ex)
        {
            error = ex.Message;
        }

        if (error is not null)
            yield return $"ConnectionStrings:{name} = \"{Redact(value)}\" is not a valid Kafka connection string: {error}.\n" +
                         "Use the bootstrap servers as host:port, separated by commas, then any client settings after semicolons, " +
                         "for example localhost:9092 or broker1:9092,broker2:9092;security.protocol=SASL_SSL;sasl.mechanism=PLAIN;" +
                         "sasl.username=key;sasl.password=secret.\n" +
                         FunctionalKitConfigurationMessages.ConnectionStringFix(name, Example, Docker);

        if (context.Options.UseRabbitMqWhenConfigured &&
            context.FindConnectionString(RabbitMqServiceCollectionExtensions.ConventionalNames) is { } rabbit)
            yield return $"Both ConnectionStrings:{name} (Kafka) and ConnectionStrings:{rabbit.Name} (RabbitMQ) are set, " +
                         "but the queue can only use one of them.\n" +
                         $"Fix: remove one connection string, or set FunctionalKit:UseRabbitMqWhenConfigured=false to use Kafka, " +
                         "or FunctionalKit:Kafka:Enabled=false to use RabbitMQ.";
    }

    public string? Register(FunctionalKitModuleContext context)
    {
        var options = context.GetOptions<KafkaOptions>();
        if (!options.Enabled || !context.Options.EnableQueue ||
            context.FindConnectionString(ConventionalNames) is not { } found)
            return null;

        options.GroupId ??= context.ApplicationName ?? AppDomain.CurrentDomain.FriendlyName;
        context.Services.AddFunctionalKitKafka(found.Value, options);
        context.UseQueueTransport("kafka");
        context.AddHealthCheck("kafka", sp => new KafkaHealthCheck(sp.GetRequiredService<KafkaConnection>()), "kafka");
        context.AddTracingSources(KafkaTransport.ActivitySourceName);

        return $"{KafkaConnectionSettings.Parse(found.Value).BootstrapServers}, group {options.GroupId}";
    }

    private static string Redact(string value) =>
        System.Text.RegularExpressions.Regex.Replace(value, "(password|secret)=[^;]*", "$1=***",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
}

/// <summary>
/// Asks the cluster to describe itself, which needs a working connection to a broker.
/// </summary>
internal sealed class KafkaHealthCheck(KafkaConnection connection) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var cluster = await connection.Admin
                .DescribeClusterAsync(new Confluent.Kafka.Admin.DescribeClusterOptions { RequestTimeout = TimeSpan.FromSeconds(5) })
                .WaitAsync(cancellationToken).ConfigureAwait(false);
            return HealthCheckResult.Healthy($"{cluster.Nodes.Count} broker(s)");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "Kafka is not reachable", ex);
        }
    }
}
