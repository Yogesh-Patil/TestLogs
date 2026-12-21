using System.Security.Cryptography;
using System.Text;
using Commerce.Contracts;
using Commerce.Orders.Api.Data;
using Commerce.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Orders.Api.Data;

public sealed class OrdersDatabaseInitializer(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<OrdersDatabaseInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OrdersDbContext>();
        await DatabaseRetry.MigrateAsync(db, logger, cancellationToken);

        if (!configuration.GetValue("Seed:Enabled", false))
        {
            return;
        }

        if (await db.Orders.AnyAsync(cancellationToken))
        {
            return;
        }

        var faker = new Bogus.Faker("en") { Random = new Bogus.Randomizer(20261223) };
        var now = DateTime.UtcNow;
        var orders = new List<Order>();

        for (var index = 0; index < 120; index++)
        {
            var orderId = Guid.CreateVersion7();
            var chosenProducts = DemoCatalog.Products
                .OrderBy(_ => faker.Random.Int())
                .Take(faker.Random.Int(1, 4))
                .ToList();

            var items = chosenProducts.Select(demo =>
            {
                var quantity = faker.Random.Int(1, 3);
                return new OrderItem
                {
                    Id = Guid.CreateVersion7(),
                    OrderId = orderId,
                    ProductId = DemoIds.Product(demo.Index),
                    Sku = demo.Sku,
                    ProductName = demo.Name,
                    UnitPrice = demo.Price,
                    Quantity = quantity,
                    LineTotal = decimal.Round(demo.Price * quantity, 2, MidpointRounding.AwayFromZero)
                };
            }).ToList();

            var idempotencyKey = $"seed-{index:D4}-{faker.Random.AlphaNumeric(12)}";

            orders.Add(new Order
            {
                Id = orderId,
                UserId = DemoIds.User(faker.Random.Int(1, 25)),
                IdempotencyKey = idempotencyKey,
                RequestHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey))),
                TotalAmount = items.Sum(item => item.LineTotal),
                Currency = "USD",
                CreatedAtUtc = now.AddMinutes(-faker.Random.Int(5, 60 * 24 * 30)),
                Items = items
            });
        }

        db.Orders.AddRange(orders);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seeded {OrderCount} historical orders", orders.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
