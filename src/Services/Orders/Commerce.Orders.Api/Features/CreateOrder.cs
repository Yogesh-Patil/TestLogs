using System.Diagnostics;
using System.Text.Json;
using Commerce.Contracts;
using Commerce.Orders.Api.Clients;
using Commerce.Orders.Api.Data;
using Commerce.ServiceDefaults;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Orders.Api.Features;

public sealed record CreateOrderRequest(Guid UserId, IReadOnlyList<CreateOrderItemRequest> Items);

public sealed record CreateOrderItemRequest(Guid ProductId, int Quantity);

public sealed record OrderItemDto(
    Guid ProductId,
    string Sku,
    string ProductName,
    decimal UnitPrice,
    int Quantity,
    decimal LineTotal);

public sealed record OrderDto(
    Guid Id,
    Guid UserId,
    decimal TotalAmount,
    string Currency,
    DateTime CreatedAtUtc,
    IReadOnlyList<OrderItemDto> Items);

public sealed record OrderCreated(OrderDto Order);

public sealed record ExistingOrder(OrderDto Order);

public sealed record UserNotFound;

public sealed record ProductUnavailable(IReadOnlyList<Guid> ProductIds);

public sealed record DependencyUnavailable(string Dependency, string Reason);

public sealed record IdempotencyConflict;

public union CreateOrderResult(OrderCreated, ExistingOrder, UserNotFound, ProductUnavailable, DependencyUnavailable, IdempotencyConflict);

public sealed class CreateOrderRequestValidator : AbstractValidator<CreateOrderRequest>
{
    public CreateOrderRequestValidator()
    {
        RuleFor(request => request.UserId)
            .NotEmpty()
            .WithMessage("userId must be a non-empty identifier.");

        RuleFor(request => request.Items)
            .NotNull()
            .WithMessage("items is required.")
            .Must(items => items is null || items.Count is > 0 and <= 20)
            .WithMessage("An order must contain between 1 and 20 items.")
            .Must(items => items is null || items.Select(item => item.ProductId).Distinct().Count() == items.Count)
            .WithMessage("Duplicate product ids are not allowed; combine quantities into one item.");

        RuleForEach(request => request.Items)
            .ChildRules(item =>
            {
                item.RuleFor(line => line.ProductId)
                    .NotEmpty()
                    .WithMessage("productId must be a non-empty identifier.");
                item.RuleFor(line => line.Quantity)
                    .InclusiveBetween(1, 99)
                    .WithMessage("quantity must be between 1 and 99.");
            });
    }
}

public static class OrderMappings
{
    public static OrderDto ToDto(Order order) =>
        new(
            order.Id,
            order.UserId,
            order.TotalAmount,
            order.Currency,
            order.CreatedAtUtc,
            order.Items
                .OrderBy(item => item.Sku, StringComparer.Ordinal)
                .Select(item => new OrderItemDto(
                    item.ProductId,
                    item.Sku,
                    item.ProductName,
                    item.UnitPrice,
                    item.Quantity,
                    item.LineTotal))
                .ToList());
}

