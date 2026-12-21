using Commerce.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCommerceWebDefaults();
builder.Services.AddCommerceObservability(
    builder.Configuration,
    builder.Environment,
    "gateway",
    []);
builder.Services
    .AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

var app = builder.Build();

app.UseCommerceProblemDetails();
app.UseCommerceCorrelation(new CorrelationOptions(ClearIncomingBaggage: true));
app.UseCommerceDemoScenarioForwarding(builder.Configuration.GetValue("Demo:Enabled", false));

app.MapCommerceHealthEndpoints("gateway");
app.MapReverseProxy();

app.Run();

public partial class Program;
