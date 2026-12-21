using System.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Commerce.ServiceDefaults;

/// <summary>
/// One attribute dictionary shared by all services. Identifiers are trace/log
/// attributes and baggage keys only; they are never used as metric labels.
/// </summary>
public static class TelemetryAttributes
{
    public const string RequestId = "app.request.id";
    public const string UserId = "app.user.id";
    public const string OrderId = "app.order.id";
    public const string ProductId = "app.product.id";
    public const string OrderItemCount = "app.order.item_count";
    public const string Outcome = "app.outcome";
    public const string FailureReason = "app.failure.reason";
    public const string Retryable = "app.retryable";
    public const string DemoScenario = "demo.scenario";

    public const string RequestIdHeader = "X-Request-ID";
    public const string TraceIdHeader = "X-Trace-ID";

    public static readonly string[] BaggageKeys =
    [
        RequestId,
        UserId,
        OrderId,
        ProductId,
        DemoScenario
    ];

    public static bool IsInfrastructurePath(PathString path) =>
        path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/metrics", StringComparison.OrdinalIgnoreCase);

    public static void SetBaggage(string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            OpenTelemetry.Baggage.SetBaggage(key, value);
        }
    }

    public static string? GetBaggage(string key) => OpenTelemetry.Baggage.GetBaggage(key);

    public static void SetTag(string key, object? value)
    {
        if (value is not null)
        {
            Activity.Current?.SetTag(key, value);
        }
    }
}
