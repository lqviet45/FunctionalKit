using FunctionalKit.Data;
using FunctionalKit.Data.Abstraction;
using FunctionalKit.Exceptions;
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
    /// A health check for the database is registered too (turn it off with <c>FunctionalKit:HealthChecks:Enabled=false</c>),
    /// and a missing connection string throws a <see cref="FunctionalKitConfigurationException"/> that says where to add one.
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
        AddHealthCheck<TContext>(services, configuration);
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

        var suggested = string.IsNullOrWhiteSpace(connectionName) ? "Default" : connectionName;
        throw new FunctionalKitConfigurationException(
        [
            $"No connection string found for {typeof(TContext).Name}. Looked for: " +
            string.Join(", ", candidates.Select(name => "ConnectionStrings:" + name)) + ".\n" +
            "Fix: add one to appsettings.json (or appsettings.Development.json), for example for PostgreSQL:\n" +
            $"  \"ConnectionStrings\": {{ \"{suggested}\": \"Host=localhost;Port=5432;Database=app;Username=postgres;Password=postgres\" }}\n" +
            $"or set the environment variable ConnectionStrings__{suggested}=<connection string>.\n" +
            "No database running locally? docker run -d -p 5432:5432 -e POSTGRES_PASSWORD=postgres postgres:17-alpine"
        ]);
    }

    /// <summary>
    /// Adds a health check that opens a connection to the database, named after the context and tagged
    /// "ready" and "database". Skipped when <c>FunctionalKit:HealthChecks:Enabled</c> is false.
    /// </summary>
    private static void AddHealthCheck<TContext>(IServiceCollection services, IConfiguration configuration)
        where TContext : DbContext
    {
        if (string.Equals(configuration["FunctionalKit:HealthChecks:Enabled"], "false", StringComparison.OrdinalIgnoreCase))
            return;
        if (services.Any(d => d.ServiceType == typeof(HealthCheckMarker<TContext>)))
            return;

        services.AddSingleton<HealthCheckMarker<TContext>>();
        services.AddHealthChecks().AddDbContextCheck<TContext>(typeof(TContext).Name, tags: ["ready", "database"]);
    }

    private sealed class HealthCheckMarker<TContext>;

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
