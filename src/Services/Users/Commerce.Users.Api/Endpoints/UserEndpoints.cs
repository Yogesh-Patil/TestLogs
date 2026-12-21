using System.Diagnostics;
using Commerce.Contracts;
using Commerce.ServiceDefaults;
using Commerce.Users.Api.Features;

namespace Commerce.Users.Api.Endpoints;

public static class UserEndpoints
{
    public static IEndpointRouteBuilder MapUserEndpoints(this IEndpointRouteBuilder app)
    {
        var users = app.MapGroup("/api/users");

        users.MapGet("", async (int? limit, ListUsersHandler handler, CancellationToken cancellationToken) =>
        {
            var users = await handler.HandleAsync(Math.Clamp(limit ?? 50, 1, 200), cancellationToken);
            return Results.Ok(users);
        });

        users.MapGet("/{id:guid}", async (
            Guid id,
            GetUserHandler handler,
            HttpContext context,
            CancellationToken cancellationToken) =>
        {
            var result = await handler.HandleAsync(id, cancellationToken);
            return result switch
            {
                UserFound found => Results.Ok(found.User),
                UserNotFound => ApiProblem.Create(
                    context,
                    StatusCodes.Status404NotFound,
                    "user_not_found",
                    "User not found",
                    $"No user exists with id '{id}'."),
                _ => throw new UnreachableException()
            };
        });

        users.MapPost("", async (
            CreateUserRequest request,
            CreateUserHandler handler,
            HttpContext context,
            CancellationToken cancellationToken) =>
        {
            var result = await handler.HandleAsync(request, cancellationToken);
            return result switch
            {
                UserCreated created => Results.Created($"/api/users/{created.User.Id}", created.User),
                EmailAlreadyExists => ApiProblem.Create(
                    context,
                    StatusCodes.Status409Conflict,
                    "email_already_exists",
                    "Email already registered",
                    "A user with this email address already exists."),
                _ => throw new UnreachableException()
            };
        }).AddEndpointFilter<ValidationFilter<CreateUserRequest>>();

        var internalUsers = app.MapGroup("/internal/users");

        internalUsers.MapPost("/lookup", async (
            UserLookupRequest request,
            LookupUserHandler handler,
            HttpContext context,
            CancellationToken cancellationToken) =>
        {
            var user = await handler.HandleAsync(request.UserId, cancellationToken);
            return user is null
                ? ApiProblem.Create(
                    context,
                    StatusCodes.Status404NotFound,
                    "user_not_found",
                    "User not found",
                    $"No user exists with id '{request.UserId}'.")
                : Results.Ok(user);
        });

        return app;
    }
}
