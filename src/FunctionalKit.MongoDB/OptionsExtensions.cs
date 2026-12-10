using FunctionalKit.MongoDB;

namespace FunctionalKit.Hosting;

/// <summary>
/// <c>builder.AddFunctionalKit(o =&gt; o.MongoDB(m =&gt; m.DatabaseName = "shop"))</c>
/// </summary>
public static class MongoDbHostingOptionsExtensions
{
    /// <summary>Changes the MongoDB settings in code, after the <c>FunctionalKit:MongoDB</c> section is read.</summary>
    public static FunctionalKitHostingOptions MongoDB(this FunctionalKitHostingOptions options, Action<MongoDbOptions> configure)
    {
        configure(options.Module<MongoDbOptions>());
        return options;
    }
}
