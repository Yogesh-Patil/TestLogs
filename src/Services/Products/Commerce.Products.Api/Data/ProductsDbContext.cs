using Microsoft.EntityFrameworkCore;

namespace Commerce.Products.Api.Data;

public sealed class ProductsDbContext(DbContextOptions<ProductsDbContext> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var product = modelBuilder.Entity<Product>();
        product.ToTable("Products");
        product.HasKey(x => x.Id);
        product.Property(x => x.Sku).HasMaxLength(32).IsRequired();
        product.Property(x => x.Name).HasMaxLength(160).IsRequired();
        product.Property(x => x.Category).HasMaxLength(64).IsRequired();
        product.Property(x => x.Price).HasPrecision(18, 2);
        product.Property(x => x.StockQuantity).HasDefaultValue(0);
        product.Property(x => x.IsActive).HasDefaultValue(true);
        product.Property(x => x.CreatedAtUtc).HasPrecision(3);
        product.HasIndex(x => x.Sku).IsUnique();
        product.HasIndex(x => x.Category);
        product.HasIndex(x => x.Name);
    }
}
