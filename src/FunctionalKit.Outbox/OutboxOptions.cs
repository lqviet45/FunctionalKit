namespace FunctionalKit.Outbox;

/// <summary>
/// Outbox settings, bound from <c>FunctionalKit:Outbox</c>. Every value has a default.
/// </summary>
public sealed class OutboxOptions
{
    /// <summary>Turns the outbox off while the package stays installed. Default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Name of the DbContext that holds the outbox, for example <c>AppDbContext</c>. Needed only when the application
    /// registers more than one DbContext.
    /// </summary>
    public string? DbContext { get; set; }

    /// <summary>Set in code by <c>AddFunctionalKitOutbox&lt;TContext&gt;()</c>.</summary>
    internal Type? DbContextType { get; set; }

    /// <summary>Database schema of the two tables, or null for the default schema.</summary>
    public string? Schema { get; set; }

    /// <summary>How often the dispatcher looks for messages when nothing woke it up. Default 1 second.</summary>
    public TimeSpan PollingInterval { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Messages sent per round. Default 100.</summary>
    public int BatchSize { get; set; } = 100;

    /// <summary>Attempts to send a message before it is left in the table as failed. Default 10.</summary>
    public int MaxAttempts { get; set; } = 10;

    /// <summary>Wait after the first failed send; it doubles after each failure, up to 5 minutes. Default 5 seconds.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How long a dispatcher holds the messages it picked before another instance may take them. Default 30 seconds.</summary>
    public TimeSpan LockTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How long sent messages and inbox records are kept. Default 7 days.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);

    /// <summary>How often old rows are deleted. Default 1 hour.</summary>
    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Skip messages a consumer already handled, by message id. Default true.</summary>
    public bool Inbox { get; set; } = true;

    /// <summary>The health check reports Degraded when a message has waited longer than this. Default 5 minutes.</summary>
    public TimeSpan MaxPendingAge { get; set; } = TimeSpan.FromMinutes(5);
}

/// <summary>
/// Turns the inbox off for one consumer: it then runs again when the same message is delivered twice.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SkipInboxAttribute : Attribute;
