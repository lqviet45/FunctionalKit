using System.Text;
using System.Text.Json;
using FunctionalKit.Queue;
using Microsoft.EntityFrameworkCore;

namespace FunctionalKit.Outbox;

/// <summary>
/// A message waiting in the outbox table (<c>fk_outbox_messages</c>) until the dispatcher sends it.
/// </summary>
public sealed class OutboxMessage
{
    public const string TableName = "fk_outbox_messages";

    /// <summary>The message id, kept when the message is sent.</summary>
    public Guid Id { get; set; }
    public string MessageType { get; set; } = "";
    public string Destination { get; set; } = "";
    /// <summary>The message as JSON.</summary>
    public string Body { get; set; } = "";
    /// <summary>Headers as a JSON object, or null.</summary>
    public string? Headers { get; set; }
    public string? CorrelationId { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Not sent before this time; moved forward after each failed attempt.</summary>
    public DateTime AvailableAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    /// <summary>The dispatcher run that is sending the message.</summary>
    public Guid? LockedBy { get; set; }
    public DateTime? LockedUntil { get; set; }
    /// <summary>When the broker accepted the message; null while it waits.</summary>
    public DateTime? SentAt { get; set; }

    internal static OutboxMessage From(TransportMessage message) => new()
    {
        Id = message.MessageId,
        MessageType = Truncate(message.MessageType, 256),
        Destination = message.Destination,
        Body = Encoding.UTF8.GetString(message.Body.Span),
        Headers = message.Headers.Count == 0 ? null : JsonSerializer.Serialize(message.Headers),
        CorrelationId = message.CorrelationId is { } c ? Truncate(c, 128) : null,
        CreatedAt = message.SentAt,
        AvailableAt = message.SentAt
    };

    internal TransportMessage ToTransportMessage()
    {
        var headers = Headers is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : JsonSerializer.Deserialize<Dictionary<string, string>>(Headers) ?? new Dictionary<string, string>(StringComparer.Ordinal);
        return new TransportMessage
        {
            MessageId = Id,
            Destination = Destination,
            MessageType = MessageType,
            Body = Encoding.UTF8.GetBytes(Body),
            CorrelationId = CorrelationId,
            SentAt = DateTime.SpecifyKind(CreatedAt, DateTimeKind.Utc),
            Headers = headers
        };
    }

    internal static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}

/// <summary>
/// Records that a consumer handled a message (<c>fk_inbox_messages</c>), so a second delivery is skipped.
/// </summary>
public sealed class InboxMessage
{
    public const string TableName = "fk_inbox_messages";

    public Guid MessageId { get; set; }
    /// <summary>The consumer's class name.</summary>
    public string Consumer { get; set; } = "";
    public DateTime ReceivedAt { get; set; }
}

/// <summary>
/// Adds the outbox and inbox tables to a model. With <c>AddFunctionalKit()</c> or <c>AddFunctionalKitOutbox()</c>
/// this happens on its own; call it yourself only from <c>OnModelCreating</c> when the outbox cannot change the
/// context's options, for example with a context pool configured elsewhere.
/// </summary>
public static class OutboxModelBuilderExtensions
{
    public static ModelBuilder AddFunctionalKitOutbox(this ModelBuilder modelBuilder, string? schema = null)
    {
        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.ToTable(OutboxMessage.TableName, schema);
            entity.HasKey(m => m.Id);
            entity.Property(m => m.Id).ValueGeneratedNever();
            entity.Property(m => m.MessageType).HasMaxLength(256).IsRequired();
            entity.Property(m => m.Destination).HasMaxLength(256).IsRequired();
            entity.Property(m => m.Body).IsRequired();
            entity.Property(m => m.CorrelationId).HasMaxLength(128);
            entity.Property(m => m.LastError).HasMaxLength(2000);
            entity.HasIndex(m => new { m.SentAt, m.AvailableAt });
        });
        modelBuilder.Entity<InboxMessage>(entity =>
        {
            entity.ToTable(InboxMessage.TableName, schema);
            entity.HasKey(m => new { m.MessageId, m.Consumer });
            entity.Property(m => m.Consumer).HasMaxLength(256);
            entity.HasIndex(m => m.ReceivedAt);
        });
        return modelBuilder;
    }
}
