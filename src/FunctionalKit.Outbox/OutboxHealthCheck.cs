using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FunctionalKit.Outbox;

/// <summary>
/// Degraded when a message has waited longer than <see cref="OutboxOptions.MaxPendingAge"/> or a message gave up
/// after <see cref="OutboxOptions.MaxAttempts"/>; Unhealthy when the table cannot be read.
/// </summary>
internal sealed class OutboxHealthCheck(IServiceScopeFactory scopeFactory, OutboxContextSelector selector, OutboxOptions options)
    : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!selector.IsActive)
            return HealthCheckResult.Healthy("Outbox off: no DbContext");

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var messages = selector.GetContext(scope.ServiceProvider).Set<OutboxMessage>().AsNoTracking();
            var maxAttempts = options.MaxAttempts;
            var failed = await messages.CountAsync(m => m.SentAt == null && m.Attempts >= maxAttempts, cancellationToken);
            var oldest = await messages.Where(m => m.SentAt == null && m.Attempts < maxAttempts)
                .OrderBy(m => m.CreatedAt).Select(m => (DateTime?)m.CreatedAt).FirstOrDefaultAsync(cancellationToken);
            var age = oldest is { } created ? DateTime.UtcNow - DateTime.SpecifyKind(created, DateTimeKind.Utc) : TimeSpan.Zero;
            var data = new Dictionary<string, object> { ["failed"] = failed, ["oldestPendingSeconds"] = (int)age.TotalSeconds };

            if (failed > 0)
                return HealthCheckResult.Degraded($"{failed} outbox message(s) failed {maxAttempts} times", data: data);
            if (age > options.MaxPendingAge)
                return HealthCheckResult.Degraded($"Oldest outbox message has waited {age:g}", data: data);
            return HealthCheckResult.Healthy(data: data);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return new HealthCheckResult(context.Registration.FailureStatus,
                $"Cannot read {OutboxMessage.TableName}; was the migration applied?", ex);
        }
    }
}
