using Confluent.Kafka;

namespace FunctionalKit.Queue.Kafka;

/// <summary>
/// Kafka settings, read from the <c>FunctionalKit:Kafka</c> section. All optional.
/// </summary>
public sealed class KafkaOptions
{
    /// <summary>Use Kafka for the queue when <c>ConnectionStrings:Kafka</c> is set. Default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Fail at startup when no Kafka connection string is found. Default false.</summary>
    public bool Required { get; set; }

    /// <summary>
    /// Consumer group. Instances of the same application share the group, so each message is handled once.
    /// Default: the application name.
    /// </summary>
    public string? GroupId { get; set; }

    /// <summary>Create missing topics at startup and on first publish, with the broker's defaults. Default true.</summary>
    public bool CreateTopics { get; set; } = true;

    /// <summary>
    /// After the last retry fails, copy the message to <c>{topic}.dead-letter</c> before moving on. Default true.
    /// </summary>
    public bool DeadLetterTopics { get; set; } = true;
}

/// <summary>
/// Connection settings parsed from the connection string: the bootstrap servers, then optional client
/// settings after semicolons, for example
/// <c>broker:9092;security.protocol=SASL_SSL;sasl.mechanism=PLAIN;sasl.username=key;sasl.password=secret</c>.
/// </summary>
public sealed class KafkaConnectionSettings
{
    private KafkaConnectionSettings(string bootstrapServers, IReadOnlyDictionary<string, string> settings)
    {
        BootstrapServers = bootstrapServers;
        Settings = settings;
    }

    /// <summary>Comma-separated host:port list.</summary>
    public string BootstrapServers { get; }

    /// <summary>Extra librdkafka settings from the connection string.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; }

    /// <summary>Parses the connection string. Throws <see cref="FormatException"/> with the reason when it is invalid.</summary>
    public static KafkaConnectionSettings Parse(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var parts = connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var servers = new List<string>();
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in parts)
        {
            var equals = part.IndexOf('=');
            if (equals > 0)
            {
                var key = part[..equals].Trim();
                if (key.Equals("bootstrap.servers", StringComparison.OrdinalIgnoreCase))
                    servers.AddRange(SplitServers(part[(equals + 1)..], settings));
                else
                    settings[key] = part[(equals + 1)..].Trim();
            }
            else
            {
                servers.AddRange(SplitServers(part, settings));
            }
        }

        if (servers.Count == 0)
            throw new FormatException("it names no broker");
        foreach (var server in servers)
        {
            var colon = server.LastIndexOf(':');
            if (colon <= 0 || !ushort.TryParse(server[(colon + 1)..], out var port) || port == 0)
                throw new FormatException($"\"{server}\" is not host:port");
        }

        return new KafkaConnectionSettings(string.Join(",", servers), settings);
    }

    private static readonly string[] Protocols = ["plaintext", "ssl", "sasl_plaintext", "sasl_ssl"];

    private static IEnumerable<string> SplitServers(string value, Dictionary<string, string> settings)
    {
        foreach (var server in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // Accept URL forms such as kafka://host:9092 or PLAINTEXT://host:9092/ (Testcontainers, broker listeners).
            var scheme = server.IndexOf("://", StringComparison.Ordinal);
            if (scheme < 0)
            {
                yield return server;
                continue;
            }

            var protocol = server[..scheme].ToLowerInvariant();
            if (Protocols.Contains(protocol))
                settings.TryAdd("security.protocol", protocol);
            yield return server[(scheme + 3)..].TrimEnd('/');
        }
    }

    /// <summary>Copies the servers and extra settings into a client configuration.</summary>
    public T Apply<T>(T config) where T : ClientConfig
    {
        config.BootstrapServers = BootstrapServers;
        foreach (var (key, value) in Settings)
            config.Set(key, value);
        return config;
    }
}
