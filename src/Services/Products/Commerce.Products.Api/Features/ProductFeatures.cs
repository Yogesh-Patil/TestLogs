using System.Diagnostics;
using Commerce.Contracts;
using Commerce.Products.Api.Data;
using Commerce.ServiceDefaults;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Products.Api.Features;

public sealed record ProductDto(
    Guid Id,
    string Sku,
    string Name,
    string Category,
    decimal Price,
    int StockQuantity);

public sealed record ProductPage(
    IReadOnlyList<ProductDto> Items,
    int Total,
    int Page,
    int PageSize);

public sealed record ProductFound(ProductDto Product);

public sealed record ProductNotFound;

public union GetProductResult(ProductFound, ProductNotFound);

public sealed class ProductLookupRequestValidator : AbstractValidator<ProductLookupRequest>
{
    public ProductLookupRequestValidator()
    {
        RuleFor(request => request.ProductIds)
            .NotNull()
            .WithMessage("productIds is required.");

        RuleFor(request => request.ProductIds)
            .Must(ids => ids is null || ids.Count is > 0 and <= 50)
            .WithMessage("Provide between 1 and 50 product ids.");

        RuleFor(request => request.ProductIds)
            .Must(ids => ids is null || ids.Distinct().Count() == ids.Count)
            .WithMessage("Product ids must be unique.");

        RuleForEach(request => request.ProductIds)
            .NotEmpty();
    }
}

public sealed class ListProductsHandler(ProductsDbContext db)
{
    public async Task<ProductPage> HandleAsync(
        string? category,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var normalizedPage = Math.Max(1, page);
        var normalizedPageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.Products.AsNoTracking().Where(product => product.IsActive);

        if (!string.IsNullOrWhiteSpace(category))
        {
            var requestedCategory = category.Trim();
            query = query.Where(product => product.Category == requestedCategory);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(product => product.Name.Contains(term) || product.Sku.Contains(term));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(product => product.Category)
            .ThenBy(product => product.Name)
            .Skip((normalizedPage - 1) * normalizedPageSize)
            .Take(normalizedPageSize)
            .Select(product => new ProductDto(
                product.Id,
                product.Sku,
                product.Name,
                product.Category,
                product.Price,
                product.StockQuantity))
            .ToListAsync(cancellationToken);

        return new ProductPage(items, total, normalizedPage, normalizedPageSize);
    }
}

public sealed class GetProductHandler(ProductsDbContext db)
{
    public async Task<GetProductResult> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        Activity.Current?.SetTag(TelemetryAttributes.ProductId, id);
        TelemetryAttributes.SetBaggage(TelemetryAttributes.ProductId, id.ToString());

        var product = await db.Products
            .AsNoTracking()
            .Where(candidate => candidate.Id == id && candidate.IsActive)
            .Select(candidate => new ProductDto(
                candidate.Id,
                candidate.Sku,
                candidate.Name,
                candidate.Category,
                candidate.Price,
                candidate.StockQuantity))
            .FirstOrDefaultAsync(cancellationToken);

        return product is null ? new ProductNotFound() : new ProductFound(product);
    }
}

public sealed class ListCategoriesHandler(ProductsDbContext db)
{
    public async Task<IReadOnlyList<string>> HandleAsync(CancellationToken cancellationToken) =>
        await db.Products
            .AsNoTracking()
            .Where(product => product.IsActive)
            .Select(product => product.Category)
            .Distinct()
            .OrderBy(category => category)
            .ToListAsync(cancellationToken);
}

public sealed class LookupProductsHandler(ProductsDbContext db)
{
    public async Task<ProductLookupResponse> HandleAsync(
        ProductLookupRequest request,
        CancellationToken cancellationToken)
    {
        Activity.Current?.SetTag("app.product.lookup_requested_count", request.ProductIds.Count);

        var requestedIds = request.ProductIds;
        var products = await db.Products
            .AsNoTracking()
            .Where(product => requestedIds.Contains(product.Id))
            .Select(product => new ProductLookupItem(
                product.Id,
                product.Sku,
                product.Name,
                product.Category,
                product.Price,
                product.IsActive))
            .ToListAsync(cancellationToken);

        Activity.Current?.SetTag("app.product.lookup_found_count", products.Count);
        return new ProductLookupResponse(products);
    }
}
