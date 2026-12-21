using Commerce.Orders.Api.Clients;
using Commerce.Orders.Api.Data;
using Commerce.Orders.Api.Endpoints;
using Commerce.Orders.Api.Features;
using Commerce.ServiceDefaults;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("OrdersDb")
    ?? throw new InvalidOperationException("ConnectionStrings:OrdersDb is not configured.");

builder.Services.AddDbContext<OrdersDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(maxRetryCount: 3)));

var usersBaseUrl = builder.Configuration["Services:Users:BaseUrl"] ?? "http://localhost:5101";
var productsBaseUrl = builder.Configuration["Services:Products:BaseUrl"] ?? "http://localhost:5102";

builder.Services.AddHttpClient<UserDirectoryClient>(client =>
{
    client.BaseAddress = new Uri(usersBaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(2);
}).AddHttpMessageHandler<RequestIdHandler>();

builder.Services.AddHttpClient<ProductCatalogClient>(client =>
{
    client.BaseAddress = new Uri(productsBaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(2);
}).AddHttpMessageHandler<RequestIdHandler>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<OrdersTelemetry>();
builder.Services.AddCommerceWebDefaults();
builder.Services.AddCommerceObservability(
    builder.Configuration,
    builder.Environment,
    "orders",
    ["Commerce.Orders"],
    ["Commerce.Orders"]);

builder.Services.AddScoped<IValidator<CreateOrderRequest>, CreateOrderRequestValidator>();
builder.Services.AddScoped<CreateOrderHandler>();
builder.Services.AddScoped<GetOrderHandler>();
builder.Services.AddScoped<ListOrdersHandler>();
builder.Services.AddHostedService<OrdersDatabaseInitializer>();

var app = builder.Build();

app.UseCommerceProblemDetails();
app.UseCommerceCorrelation();
app.UseCommerceDemoFaults("orders", builder.Configuration.GetValue("Demo:Enabled", false));

app.MapCommerceHealthEndpoints("orders", async cancellationToken =>
{
    using var scope = app.Services.CreateScope();
    return await scope.ServiceProvider.GetRequiredService<OrdersDbContext>().Database.CanConnectAsync(cancellationToken);
});

app.MapOrderEndpoints();

app.Run();

public partial class Program;
