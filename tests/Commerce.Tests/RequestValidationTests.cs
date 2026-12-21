using Commerce.Contracts;
using Commerce.Orders.Api.Features;
using Commerce.Products.Api.Features;
using Commerce.Users.Api.Features;

namespace Commerce.Tests;

public sealed class RequestValidationTests
{
    private static readonly Guid UserId = DemoIds.User(1);
    private static readonly Guid ProductId = DemoIds.Product(1);

    [Fact]
    public void CreateOrder_AcceptsValidRequest()
    {
        var validator = new CreateOrderRequestValidator();
        var request = new CreateOrderRequest(
            UserId,
            [
                new CreateOrderItemRequest(ProductId, 1),
                new CreateOrderItemRequest(DemoIds.Product(2), 99)
            ]);

        var result = validator.Validate(request);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void CreateOrder_RejectsEmptyUser()
    {
        var validator = new CreateOrderRequestValidator();
        var request = new CreateOrderRequest(Guid.Empty, [new CreateOrderItemRequest(ProductId, 1)]);

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == nameof(CreateOrderRequest.UserId));
    }

    [Fact]
    public void CreateOrder_RejectsMissingNullAndEmptyItems()
    {
        var validator = new CreateOrderRequestValidator();

        var nullItems = validator.Validate(new CreateOrderRequest(UserId, null!));
        var emptyItems = validator.Validate(new CreateOrderRequest(UserId, []));

        Assert.False(nullItems.IsValid);
        Assert.Contains(nullItems.Errors, error => error.PropertyName == nameof(CreateOrderRequest.Items));
        Assert.False(emptyItems.IsValid);
        Assert.Contains(emptyItems.Errors, error => error.PropertyName == nameof(CreateOrderRequest.Items));
    }

    [Fact]
    public void CreateOrder_RejectsMoreThan20ItemsAndDuplicateProducts()
    {
        var validator = new CreateOrderRequestValidator();
        var tooMany = Enumerable.Range(0, 21)
            .Select(_ => new CreateOrderItemRequest(Guid.NewGuid(), 1))
            .ToArray();
        var duplicate = new[]
        {
            new CreateOrderItemRequest(ProductId, 1),
            new CreateOrderItemRequest(ProductId, 2)
        };

        var tooManyResult = validator.Validate(new CreateOrderRequest(UserId, tooMany));
        var duplicateResult = validator.Validate(new CreateOrderRequest(UserId, duplicate));

        Assert.False(tooManyResult.IsValid);
        Assert.Contains(tooManyResult.Errors, error =>
            error.PropertyName == nameof(CreateOrderRequest.Items) &&
            error.ErrorMessage.Contains("between 1 and 20", StringComparison.Ordinal));
        Assert.False(duplicateResult.IsValid);
        Assert.Contains(duplicateResult.Errors, error =>
            error.PropertyName == nameof(CreateOrderRequest.Items) &&
            error.ErrorMessage.Contains("Duplicate product ids", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(-5)]
    public void CreateOrder_RejectsOutOfRangeQuantity(int quantity)
    {
        var validator = new CreateOrderRequestValidator();
        var request = new CreateOrderRequest(
            UserId,
            [new CreateOrderItemRequest(ProductId, quantity)]);

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.ErrorMessage.Contains("quantity", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CreateOrder_RejectsEmptyProductId()
    {
        var validator = new CreateOrderRequestValidator();
        var request = new CreateOrderRequest(
            UserId,
            [new CreateOrderItemRequest(Guid.Empty, 1)]);

        var result = validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.ErrorMessage.Contains("productId", StringComparison.Ordinal));
    }

    [Fact]
    public void CreateUser_AcceptsValidRequest()
    {
        var validator = new CreateUserRequestValidator();

        var result = validator.Validate(new CreateUserRequest("Ada Lovelace", "ada@example.test"));

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("", "ada@example.test")]
    [InlineData(" ", "ada@example.test")]
    [InlineData("Ada", "not-an-email")]
    [InlineData("Ada", "")]
    public void CreateUser_RejectsInvalidFields(string name, string email)
    {
        var validator = new CreateUserRequestValidator();

        var result = validator.Validate(new CreateUserRequest(name, email));

        Assert.False(result.IsValid);
    }

    [Fact]
    public void CreateUser_RejectsValuesOverColumnLimits()
    {
        var validator = new CreateUserRequestValidator();
        var longName = validator.Validate(new CreateUserRequest(new string('A', 101), "ada@example.test"));
        var longEmail = validator.Validate(new CreateUserRequest("Ada", $"{new string('a', 250)}@example.test"));

        Assert.False(longName.IsValid);
        Assert.Contains(longName.Errors, error => error.PropertyName == nameof(CreateUserRequest.Name));
        Assert.False(longEmail.IsValid);
        Assert.Contains(longEmail.Errors, error => error.PropertyName == nameof(CreateUserRequest.Email));
    }

    [Fact]
    public void ProductLookup_AcceptsUniqueIdsWithinLimit()
    {
        var validator = new ProductLookupRequestValidator();
        var ids = Enumerable.Range(1, 50).Select(DemoIds.Product).ToArray();

        var result = validator.Validate(new ProductLookupRequest(ids));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ProductLookup_RejectsNullEmptyOversizedAndDuplicateLists()
    {
        var validator = new ProductLookupRequestValidator();
        var tooMany = Enumerable.Range(0, 51).Select(_ => Guid.NewGuid()).ToArray();
        var duplicate = new[] { ProductId, ProductId };

        Assert.False(validator.Validate(new ProductLookupRequest(null!)).IsValid);
        Assert.False(validator.Validate(new ProductLookupRequest([])).IsValid);
        Assert.False(validator.Validate(new ProductLookupRequest(tooMany)).IsValid);

        var duplicateResult = validator.Validate(new ProductLookupRequest(duplicate));
        Assert.False(duplicateResult.IsValid);
        Assert.Contains(duplicateResult.Errors, error => error.ErrorMessage.Contains("unique", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ProductLookup_RejectsEmptyId()
    {
        var validator = new ProductLookupRequestValidator();

        var result = validator.Validate(new ProductLookupRequest([Guid.Empty, ProductId]));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName.Contains("ProductIds", StringComparison.Ordinal));
    }
}
