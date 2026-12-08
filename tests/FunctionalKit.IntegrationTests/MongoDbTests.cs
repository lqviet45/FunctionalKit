using FunctionalKit.Extensions;
using FunctionalKit.Hosting;
using FunctionalKit.MongoDB;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MongoDB.Driver;

namespace FunctionalKit.IntegrationTests;

[MongoCollection("products")]
public record Product(Guid Id, string Name, decimal Price);

[Collection(MongoDbCollection.Name)]
public class MongoDbTests(MongoDbFixture mongo)
{
    [Fact]
    public async Task Connection_string_alone_gives_a_working_database_and_a_healthy_check()
    {
        using var host = TestHost.Create(new Dictionary<string, string?>
        {
            ["ConnectionStrings:MongoDB"] = mongo.ConnectionString,
            ["FunctionalKit:MongoDB:DatabaseName"] = "fk_it"
        });

        var products = host.Services.GetRequiredService<IMongoDatabase>().GetCollection<Product>();
        Assert.Equal("products", products.CollectionNamespace.CollectionName);

        var product = new Product(Guid.NewGuid(), "Keyboard", 49.90m);
        await products.InsertOneAsync(product);
        var found = await products.Find(p => p.Id == product.Id).SingleAsync();
        Assert.Equal(product, found);

        var report = await host.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync();
        Assert.Equal(HealthStatus.Healthy, report.Entries["mongodb"].Status);
        Assert.StartsWith("fk_it @ ", host.Services.GetRequiredService<FunctionalKitSetup>().Modules["mongodb"]);
    }
}
