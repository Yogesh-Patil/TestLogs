using Microsoft.EntityFrameworkCore;

namespace Commerce.Orders.Api.Data;

public sealed class OrdersDbContext(DbContextOptions<OrdersDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var order = modelBuilder.Entity<Order>();
        order.ToTable("Orders");
        order.HasKey(x => x.Id);
        order.Property(x => x.IdempotencyKey).HasMaxLength(64).IsRequired();
        order.Property(x => x.RequestHash).HasMaxLength(64).IsRequired();
        order.Property(x => x.Currency).HasMaxLength(3).IsFixedLength().IsRequired();
        order.Property(x => x.TotalAmount).HasPrecision(18, 2);
        order.Property(x => x.CreatedAtUtc).HasPrecision(3);
        order.HasIndex(x => new { x.UserId, x.IdempotencyKey }).IsUnique();
        order.HasIndex(x => x.CreatedAtUtc);
        order.HasMany(x => x.Items)
            .WithOne()
            .HasForeignKey(item => item.OrderId)
            .OnDelete(DeleteBehavior.Cascade);

        var item = modelBuilder.Entity<OrderItem>();
        item.ToTable("OrderItems");
        item.HasKey(x => x.Id);
        item.Property(x => x.Sku).HasMaxLength(32).IsRequired();
        item.Property(x => x.ProductName).HasMaxLength(160).IsRequired();
        item.Property(x => x.UnitPrice).HasPrecision(18, 2);
        item.Property(x => x.LineTotal).HasPrecision(18, 2);
        item.ToTable(table => table.HasCheckConstraint("CK_OrderItems_Quantity", "[Quantity] > 0"));
    }
}
