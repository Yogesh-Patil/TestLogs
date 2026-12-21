using System.Diagnostics;
using Commerce.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Commerce.ServiceDefaults;

/// <summary>
/// Runs only at the gateway when Demo:Enabled is true. Invalid or disabled scenario
/// headers are stripped so they can never reach services in a normal deployment.
/// </summary>
public static class GatewayScenarioExtensions
{
    public static IApplicationBuilder UseCommerceDemoScenarioForwarding(
        this IApplicationBuilder app,
        bool enabled) =>
        app.Use(async (context, next) =>
        {
            var scenario = context.Request.Headers[DemoScenario.Header].ToString();
            context.Request.Headers.Remove(DemoScenario.Header);

            if (enabled && DemoScenario.IsValid(scenario))
            {
                context.Request.Headers[DemoScenario.Header] = scenario;
                TelemetryAttributes.SetBaggage(TelemetryAttributes.DemoScenario, scenario);
                Activity.Current?.SetTag(TelemetryAttributes.DemoScenario, scenario);
            }

            await next(context);
        });
}

/// <summary>
/// Development-only deterministic faults selected by the forwarded scenario header
/// or propagated baggage. Injected faults are tagged with demo.scenario.
/// </summary>
public sealed class DemoFaultMiddleware(
    RequestDelegate next,
    ILogger<DemoFaultMiddleware> logger,
    string serviceName,
    bool enabled)
{
    private static readonly TimeSpan InjectedDelay = TimeSpan.FromMilliseconds(1500);

    public async Task InvokeAsync(HttpContext context)
    {
        if (!enabled || TelemetryAttributes.IsInfrastructurePath(context.Request.Path))
        {
            await next(context);
            return;
        }

        var scenario = TelemetryAttributes.GetBaggage(TelemetryAttributes.DemoScenario);
        if (string.IsNullOrWhiteSpace(scenario))
        {
            var header = context.Request.Headers[DemoScenario.Header].ToString();
            if (DemoScenario.IsValid(header))
            {
                scenario = header;
                TelemetryAttributes.SetBaggage(TelemetryAttributes.DemoScenario, scenario);
            }
        }

        if (!DemoScenario.IsValid(scenario))
        {
            await next(context);
            return;
        }

        Activity.Current?.SetTag(TelemetryAttributes.DemoScenario, scenario);

        var applies = (serviceName == "products" &&
                       scenario is DemoScenario.SlowProduct or DemoScenario.ProductError &&
                       (context.Request.Path.StartsWithSegments("/api/products") ||
                        context.Request.Path.StartsWithSegments("/internal/products")))
                      || (serviceName == "orders" &&
                          scenario is DemoScenario.SlowOrder or DemoScenario.OrderError &&
                          context.Request.Path.StartsWithSegments("/api/orders"));

        if (!applies)
        {
            await next(context);
            return;
        }

        if (scenario is DemoScenario.ProductError or DemoScenario.OrderError)
        {
            logger.LogWarning(
                "Injecting demo fault {Scenario} into {Method} {Path}",
                scenario,
                context.Request.Method,
                context.Request.Path.Value);

            await ApiProblem.WriteAsync(
                context,
                StatusCodes.Status503ServiceUnavailable,
                "demo_injected_fault",
                "Simulated dependency failure",
                $"The development-only fault scenario '{scenario}' is active.");
            return;
        }

        logger.LogWarning(
            "Injecting demo latency {DelayMs} ms for scenario {Scenario}",
            InjectedDelay.TotalMilliseconds,
            scenario);
        await Task.Delay(InjectedDelay, context.RequestAborted);
        await next(context);
    }
}

public static class DemoFaultApplicationBuilderExtensions
{
    public static IApplicationBuilder UseCommerceDemoFaults(
        this IApplicationBuilder app,
        string serviceName,
        bool enabled) =>
        app.UseMiddleware<DemoFaultMiddleware>(serviceName, enabled);
}
