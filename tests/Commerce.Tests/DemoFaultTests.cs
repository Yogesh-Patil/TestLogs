using System.Diagnostics;
using System.Text.Json;
using Commerce.Contracts;
using Commerce.ServiceDefaults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Commerce.Tests;

public sealed class DemoFaultTests
{
    [Fact]
    public async Task Gateway_ForwardsValidScenarioHeaderAndSetsBaggage_WhenEnabled()
    {
        using var activity = new Activity("gateway-scenario-test").Start();
        await using var services = BuildServices();
        var context = new DefaultHttpContext();
        context.Request.Headers[DemoScenario.Header] = DemoScenario.SlowOrder;

        string? observedHeader = null;
        string? observedBaggage = null;
        var nextCalled = false;
        var builder = new ApplicationBuilder(services);
        builder.UseCommerceDemoScenarioForwarding(true);
        builder.Run(nextContext =>
        {
            nextCalled = true;
            observedHeader = nextContext.Request.Headers[DemoScenario.Header].ToString();
            observedBaggage = TelemetryAttributes.GetBaggage(TelemetryAttributes.DemoScenario);
            return Task.CompletedTask;
        });

        await builder.Build()(context);

        Assert.True(nextCalled);
        Assert.Equal(DemoScenario.SlowOrder, observedHeader);
        Assert.Equal(DemoScenario.SlowOrder, observedBaggage);
    }

    [Theory]
    [InlineData(false, "slow-order")]
    [InlineData(true, "not-a-scenario")]
    [InlineData(true, "")]
    public async Task Gateway_StripsScenarioHeader_WhenDisabledOrInvalid(bool enabled, string incoming)
    {
        using var activity = new Activity("gateway-scenario-test").Start();
        await using var services = BuildServices();
        var context = new DefaultHttpContext();
        context.Request.Headers[DemoScenario.Header] = incoming;

        string? observedHeader = null;
        string? observedBaggage = null;
        var nextCalled = false;
        var builder = new ApplicationBuilder(services);
        builder.UseCommerceDemoScenarioForwarding(enabled);
        builder.Run(nextContext =>
        {
            nextCalled = true;
            observedHeader = nextContext.Request.Headers[DemoScenario.Header].ToString();
            observedBaggage = TelemetryAttributes.GetBaggage(TelemetryAttributes.DemoScenario);
            return Task.CompletedTask;
        });

        await builder.Build()(context);

        Assert.True(nextCalled);
        Assert.Equal(string.Empty, observedHeader);
        Assert.False(context.Request.Headers.ContainsKey(DemoScenario.Header));
        Assert.Null(observedBaggage);
    }

    [Theory]
    [InlineData("orders", "/api/orders", DemoScenario.OrderError)]
    [InlineData("products", "/api/products", DemoScenario.ProductError)]
    [InlineData("products", "/internal/products/lookup", DemoScenario.ProductError)]
    public async Task InjectedError_Returns503ProblemWithoutCallingNext(
        string serviceName,
        string path,
        string scenario)
    {
        using var activity = new Activity("fault-test").Start();
        await using var services = BuildServices();
        var context = CreateContext(path, services, scenario);
        var nextCalled = false;
        var middleware = new DemoFaultMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<DemoFaultMiddleware>.Instance,
            serviceName,
            enabled: true);

        await middleware.InvokeAsync(context);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        Assert.NotNull(context.Response.ContentType);
        Assert.StartsWith("application/problem+json", context.Response.ContentType);

        var body = await ReadBodyAsync(context);
        Assert.Equal("demo_injected_fault", body.GetProperty("code").GetString());
        Assert.Equal("Simulated dependency failure", body.GetProperty("title").GetString());
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, body.GetProperty("status").GetInt32());
        Assert.Equal(activity.TraceId.ToString(), body.GetProperty("traceId").GetString());
        Assert.Contains(scenario, body.GetProperty("detail").GetString() ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InjectedError_CanBeSelectedFromBaggage()
    {
        using var activity = new Activity("fault-test").Start();
        TelemetryAttributes.SetBaggage(TelemetryAttributes.DemoScenario, DemoScenario.OrderError);
        await using var services = BuildServices();
        var context = CreateContext("/api/orders", services, scenario: null);
        var nextCalled = false;
        var middleware = new DemoFaultMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<DemoFaultMiddleware>.Instance,
            "orders",
            enabled: true);

        await middleware.InvokeAsync(context);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);
        var body = await ReadBodyAsync(context);
        Assert.Equal("demo_injected_fault", body.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("orders", "/api/orders", DemoScenario.SlowProduct)]
    [InlineData("products", "/internal/products/lookup", DemoScenario.SlowOrder)]
    [InlineData("orders", "/health", DemoScenario.SlowOrder)]
    [InlineData("users", "/api/users", DemoScenario.OrderError)]
    public async Task ScenariosThatDoNotApply_PassThroughUnchanged(
        string serviceName,
        string path,
        string scenario)
    {
        using var activity = new Activity("fault-test").Start();
        await using var services = BuildServices();
        var context = CreateContext(path, services, scenario);
        var nextCalled = false;
        var middleware = new DemoFaultMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<DemoFaultMiddleware>.Instance,
            serviceName,
            enabled: true);

        await middleware.InvokeAsync(context);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal(0, context.Response.Body.Length);
    }

    [Fact]
    public async Task DisabledMiddleware_PassesThroughInjectedErrorScenario()
    {
        using var activity = new Activity("fault-test").Start();
        await using var services = BuildServices();
        var context = CreateContext("/api/orders", services, DemoScenario.OrderError);
        var nextCalled = false;
        var middleware = new DemoFaultMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<DemoFaultMiddleware>.Instance,
            "orders",
            enabled: false);

        await middleware.InvokeAsync(context);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task SlowOrder_DelaysMatchingRequestBeforeCallingNext()
    {
        using var activity = new Activity("fault-test").Start();
        await using var services = BuildServices();
        var context = CreateContext("/api/orders", services, DemoScenario.SlowOrder);
        var nextCalled = false;
        var middleware = new DemoFaultMiddleware(
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            },
            NullLogger<DemoFaultMiddleware>.Instance,
            "orders",
            enabled: true);
        var stopwatch = Stopwatch.StartNew();

        await middleware.InvokeAsync(context);
        stopwatch.Stop();

        Assert.True(nextCalled);
        Assert.True(
            stopwatch.Elapsed >= TimeSpan.FromMilliseconds(1400),
            $"Expected at least 1400 ms injected delay, observed {stopwatch.Elapsed}.");
    }

    private static ServiceProvider BuildServices() =>
        new ServiceCollection()
            .AddLogging()
            .AddProblemDetails()
            .BuildServiceProvider();

    private static DefaultHttpContext CreateContext(
        string path,
        IServiceProvider services,
        string? scenario)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = path;
        context.RequestServices = services;
        context.Response.Body = new MemoryStream();

        if (scenario is not null)
        {
            context.Request.Headers[DemoScenario.Header] = scenario;
        }

        return context;
    }

    private static async Task<JsonElement> ReadBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        return document.RootElement.Clone();
    }
}
