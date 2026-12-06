using FunctionalKit.Data.Abstraction;
using FunctionalKit.Extensions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FunctionalKit.Tests;

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public class ShopDbContext(DbContextOptions<ShopDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
}

public class EntityFrameworkTests
{
    [Fact]
    public async Task DbContext_is_registered_from_a_conventional_connection_string()
    {
        await using var keepAlive = new SqliteConnection("Data Source=shop;Mode=Memory;Cache=Shared");
        await keepAlive.OpenAsync();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Shop"] = "Data Source=shop;Mode=Memory;Cache=Shared"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddFunctionalKitDbContext<ShopDbContext>(configuration, (o, cs) => o.UseSqlite(cs));
        await using var provider = services.BuildServiceProvider();

        await using (var scope = provider.CreateAsyncScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork<ShopDbContext>>();
            await uow.Context.Database.EnsureCreatedAsync();
            uow.Repository<Product, int>().Add(new Product { Name = "Tea" });
            await uow.SaveChangesAsync();

            uow.Dispose();
            // The context belongs to the DI scope, so it must still be usable.
            Assert.Equal(1, await uow.Context.Products.CountAsync());
        }

        await using (var scope = provider.CreateAsyncScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IRepositoryFactory>()
                .CreateRepository<Product, int, ShopDbContext>();
            var found = await repository.GetFirstAsync(p => p.Name == "Tea");
            Assert.True(found.HasValue);
            Assert.True((await repository.GetByIdAsync(999)).IsEmpty);
        }
    }

    [Fact]
    public void Missing_connection_string_names_every_key_tried()
    {
        var configuration = new ConfigurationBuilder().Build();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            FunctionalKitEntityFrameworkExtensions.ResolveConnectionString<ShopDbContext>(configuration));
        Assert.Contains("ShopDbContext, Shop, Default, DefaultConnection, Database", ex.Message);
    }
}
