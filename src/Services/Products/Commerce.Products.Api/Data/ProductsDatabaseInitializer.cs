using Commerce.Contracts;
using Commerce.Products.Api.Data;
using Commerce.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Products.Api.Data;

public sealed class ProductsDatabaseInitializer(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ProductsDatabaseInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ProductsDbContext>();
        await DatabaseRetry.MigrateAsync(db, logger, cancellationToken);

        if (!configuration.GetValue("Seed:Enabled", false))
        {
            return;
        }

        if (await db.Products.AnyAsync(cancellationToken))
        {
            return;
        }

        var now = DateTime.UtcNow;
        var faker = new Bogus.Faker("en") { Random = new Bogus.Randomizer(20261222) };
        var products = DemoCatalog.Products
            .Select(item => new Product
            {
                Id = DemoIds.Product(item.Index),
                Sku = item.Sku,
                Name = item.Name,
                Category = item.Category,
                Price = item.Price,
                StockQuantity = faker.Random.Int(12, 180),
                IsActive = true,
                CreatedAtUtc = now.AddDays(-faker.Random.Int(30, 400)).Date
            })
            .ToList();

        db.Products.AddRange(products);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seeded {ProductCount} home-utility products", products.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
