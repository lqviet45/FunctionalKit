using FunctionalKit.Data;
using FunctionalKit.Data.Abstraction;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace FunctionalKit.Extensions;

/// <summary>
/// Registers FunctionalKit's Entity Framework Core support.
/// </summary>
public static class FunctionalKitEntityFrameworkExtensions
{
    /// <summary>
    /// Registers the repository factory.
    /// </summary>
    public static IServiceCollection AddFunctionalKitRepositories(this IServiceCollection services)
    {
        services.TryAddScoped<IRepositoryFactory, RepositoryFactory>();
        return services;
    }

    /// <summary>
    /// Registers the unit of work for an already registered <typeparamref name="TContext"/>.
    /// </summary>
    public static IServiceCollection AddUnitOfWork<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        services.TryAddScoped<IUnitOfWork<TContext>, UnitOfWork<TContext>>();
        return services;
    }

    /// <summary>
    /// Registers <typeparamref name="TContext"/>, its unit of work and the repository factory in one call.
    /// The connection string is found by convention, so appsettings only needs a <c>ConnectionStrings</c> entry.
    /// Keys tried, in order: <c>ConnectionStrings:{connectionName}</c> when given, then
    /// <c>ConnectionStrings:{ContextName}</c>, <c>ConnectionStrings:{ContextName without "Context"/"DbContext"}</c>,
    /// <c>ConnectionStrings:Default</c>, <c>ConnectionStrings:DefaultConnection</c>, <c>ConnectionStrings:Database</c>.
    /// Environment variables such as <c>ConnectionStrings__Default</c> work as usual.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">Application configuration.</param>
    /// <param name="useProvider">Picks the database provider, for example <c>(o, cs) =&gt; o.UseNpgsql(cs)</c>.</param>
    /// <param name="connectionName">Optional connection string name to try first.</param>
    public static IServiceCollection AddFunctionalKitDbContext<TContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<DbContextOptionsBuilder, string> useProvider,
        string? connectionName = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(useProvider);

        var connectionString = ResolveConnectionString<TContext>(configuration, connectionName);
        services.AddDbContext<TContext>(options => useProvider(options, connectionString));
        services.AddUnitOfWork<TContext>();
        services.AddFunctionalKitRepositories();
        return services;
    }

    /// <summary>
    /// Same as <see cref="AddFunctionalKitDbContext{TContext}(IServiceCollection, IConfiguration, Action{DbContextOptionsBuilder, string}, string?)"/>,
    /// reading configuration from the host builder: <c>builder.AddFunctionalKitDbContext&lt;AppDb&gt;((o, cs) =&gt; o.UseSqlServer(cs));</c>
    /// </summary>
    public static IHostApplicationBuilder AddFunctionalKitDbContext<TContext>(
        this IHostApplicationBuilder builder,
        Action<DbContextOptionsBuilder, string> useProvider,
        string? connectionName = null)
        where TContext : DbContext
    {
        builder.Services.AddFunctionalKitDbContext<TContext>(builder.Configuration, useProvider, connectionName);
        return builder;
    }

    /// <summary>
    /// Finds the connection string for <typeparamref name="TContext"/> using the conventions above.
    /// </summary>
    public static string ResolveConnectionString<TContext>(IConfiguration configuration, string? connectionName = null)
        where TContext : DbContext
    {
        var candidates = ConnectionStringNames(typeof(TContext).Name, connectionName).ToList();
        foreach (var name in candidates)
        {
            var value = configuration.GetConnectionString(name);
            if (!string.IsNullOrWhiteSpace(value))
                return value;
        }

        throw new InvalidOperationException(
            $"No connection string found for {typeof(TContext).Name}. Add one of these to appsettings.json " +
            $"under \"ConnectionStrings\" (or as an environment variable ConnectionStrings__<name>): " +
            string.Join(", ", candidates) + ".");
    }

    private static IEnumerable<string> ConnectionStringNames(string contextName, string? connectionName)
    {
        var names = new List<string>();
        if (!string.IsNullOrWhiteSpace(connectionName)) names.Add(connectionName);
        names.Add(contextName);
        foreach (var suffix in new[] { "DbContext", "Context" })
        {
            if (contextName.Length > suffix.Length && contextName.EndsWith(suffix, StringComparison.Ordinal))
            {
                names.Add(contextName[..^suffix.Length]);
                break;
            }
        }
        names.AddRange(["Default", "DefaultConnection", "Database"]);
        return names.Distinct(StringComparer.OrdinalIgnoreCase);
    }
}
