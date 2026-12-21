using Commerce.ServiceDefaults;
using Commerce.Users.Api.Data;
using Commerce.Users.Api.Endpoints;
using Commerce.Users.Api.Features;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("UsersDb")
    ?? throw new InvalidOperationException("ConnectionStrings:UsersDb is not configured.");

builder.Services.AddDbContext<UsersDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure(maxRetryCount: 3)));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddCommerceWebDefaults();
builder.Services.AddCommerceObservability(
    builder.Configuration,
    builder.Environment,
    "users",
    ["Commerce.Users"]);

builder.Services.AddScoped<IValidator<CreateUserRequest>, CreateUserRequestValidator>();
builder.Services.AddScoped<CreateUserHandler>();
builder.Services.AddScoped<GetUserHandler>();
builder.Services.AddScoped<ListUsersHandler>();
builder.Services.AddScoped<LookupUserHandler>();
builder.Services.AddHostedService<UsersDatabaseInitializer>();

var app = builder.Build();

app.UseCommerceProblemDetails();
app.UseCommerceCorrelation();
app.UseCommerceDemoFaults("users", builder.Configuration.GetValue("Demo:Enabled", false));

app.MapCommerceHealthEndpoints("users", async cancellationToken =>
{
    using var scope = app.Services.CreateScope();
    return await scope.ServiceProvider.GetRequiredService<UsersDbContext>().Database.CanConnectAsync(cancellationToken);
});

app.MapUserEndpoints();

app.Run();

public partial class Program;
