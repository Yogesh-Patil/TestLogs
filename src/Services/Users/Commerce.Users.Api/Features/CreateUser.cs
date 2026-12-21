using System.Diagnostics;
using Commerce.ServiceDefaults;
using Commerce.Users.Api.Data;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Users.Api.Features;

public sealed record CreateUserRequest(string Name, string Email);

public sealed record UserDto(Guid Id, string Name, string Email, DateTime CreatedAtUtc);

public sealed record UserCreated(UserDto User);

public sealed record EmailAlreadyExists;

public union CreateUserResult(UserCreated, EmailAlreadyExists);

public sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(100);

        RuleFor(x => x.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);
    }
}

public sealed partial class CreateUserHandler(
    UsersDbContext db,
    TimeProvider timeProvider,
    ILogger<CreateUserHandler> logger)
{
    public async Task<CreateUserResult> HandleAsync(CreateUserRequest request, CancellationToken cancellationToken)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var name = request.Name.Trim();

        if (await db.Users.AnyAsync(user => user.Email == email, cancellationToken))
        {
            LogDuplicate(logger);
            return new EmailAlreadyExists();
        }

        var user = new User
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Email = email,
            CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime
        };

        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (await db.Users.AnyAsync(existing => existing.Email == email, cancellationToken))
            {
                LogDuplicate(logger);
                return new EmailAlreadyExists();
            }

            throw;
        }

        Activity.Current?.SetTag(TelemetryAttributes.UserId, user.Id);
        LogCreated(logger, user.Id);
        return new UserCreated(ToDto(user));
    }

    internal static UserDto ToDto(User user) =>
        new(user.Id, user.Name, user.Email, user.CreatedAtUtc);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information, Message = "User {UserId} created")]
    private static partial void LogCreated(ILogger logger, Guid userId);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Information, Message = "User creation rejected because the email is already registered")]
    private static partial void LogDuplicate(ILogger logger);
}
