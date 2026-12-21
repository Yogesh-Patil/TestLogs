using Commerce.Orders.Api.Data;
using Commerce.Products.Api.Data;
using Commerce.Users.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Commerce.Tests;

public sealed class ModelMetadataTests
{
    [Fact]
    public void OrdersModel_DefinesTablesKeysIndexesAndConstraints()
    {
        using var db = new OrdersDbContext(CreateOptions<OrdersDbContext>());
        var order = db.Model.FindEntityType(typeof(Order));
        var orderItem = db.Model.FindEntityType(typeof(OrderItem));

        Assert.NotNull(order);
        Assert.NotNull(orderItem);
        Assert.Equal("Orders", order.GetTableName());
        Assert.Equal("OrderItems", orderItem.GetTableName());
        Assert.Equal(nameof(Order.Id), order.FindPrimaryKey()!.Properties.Single().Name);

        Assert.Equal(64, order.FindProperty(nameof(Order.IdempotencyKey))!.GetMaxLength());
        Assert.Equal(64, order.FindProperty(nameof(Order.RequestHash))!.GetMaxLength());
        Assert.Equal(3, order.FindProperty(nameof(Order.Currency))!.GetMaxLength());
        Assert.Equal(18, order.FindProperty(nameof(Order.TotalAmount))!.GetPrecision());
        Assert.Equal(2, order.FindProperty(nameof(Order.TotalAmount))!.GetScale());
        Assert.Equal(3, order.FindProperty(nameof(Order.CreatedAtUtc))!.GetPrecision());

        var idempotencyIndex = order.GetIndexes().Single(index => index.IsUnique);
        Assert.Equal(
            new[] { nameof(Order.UserId), nameof(Order.IdempotencyKey) },
            idempotencyIndex.Properties.Select(property => property.Name).ToArray());
        Assert.Contains(
            order.GetIndexes(),
            index => index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(Order.CreatedAtUtc) }));

        var foreignKey = orderItem.GetForeignKeys().Single();
        Assert.Equal(typeof(Order), foreignKey.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.Cascade, foreignKey.DeleteBehavior);
        Assert.Equal(nameof(OrderItem.OrderId), foreignKey.Properties.Single().Name);
        Assert.Equal(32, orderItem.FindProperty(nameof(OrderItem.Sku))!.GetMaxLength());
        Assert.Equal(160, orderItem.FindProperty(nameof(OrderItem.ProductName))!.GetMaxLength());
        Assert.Equal(18, orderItem.FindProperty(nameof(OrderItem.UnitPrice))!.GetPrecision());
        Assert.Equal(2, orderItem.FindProperty(nameof(OrderItem.LineTotal))!.GetScale());
    }

    [Fact]
    public void UsersModel_DefinesUniqueEmailAndColumnLimits()
    {
        using var db = new UsersDbContext(CreateOptions<UsersDbContext>());
        var user = db.Model.FindEntityType(typeof(User));

        Assert.NotNull(user);
        Assert.Equal("Users", user.GetTableName());
        Assert.Equal(100, user.FindProperty(nameof(User.Name))!.GetMaxLength());
        Assert.Equal(256, user.FindProperty(nameof(User.Email))!.GetMaxLength());
        Assert.Equal(3, user.FindProperty(nameof(User.CreatedAtUtc))!.GetPrecision());

        var emailIndex = user.GetIndexes().Single(index => index.IsUnique);
        Assert.Equal(nameof(User.Email), emailIndex.Properties.Single().Name);
    }

    [Fact]
    public void ProductsModel_DefinesUniqueSkuLookupIndexesAndDefaults()
    {
        using var db = new ProductsDbContext(CreateOptions<ProductsDbContext>());
        var product = db.Model.FindEntityType(typeof(Product));

        Assert.NotNull(product);
        Assert.Equal("Products", product.GetTableName());
        Assert.Equal(32, product.FindProperty(nameof(Product.Sku))!.GetMaxLength());
        Assert.Equal(160, product.FindProperty(nameof(Product.Name))!.GetMaxLength());
        Assert.Equal(64, product.FindProperty(nameof(Product.Category))!.GetMaxLength());
        Assert.Equal(18, product.FindProperty(nameof(Product.Price))!.GetPrecision());
        Assert.Equal(2, product.FindProperty(nameof(Product.Price))!.GetScale());
        Assert.Equal(0, product.FindProperty(nameof(Product.StockQuantity))!.GetDefaultValue());
        Assert.Equal(true, product.FindProperty(nameof(Product.IsActive))!.GetDefaultValue());

        Assert.Equal(
            nameof(Product.Sku),
            product.GetIndexes().Single(index => index.IsUnique).Properties.Single().Name);
        Assert.Contains(
            product.GetIndexes(),
            index => index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(Product.Category) }));
        Assert.Contains(
            product.GetIndexes(),
            index => index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(Product.Name) }));
    }

    private static DbContextOptions<TContext> CreateOptions<TContext>()
        where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseSqlServer(
                "Server=localhost;Database=ModelOnly;User Id=sa;Password=Not_Used_123!;TrustServerCertificate=True;Encrypt=False")
            .Options;
}
