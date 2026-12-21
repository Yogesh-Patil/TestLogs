using System.Diagnostics;
using Commerce.ServiceDefaults;
using Commerce.Users.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Users.Api.Features;

public sealed record UserFound(UserDto User);

public sealed record UserNotFound;

public union GetUserResult(UserFound, UserNotFound);

public sealed class GetUserHandler(UsersDbContext db)
{
    public async Task<GetUserResult> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        Activity.Current?.SetTag(TelemetryAttributes.UserId, id);

        var user = await db.Users
            .AsNoTracking()
            .Where(candidate => candidate.Id == id)
            .Select(candidate => new UserDto(
                candidate.Id,
                candidate.Name,
                candidate.Email,
                candidate.CreatedAtUtc))
            .FirstOrDefaultAsync(cancellationToken);

        return user is null
            ? new UserNotFound()
            : new UserFound(user);
    }
}

public sealed class ListUsersHandler(UsersDbContext db)
{
    public async Task<IReadOnlyList<UserDto>> HandleAsync(int limit, CancellationToken cancellationToken) =>
        await db.Users
            .AsNoTracking()
            .OrderByDescending(user => user.CreatedAtUtc)
            .Take(limit)
            .Select(user => new UserDto(user.Id, user.Name, user.Email, user.CreatedAtUtc))
            .ToListAsync(cancellationToken);
}

public sealed class LookupUserHandler(UsersDbContext db)
{
    public async Task<Commerce.Contracts.UserLookupResponse?> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        Activity.Current?.SetTag(TelemetryAttributes.UserId, id);

        return await db.Users
            .AsNoTracking()
            .Where(user => user.Id == id)
            .Select(user => new Commerce.Contracts.UserLookupResponse(user.Id, user.Name))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
