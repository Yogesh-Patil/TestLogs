using Commerce.Contracts;
using Commerce.Orders.Api.Features;

namespace Commerce.Tests;

public sealed class OrderRequestFingerprintTests
{
    [Fact]
    public void Compute_MatchesStableSha256OfCanonicalRequest()
    {
        var userId = DemoIds.User(1);
        var items = new[]
        {
            new CreateOrderItemRequest(DemoIds.Product(1), 2)
        };

        var hash = OrderRequestFingerprint.Compute(userId, items);

        Assert.Equal("79E265AB87E121C65A6D6ADC00B76261507DB37BDE21B178E26811C14BE92128", hash);
    }

    [Fact]
    public void Compute_IgnoresItemOrdering()
    {
        var userId = DemoIds.User(3);
        var first = new CreateOrderItemRequest(DemoIds.Product(4), 1);
        var second = new CreateOrderItemRequest(DemoIds.Product(9), 3);

        var forward = OrderRequestFingerprint.Compute(userId, [first, second]);
        var reversed = OrderRequestFingerprint.Compute(userId, [second, first]);

        Assert.Equal(forward, reversed);
        Assert.Equal(64, forward.Length);
        Assert.All(forward, character => Assert.True(char.IsAsciiHexDigitUpper(character)));
    }

    [Fact]
    public void Compute_ChangesWithUserProductAndQuantity()
    {
        var userId = DemoIds.User(1);
        var productId = DemoIds.Product(2);
        var baseline = OrderRequestFingerprint.Compute(
            userId,
            [new CreateOrderItemRequest(productId, 1)]);

        var differentUser = OrderRequestFingerprint.Compute(
            DemoIds.User(2),
            [new CreateOrderItemRequest(productId, 1)]);
        var differentProduct = OrderRequestFingerprint.Compute(
            userId,
            [new CreateOrderItemRequest(DemoIds.Product(3), 1)]);
        var differentQuantity = OrderRequestFingerprint.Compute(
            userId,
            [new CreateOrderItemRequest(productId, 2)]);

        Assert.NotEqual(baseline, differentUser);
        Assert.NotEqual(baseline, differentProduct);
        Assert.NotEqual(baseline, differentQuantity);
    }
}
