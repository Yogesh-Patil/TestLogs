using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Commerce.ServiceDefaults;

/// <summary>Small startup retry loop so local SQL Server can finish starting slowly.</summary>
public static class DatabaseRetry
{
    public static async Task MigrateAsync(
        DbContext dbContext,
        ILogger logger,
        CancellationToken cancellationToken,
        int maxAttempts = 15)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await dbContext.Database.MigrateAsync(cancellationToken);
                return;
            }
            catch (Exception exception) when (attempt < maxAttempts && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(
                    "Database migration attempt {Attempt}/{MaxAttempts} failed; retrying in 3 seconds: {Reason}",
                    attempt,
                    maxAttempts,
                    exception.Message);
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
            }
        }
    }
}
