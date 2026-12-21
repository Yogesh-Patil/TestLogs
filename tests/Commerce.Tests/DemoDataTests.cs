using Commerce.Contracts;

namespace Commerce.Tests;

public sealed class DemoDataTests
{
    [Fact]
    public void DemoIds_AreStableDeterministicIdentifiers()
    {
        Assert.Equal(Guid.Parse("00000000-0000-4000-8000-409600000001"), DemoIds.User(1));
        Assert.Equal(Guid.Parse("00000000-0000-4000-8000-409600000038"), DemoIds.User(38));
        Assert.Equal(Guid.Parse("00000000-0000-4000-8000-819200000001"), DemoIds.Product(1));
        Assert.Equal(Guid.Parse("00000000-0000-4000-8000-819200000038"), DemoIds.Product(38));
        Assert.NotEqual(DemoIds.User(1), DemoIds.Product(1));
        Assert.NotEqual(DemoIds.User(1), DemoIds.User(2));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void DemoIds_RejectNonPositiveIndexes(int index)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DemoIds.User(index));
        Assert.Throws<ArgumentOutOfRangeException>(() => DemoIds.Product(index));
    }

    [Fact]
    public void DemoCatalog_Contains38UniqueSequentialProducts()
    {
        Assert.Equal(38, DemoCatalog.Products.Count);
        Assert.Equal(
            38,
            DemoCatalog.Products.Select(product => product.Sku).Distinct(StringComparer.Ordinal).Count());

        for (var index = 0; index < DemoCatalog.Products.Count; index++)
        {
            var product = DemoCatalog.Products[index];
            Assert.Equal(index + 1, product.Index);
            Assert.Equal(product, DemoCatalog.Get(product.Index));
            Assert.True(product.Price > 0m);
            Assert.False(string.IsNullOrWhiteSpace(product.Name));
            Assert.False(string.IsNullOrWhiteSpace(product.Category));
        }

        Assert.Equal("KIT-001", DemoCatalog.Get(1).Sku);
        Assert.Equal("LGT-001", DemoCatalog.Get(21).Sku);
        Assert.Equal("ORG-006", DemoCatalog.Get(38).Sku);
    }

    [Theory]
    [InlineData("slow-product")]
    [InlineData("product-error")]
    [InlineData("slow-order")]
    [InlineData("order-error")]
    public void DemoScenario_AcceptsKnownScenarioNames(string scenario)
    {
        Assert.Contains(scenario, DemoScenario.Valid);
        Assert.True(DemoScenario.IsValid(scenario));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("SLOW-ORDER")]
    [InlineData("slow_order")]
    [InlineData("slow-order ")]
    [InlineData("unknown")]
    public void DemoScenario_RejectsUnknownOrMalformedValues(string? scenario)
    {
        Assert.False(DemoScenario.IsValid(scenario));
    }
}
