using RabbitMQ.Client;

namespace FunctionalKit.Queue.RabbitMQ;

/// <summary>
/// Settings for the RabbitMQ transport.
/// </summary>
public sealed class RabbitMqOptions
{
    /// <summary>AMQP URI, for example <c>amqp://guest:guest@localhost:5672</c>.</summary>
    public string ConnectionString { get; set; } = "amqp://guest:guest@localhost:5672";

    /// <summary>Name shown for the connection in the RabbitMQ management UI.</summary>
    public string? ClientName { get; set; }
}

/// <summary>
/// One shared RabbitMQ connection for the application, opened on first use.
/// </summary>
public sealed class RabbitMqConnection : IAsyncDisposable
{
    private readonly RabbitMqOptions _options;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public RabbitMqConnection(RabbitMqOptions options)
    {
        _options = options;
    }

    public async Task<IConnection> GetAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true })
            return _connection;

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_connection is { IsOpen: true })
                return _connection;

            if (_connection is not null)
                await _connection.DisposeAsync().ConfigureAwait(false);

            var factory = new ConnectionFactory
            {
                Uri = new Uri(_options.ConnectionString),
                ClientProvidedName = _options.ClientName ?? AppDomain.CurrentDomain.FriendlyName,
                AutomaticRecoveryEnabled = true
            };
            _connection = await factory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
            await _connection.DisposeAsync().ConfigureAwait(false);
        _lock.Dispose();
    }
}