public sealed partial class CreateOrderHandler(
    OrdersDbContext db,
    UserDirectoryClient users,
    ProductCatalogClient products,
    TimeProvider timeProvider,
    OrdersTelemetry metrics,
    ILogger<CreateOrderHandler> logger)
{
    public async Task<CreateOrderResult> HandleAsync(
        CreateOrderRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        using var activity = OrdersTelemetry.ActivitySource.StartActivity("CreateOrder", ActivityKind.Internal);
        activity?.SetTag(TelemetryAttributes.UserId, request.UserId);
        activity?.SetTag(TelemetryAttributes.OrderItemCount, request.Items.Count);
        TelemetryAttributes.SetBaggage(TelemetryAttributes.UserId, request.UserId.ToString());

        var result = await ExecuteAsync(request, idempotencyKey, cancellationToken);
        var elapsed = Stopwatch.GetElapsedTime(started);
        var outcome = result switch
        {
            OrderCreated => "created",
            ExistingOrder => "existing",
            UserNotFound => "user_not_found",
            ProductUnavailable => "product_unavailable",
            DependencyUnavailable => "dependency_unavailable",
            IdempotencyConflict => "idempotency_conflict",
            _ => "unknown"
        };

        activity?.SetTag(TelemetryAttributes.Outcome, outcome);

        if (result is DependencyUnavailable dependency)
        {
            activity?.SetTag(TelemetryAttributes.FailureReason, "dependency_unavailable");
            activity?.SetStatus(
                ActivityStatusCode.Error,
                $"Dependency '{dependency.Dependency}' unavailable ({dependency.Reason})");
        }
        else if (result is UserNotFound or ProductUnavailable or IdempotencyConflict)
        {
            activity?.SetTag(TelemetryAttributes.FailureReason, outcome);
        }

        metrics.RecordDuration(elapsed.TotalSeconds, outcome);

        switch (result)
        {
            case OrderCreated:
                metrics.RecordCreated();
                break;
            case UserNotFound:
            case ProductUnavailable:
            case DependencyUnavailable:
            case IdempotencyConflict:
                metrics.RecordRejected(outcome);
                break;
        }

        return result;
    }

    private async Task<CreateOrderResult> ExecuteAsync(
        CreateOrderRequest request,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var fingerprint = OrderRequestFingerprint.Compute(request.UserId, request.Items);

        var existing = await FindExistingAsync(request.UserId, idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            MarkOrder(existing.Id);

            if (!string.Equals(existing.RequestHash, fingerprint, StringComparison.Ordinal))
            {
                LogIdempotencyConflict(logger, existing.Id, request.UserId);
                return new IdempotencyConflict();
            }

            LogReplay(logger, existing.Id, request.UserId);
            return new ExistingOrder(OrderMappings.ToDto(existing));
        }

        var orderId = Guid.CreateVersion7();
        MarkOrder(orderId);

        UserLookupResponse? user;
        try
        {
            user = await users.LookupAsync(request.UserId, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return DependencyFailure(orderId, request.UserId, "users", "timeout");
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or InvalidOperationException)
        {
            return DependencyFailure(orderId, request.UserId, "users", "unavailable");
        }

        if (user is null)
        {
            LogUserNotFound(logger, orderId, request.UserId);
            return new UserNotFound();
        }

        ProductLookupResponse catalog;
        try
        {
            catalog = await products.LookupAsync(
                request.Items.Select(item => item.ProductId).ToArray(),
                cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return DependencyFailure(orderId, request.UserId, "products", "timeout");
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or InvalidOperationException)
        {
            return DependencyFailure(orderId, request.UserId, "products", "unavailable");
        }

        var available = catalog.Products
            .Where(product => product.IsActive)
            .GroupBy(product => product.Id)
            .ToDictionary(group => group.Key, group => group.First());

        var missing = request.Items
            .Select(item => item.ProductId)
            .Where(productId => !available.ContainsKey(productId))
            .Distinct()
            .ToList();

        if (missing.Count > 0)
        {
            LogProductUnavailable(logger, orderId, request.UserId, missing.Count);
            return new ProductUnavailable(missing);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var orderItems = new List<OrderItem>(request.Items.Count);

        foreach (var requestedItem in request.Items)
        {
            var product = available[requestedItem.ProductId];
            var lineTotal = decimal.Round(product.UnitPrice * requestedItem.Quantity, 2, MidpointRounding.AwayFromZero);

            orderItems.Add(new OrderItem
            {
                Id = Guid.CreateVersion7(),
                OrderId = orderId,
                ProductId = product.Id,
                Sku = product.Sku,
                ProductName = product.Name,
                UnitPrice = product.UnitPrice,
                Quantity = requestedItem.Quantity,
                LineTotal = lineTotal
            });
        }

        var order = new Order
        {
            Id = orderId,
            UserId = request.UserId,
            IdempotencyKey = idempotencyKey,
            RequestHash = fingerprint,
            TotalAmount = orderItems.Sum(item => item.LineTotal),
            Currency = "USD",
            CreatedAtUtc = now,
            Items = orderItems
        };

        db.Orders.Add(order);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var raced = await FindExistingAsync(request.UserId, idempotencyKey, cancellationToken);
            if (raced is not null)
            {
                MarkOrder(raced.Id);
                return string.Equals(raced.RequestHash, fingerprint, StringComparison.Ordinal)
                    ? new ExistingOrder(OrderMappings.ToDto(raced))
                    : new IdempotencyConflict();
            }

            throw;
        }

        LogCreated(logger, order.Id, request.UserId, orderItems.Count, order.TotalAmount, order.Currency);
        return new OrderCreated(OrderMappings.ToDto(order));
    }

    private static void MarkOrder(Guid orderId)
    {
        Activity.Current?.SetTag(TelemetryAttributes.OrderId, orderId);
        TelemetryAttributes.SetBaggage(TelemetryAttributes.OrderId, orderId.ToString());
    }

    private CreateOrderResult DependencyFailure(Guid orderId, Guid userId, string dependency, string reason)
    {
        LogDependencyUnavailable(logger, orderId, userId, dependency, reason);
        return new DependencyUnavailable(dependency, reason);
    }

    private Task<Order?> FindExistingAsync(Guid userId, string idempotencyKey, CancellationToken cancellationToken) =>
        db.Orders
            .AsNoTracking()
            .Include(order => order.Items)
            .FirstOrDefaultAsync(
                order => order.UserId == userId && order.IdempotencyKey == idempotencyKey,
                cancellationToken);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Information,
        Message = "Order {OrderId} created for user {UserId} with {ItemCount} items totalling {TotalAmount} {Currency}")]
    private static partial void LogCreated(
        ILogger logger,
        Guid orderId,
        Guid userId,
        int itemCount,
        decimal totalAmount,
        string currency);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Information,
        Message = "Order {OrderId} returned for an idempotent replay by user {UserId}")]
    private static partial void LogReplay(ILogger logger, Guid orderId, Guid userId);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Information,
        Message = "Order attempt {OrderId} rejected because user {UserId} was not found")]
    private static partial void LogUserNotFound(ILogger logger, Guid orderId, Guid userId);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Warning,
        Message = "Order attempt {OrderId} rejected: {MissingCount} product(s) unavailable for user {UserId}")]
    private static partial void LogProductUnavailable(ILogger logger, Guid orderId, Guid userId, int missingCount);

    [LoggerMessage(EventId = 2005, Level = LogLevel.Warning,
        Message = "Order attempt {OrderId} could not complete because {Dependency} failed for user {UserId}: {Reason}")]
    private static partial void LogDependencyUnavailable(
        ILogger logger,
        Guid orderId,
        Guid userId,
        string dependency,
        string reason);

    [LoggerMessage(EventId = 2006, Level = LogLevel.Warning,
        Message = "Order attempt {OrderId} conflicted with an existing idempotency key for user {UserId}")]
    private static partial void LogIdempotencyConflict(ILogger logger, Guid orderId, Guid userId);
}
