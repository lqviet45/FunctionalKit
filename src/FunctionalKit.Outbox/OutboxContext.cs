using FunctionalKit.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace FunctionalKit.Outbox;

/// <summary>
/// Decides which DbContext holds the outbox: the one named in settings, or the only one registered. It reads the
/// registrations when first asked, so <c>AddFunctionalKit()</c> and <c>AddFunctionalKitDbContext()</c> can be
/// called in any order.
/// </summary>
public sealed class OutboxContextSelector
{
    private readonly IServiceCollection _services;
    private readonly OutboxOptions _options;
    private readonly Lazy<(Type? Type, string? Problem)> _selection;

    internal OutboxContextSelector(IServiceCollection services, OutboxOptions options)
    {
        _services = services;
        _options = options;
        _selection = new Lazy<(Type?, string?)>(Select);
    }

    /// <summary>The DbContext type that holds the outbox, or null when there is none (the outbox is then off).</summary>
    public Type? ContextType => _selection.Value.Type;

    /// <summary>Why no DbContext could be chosen, with the fix, when the choice is ambiguous or wrong.</summary>
    public string? Problem => _selection.Value.Problem;

    internal bool IsActive => _options.Enabled && ContextType is not null;

    internal bool Selects(Type contextType) => IsActive && ContextType == contextType;

    internal DbContext GetContext(IServiceProvider services) => (DbContext)services.GetRequiredService(ContextType!);

    /// <summary>Throws a <see cref="FunctionalKitConfigurationException"/> when the choice is ambiguous.</summary>
    internal void ThrowIfInvalid()
    {
        if (_options.Enabled && Problem is { } problem)
            throw new FunctionalKitConfigurationException([problem]);
    }

    private (Type?, string?) Select()
    {
        if (_options.DbContextType is { } explicitType)
            return (explicitType, null);

        var candidates = _services
            .Where(d => !d.IsKeyedService && d.ServiceType != typeof(DbContext) && typeof(DbContext).IsAssignableFrom(d.ServiceType))
            .Select(d => d.ServiceType)
            .Distinct()
            .ToList();

        if (!string.IsNullOrWhiteSpace(_options.DbContext))
        {
            var name = _options.DbContext.Trim();
            var match = candidates.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase) ||
                                                       string.Equals(t.FullName, name, StringComparison.OrdinalIgnoreCase));
            return match is not null
                ? (match, null)
                : (null, $"FunctionalKit:Outbox:DbContext is \"{name}\", but no DbContext with that name is registered. " +
                         $"Registered: {Names(candidates)}.\nFix: set it to one of those names, or register the context " +
                         "with AddFunctionalKitDbContext<TContext>().");
        }

        return candidates.Count switch
        {
            0 => (null, null),
            1 => (candidates[0], null),
            _ => (null, $"The outbox needs one DbContext, but {candidates.Count} are registered: {Names(candidates)}.\n" +
                        "Fix: pick one in appsettings.json:\n" +
                        $"  \"FunctionalKit\": {{ \"Outbox\": {{ \"DbContext\": \"{candidates[0].Name}\" }} }}\n" +
                        $"or call builder.Services.AddFunctionalKitOutbox<{candidates[0].Name}>().")
        };
    }

    private static string Names(IEnumerable<Type> types) =>
        types.Any() ? string.Join(", ", types.Select(t => t.Name)) : "none";
}

/// <summary>
/// Adds the outbox tables to the selected DbContext's model, whichever way the context was registered.
/// EF Core applies every <see cref="IDbContextOptionsConfiguration{TContext}"/> when it builds the context's options.
/// </summary>
internal sealed class OutboxDbContextOptionsConfiguration<TContext> : IDbContextOptionsConfiguration<TContext>
    where TContext : DbContext
{
    public void Configure(IServiceProvider serviceProvider, DbContextOptionsBuilder optionsBuilder)
    {
        if (serviceProvider.GetService<OutboxContextSelector>() is { } selector && selector.Selects(typeof(TContext)))
            optionsBuilder.ReplaceService<IModelCustomizer, OutboxModelCustomizer>();
    }
}

/// <summary>
/// Runs the usual model building, then adds <see cref="OutboxMessage"/> and <see cref="InboxMessage"/>.
/// </summary>
internal sealed class OutboxModelCustomizer(ModelCustomizerDependencies dependencies) : ModelCustomizer(dependencies)
{
    public override void Customize(ModelBuilder modelBuilder, DbContext context)
    {
        base.Customize(modelBuilder, context);
        var schema = context.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?
            .ApplicationServiceProvider?.GetService<OutboxOptions>()?.Schema;
        modelBuilder.AddFunctionalKitOutbox(schema);
    }
}
