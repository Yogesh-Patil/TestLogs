using System.Diagnostics;
using Commerce.Orders.Api.Data;
using Commerce.ServiceDefaults;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Orders.Api.Features;

public sealed record OrderFound(OrderDto Order);

public sealed record OrderNotFound;

public union GetOrderResult(OrderFound, OrderNotFound);

public sealed class GetOrderHandler(OrdersDbContext db)
{
    public async Task<GetOrderResult> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        Activity.Current?.SetTag(TelemetryAttributes.OrderId, id);
        TelemetryAttributes.SetBaggage(TelemetryAttributes.OrderId, id.ToString());

        var order = await db.Orders
            .AsNoTracking()
            .Include(candidate => candidate.Items)
            .FirstOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);

        return order is null
            ? new OrderNotFound()
            : new OrderFound(OrderMappings.ToDto(order));
    }
}

public sealed record OrderSummaryDto(
    Guid Id,
    Guid UserId,
    decimal TotalAmount,
    string Currency,
    int ItemCount,
    DateTime CreatedAtUtc);

public sealed record OrderPage(
    IReadOnlyList<OrderSummaryDto> Items,
    int Total,
    int Page,
    int PageSize);

public sealed class ListOrdersHandler(OrdersDbContext db)
{
    public async Task<OrderPage> HandleAsync(
        Guid? userId,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.Orders.AsNoTracking();
        if (userId.HasValue)
        {
            var requestedUserId = userId.Value;
            query = query.Where(order => order.UserId == requestedUserId);
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(order => order.CreatedAtUtc)
            .ThenBy(order => order.Id)
            .Skip((normalizedPage - 1) * normalizedPageSize)
            .Take(normalizedPageSize)
            .Select(order => new OrderSummaryDto(
                order.Id,
                order.UserId,
                order.TotalAmount,
                order.Currency,
                order.Items.Count,
                order.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        return new OrderPage(items, total, normalizedPage, normalizedPageSize);
    }
}

public sealed class IdempotencyKeyFilter : IEndpointFilter
{
    public const string ItemKey = "OrderIdempotencyKey";

    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var header = context.HttpContext.Request.Headers["Idempotency-Key"];
        var key = header.Count == 1 ? header.ToString().Trim() : string.Empty;

        var isValid = key.Length is >= 8 and <= 64 &&
                      key.All(character =>
                          char.IsAsciiLetterOrDigit(character) ||
                          character is '-' or '_' or '.' or ':');

        if (!isValid)
        {
            var errors = new Dictionary<string, string[]>
            {
                ["idempotency-key"] =
                [
                    "Provide a single Idempotency-Key header containing 8 to 64 letters, digits, '-', '_', '.' or ':'."
                ]
            };

            return ApiProblem.Create(
                context.HttpContext,
                StatusCodes.Status400BadRequest,
                "validation_failed",
                "Request validation failed",
                "The Idempotency-Key header is missing or invalid.",
                errors);
        }

        context.HttpContext.Items[ItemKey] = key;
        return await next(context);
    }
}
