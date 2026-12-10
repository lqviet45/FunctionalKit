using FunctionalKit.MongoDB;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;

namespace FunctionalKit.Extensions;

/// <summary>
/// Registers MongoDB without <c>AddFunctionalKit()</c>. With FunctionalKit.Hosting none of this is needed:
/// setting <c>ConnectionStrings:MongoDB</c> is enough.
/// </summary>
public static class MongoDbServiceCollectionExtensions
{
    /// <summary>
    /// Registers one <see cref="IMongoClient"/> (thread safe, meant to live for the whole application) and the
    /// <see cref="IMongoDatabase"/> named in the connection string, else <paramref name="databaseName"/>, else
    /// the application name. Returns the database name used.
    /// </summary>
    public static string AddFunctionalKitMongoDB(this IServiceCollection services, string connectionString,
        string? databaseName = null, string? applicationName = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var url = MongoUrl.Create(connectionString);
        RegisterDefaults();
        var database = databaseName ?? url.DatabaseName ?? MongoDbModule.DatabaseNameFrom(applicationName);

        services.TryAddSingleton<IMongoClient>(_ =>
        {
            var settings = MongoClientSettings.FromUrl(url);
            settings.ApplicationName ??= applicationName;
            return new MongoClient(settings);
        });
        services.TryAddSingleton(sp => sp.GetRequiredService<IMongoClient>().GetDatabase(database));
        return database;
    }

    private static int _defaultsRegistered;

    /// <summary>
    /// Sensible serialization defaults, registered once per process and only where the application has not chosen:
    /// Guids stored as standard UUIDs (the driver refuses to store a Guid until a format is picked), and fields
    /// in the database that the C# type does not have are ignored instead of failing the read.
    /// </summary>
    private static void RegisterDefaults()
    {
        if (Interlocked.Exchange(ref _defaultsRegistered, 1) == 1)
            return;
        BsonSerializer.TryRegisterSerializer(new GuidSerializer(GuidRepresentation.Standard));
        ConventionRegistry.Register("FunctionalKit", new ConventionPack { new IgnoreExtraElementsConvention(true) }, _ => true);
    }

    /// <summary>
    /// The collection for <typeparamref name="TDocument"/>, named after the type unless
    /// <see cref="MongoCollectionAttribute"/> says otherwise.
    /// </summary>
    public static IMongoCollection<TDocument> GetCollection<TDocument>(this IMongoDatabase database) =>
        database.GetCollection<TDocument>(MongoCollectionAttribute.NameFor(typeof(TDocument)));
}
