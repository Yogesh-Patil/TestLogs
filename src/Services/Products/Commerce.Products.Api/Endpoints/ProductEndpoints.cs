using System.Diagnostics;
using Commerce.Contracts;
using Commerce.Products.Api.Features;
using Commerce.ServiceDefaults;

namespace Commerce.Products.Api.Endpoints;

public static class ProductEndpoints
{
    public static IEndpointRouteBuilder MapProductEndpoints(this IEndpointRouteBuilder app)
    {
        var products = app.MapGroup("/api/products");

        products.MapGet("", async (
            string? category,
            string? search,
            int? page,
            int? pageSize,
            ListProductsHandler handler,
            CancellationToken cancellationToken) =>
        {
            var result = await handler.HandleAsync(
                category,
                search,
                page ?? 1,
                pageSize ?? 24,
                cancellationToken);
            return Results.Ok(result);
        });

        products.MapGet("/categories", async (
            ListCategoriesHandler handler,
            CancellationToken cancellationToken) =>
            Results.Ok(await handler.HandleAsync(cancellationToken)));

        products.MapGet("/{id:guid}", async (
            Guid id,
            GetProductHandler handler,
            HttpContext context,
            CancellationToken cancellationToken) =>
        {
            var result = await handler.HandleAsync(id, cancellationToken);
            return result switch
            {
                ProductFound found => Results.Ok(found.Product),
                ProductNotFound => ApiProblem.Create(
                    context,
                    StatusCodes.Status404NotFound,
                    "product_not_found",
                    "Product not found",
                    $"No active product exists with id '{id}'."),
                _ => throw new UnreachableException()
            };
        });

        var internalProducts = app.MapGroup("/internal/products");

        internalProducts.MapPost("/lookup", async (
            ProductLookupRequest request,
            LookupProductsHandler handler,
            CancellationToken cancellationToken) =>
            Results.Ok(await handler.HandleAsync(request, cancellationToken)))
            .AddEndpointFilter<ValidationFilter<ProductLookupRequest>>();

        return app;
    }
}
