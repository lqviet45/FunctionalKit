using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using FunctionalKit.MongoDB;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Driver;

[assembly: FunctionalKitModule(typeof(MongoDbModule))]
[assembly: FunctionalKit.Configuration.FunctionalKitSettingsSection("MongoDB", typeof(MongoDbOptions))]

namespace FunctionalKit.MongoDB;

/// <summary>
/// MongoDB settings, read from the <c>FunctionalKit:MongoDB</c> section. All optional.
/// </summary>
public sealed class MongoDbOptions
{
    /// <summary>Set up MongoDB when a connection string is found. Default true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Database used for <see cref="IMongoDatabase"/>. Default: the database in the connection string
    /// (<c>mongodb://host/<b>shop</b></c>), else the application name.
    /// </summary>
    public string? DatabaseName { get; set; }

    /// <summary>Fail at startup when no MongoDB connection string is found. Default false.</summary>
    public bool Required { get; set; }
}

/// <summary>
/// Finds <c>ConnectionStrings:MongoDB</c> (or <c>Mongo</c>) and registers <see cref="IMongoClient"/> and
/// <see cref="IMongoDatabase"/>, a "mongodb" health check and the driver's OpenTelemetry traces.
/// </summary>
public sealed class MongoDbModule : IFunctionalKitModule
{
    /// <summary>Connection string names tried, in order.</summary>
    public static readonly IReadOnlyList<string> ConventionalNames = ["MongoDB", "Mongo"];

    private const string Example = "mongodb://localhost:27017/app";
    private const string Docker = "docker run -d -p 27017:27017 mongo:8";

    public string Name => "mongodb";

    public string? SectionName => "MongoDB";

    public Type? OptionsType => typeof(MongoDbOptions);

    public IEnumerable<string> Validate(FunctionalKitModuleContext context)
    {
        var options = context.GetOptions<MongoDbOptions>();
        var found = context.FindConnectionString(ConventionalNames);

        if (options.Required && !options.Enabled)
        {
            yield return "FunctionalKit:MongoDB:Required is true, but FunctionalKit:MongoDB:Enabled is false, so MongoDB is never used.\n" +
                         "Fix: remove one of the two settings.";
            yield break;
        }

        if (found is null)
        {
            if (options.Required)
                yield return "MongoDB is required (FunctionalKit:MongoDB:Required = true) but no MongoDB connection string was found. " +
                             $"Looked for: {string.Join(", ", ConventionalNames.Select(n => "ConnectionStrings:" + n))}.\n" +
                             FunctionalKitConfigurationMessages.ConnectionStringFix("MongoDB", Example, Docker);
            yield break;
        }

        if (!options.Enabled)
            yield break;

        var (name, value) = found.Value;
        string? error = null;
        try
        {
            _ = MongoUrl.Create(value);
        }
        catch (Exception ex)
        {
            error = ex.Message.TrimEnd('.');
        }

        if (error is not null)
            yield return $"ConnectionStrings:{name} = \"{FunctionalKitConfigurationMessages.RedactUri(value)}\" is not a valid MongoDB connection string: {error}.\n" +
                         "Use mongodb://user:password@host:27017/database (or mongodb+srv://... for Atlas), for example " + Example + ".\n" +
                         FunctionalKitConfigurationMessages.ConnectionStringFix(name, Example, Docker);
        else if (options.DatabaseName is { } db && !IsValidDatabaseName(db))
            yield return $"FunctionalKit:MongoDB:DatabaseName = \"{db}\" is not a valid MongoDB database name: " +
                         "it cannot be empty, longer than 63 characters or contain / \\ . \" $ * < > : | ? or spaces.\n" +
                         FunctionalKitConfigurationMessages.SettingFix("FunctionalKit:MongoDB:DatabaseName", "app");
    }

    public string? Register(FunctionalKitModuleContext context)
    {
        var options = context.GetOptions<MongoDbOptions>();
        if (!options.Enabled || context.FindConnectionString(ConventionalNames) is not { } found)
            return null;

        var database = context.Services.AddFunctionalKitMongoDB(found.Value,
            options.DatabaseName, context.ApplicationName);
        context.AddHealthCheck("mongodb", sp => new MongoDbHealthCheck(sp.GetRequiredService<IMongoClient>()), "mongodb");
        context.AddTracingSources(MongoTelemetry.ActivitySourceName);

        var url = MongoUrl.Create(found.Value);
        return $"{database} @ {string.Join(",", url.Servers.Select(s => $"{s.Host}:{s.Port}"))}";
    }

    internal static bool IsValidDatabaseName(string name) =>
        name.Length is > 0 and <= 63 && name.IndexOfAny(['/', '\\', '.', '"', '$', '*', '<', '>', ':', '|', '?', ' ']) < 0;

    /// <summary>Turns an application name into a valid database name, for example "My.Api" into "My_Api".</summary>
    internal static string DatabaseNameFrom(string? applicationName)
    {
        if (string.IsNullOrWhiteSpace(applicationName))
            return "app";
        var chars = applicationName.Select(c => "/\\.\"$*<>:|? ".Contains(c) ? '_' : c).ToArray();
        var name = new string(chars);
        return name.Length > 63 ? name[..63] : name;
    }
}
