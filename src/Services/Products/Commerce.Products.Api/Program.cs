using Commerce.Contracts;
using Commerce.Products.Api.Data;
using Commerce.Products.Api.Endpoints;
using Commerce.Products.Api.Features;
using Commerce.ServiceDefaults;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("ProductsDb")
    ?? throw new InvalidOperationException("ConnectionStrings:ProductsDb is not configured.");

builder.Services.AddDbContext<ProductsDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(maxRetryCount: 3)));

builder.Services.AddCommerceWebDefaults();
builder.Services.AddCommerceObservability(
    builder.Configuration,
    builder.Environment,
    "products",
    ["Commerce.Products"]);

builder.Services.AddScoped<IValidator<ProductLookupRequest>, ProductLookupRequestValidator>();
builder.Services.AddScoped<ListProductsHandler>();
builder.Services.AddScoped<GetProductHandler>();
builder.Services.AddScoped<ListCategoriesHandler>();
builder.Services.AddScoped<LookupProductsHandler>();
builder.Services.AddHostedService<ProductsDatabaseInitializer>();

var app = builder.Build();

app.UseCommerceProblemDetails();
app.UseCommerceCorrelation();
app.UseCommerceDemoFaults("products", builder.Configuration.GetValue("Demo:Enabled", false));

app.MapCommerceHealthEndpoints("products", async cancellationToken =>
{
    using var scope = app.Services.CreateScope();
    return await scope.ServiceProvider.GetRequiredService<ProductsDbContext>().Database.CanConnectAsync(cancellationToken);
});

app.MapProductEndpoints();

app.Run();

public partial class Program;
