using System.Diagnostics;
using Commerce.Orders.Api.Features;
using Commerce.ServiceDefaults;

namespace Commerce.Orders.Api.Endpoints;

public static class OrderEndpoints
{
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var orders = app.MapGroup("/api/orders");

        orders.MapPost("", async (
            CreateOrderRequest request,
            CreateOrderHandler handler,
            HttpContext context,
            CancellationToken cancellationToken) =>
        {
            var idempotencyKey = context.Items[IdempotencyKeyFilter.ItemKey] as string
                ?? throw new InvalidOperationException("The Idempotency-Key filter did not run.");

            var result = await handler.HandleAsync(request, idempotencyKey, cancellationToken);

            return result switch
            {
                OrderCreated created => Results.Created($"/api/orders/{created.Order.Id}", created.Order),
                ExistingOrder existing => Results.Ok(existing.Order),
                UserNotFound => ApiProblem.Create(
                    context,
                    StatusCodes.Status404NotFound,
                    "user_not_found",
                    "User not found",
                    "The user referenced by this order does not exist."),
                ProductUnavailable unavailable => ApiProblem.Create(
                    context,
                    StatusCodes.Status422UnprocessableEntity,
                    "product_unavailable",
                    "One or more products are unavailable",
                    $"Missing or inactive product ids: {string.Join(", ", unavailable.ProductIds)}."),
                DependencyUnavailable dependency => ApiProblem.Create(
                    context,
                    StatusCodes.Status503ServiceUnavailable,
                    "dependency_unavailable",
                    "Dependency unavailable",
                    $"The {dependency.Dependency} service could not complete the request ({dependency.Reason})."),
                IdempotencyConflict => ApiProblem.Create(
                    context,
                    StatusCodes.Status409Conflict,
                    "idempotency_conflict",
                    "Idempotency key conflict",
                    "This Idempotency-Key was already used with a different order payload."),
                _ => throw new UnreachableException()
            };
        })
        .AddEndpointFilter<ValidationFilter<CreateOrderRequest>>()
        .AddEndpointFilter<IdempotencyKeyFilter>();

        orders.MapGet("/{id:guid}", async (
            Guid id,
            GetOrderHandler handler,
            HttpContext context,
            CancellationToken cancellationToken) =>
        {
            var result = await handler.HandleAsync(id, cancellationToken);
            return result switch
            {
                OrderFound found => Results.Ok(found.Order),
                OrderNotFound => ApiProblem.Create(
                    context,
                    StatusCodes.Status404NotFound,
                    "order_not_found",
                    "Order not found",
                    $"No order exists with id '{id}'."),
                _ => throw new UnreachableException()
            };
        });

        orders.MapGet("", async (
            Guid? userId,
            int? page,
            int? pageSize,
            ListOrdersHandler handler,
            CancellationToken cancellationToken) =>
        {
            if (userId.HasValue)
            {
                Activity.Current?.SetTag(TelemetryAttributes.UserId, userId.Value);
            }

            var result = await handler.HandleAsync(userId, page ?? 1, pageSize ?? 20, cancellationToken);
            return Results.Ok(result);
        });

        return app;
    }
}
