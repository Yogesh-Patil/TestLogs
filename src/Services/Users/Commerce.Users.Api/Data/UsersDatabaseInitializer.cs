using Commerce.ServiceDefaults;
using Commerce.Users.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Users.Api.Data;

public sealed class UsersDatabaseInitializer(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<UsersDatabaseInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UsersDbContext>();
        await DatabaseRetry.MigrateAsync(db, logger, cancellationToken);

        if (!configuration.GetValue("Seed:Enabled", false))
        {
            return;
        }

        if (await db.Users.AnyAsync(cancellationToken))
        {
            return;
        }

        var now = DateTime.UtcNow;
        var faker = new Bogus.Faker("en") { Random = new Bogus.Randomizer(20261221) };
        var users = Enumerable.Range(1, 25)
            .Select(index => new User
            {
                Id = Commerce.Contracts.DemoIds.User(index),
                Name = faker.Name.FullName(),
                Email = $"demo.user{index:D2}@example.test",
                CreatedAtUtc = now.AddDays(-faker.Random.Int(5, 220)).Date
            })
            .ToList();

        db.Users.AddRange(users);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seeded {UserCount} demo users", users.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
