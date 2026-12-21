using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Commerce.ServiceDefaults;

public sealed record CorrelationOptions(bool ClearIncomingBaggage = false);

/// <summary>
/// Establishes request.id, echoes correlation headers and optionally sanitizes
/// untrusted baggage at the edge.
/// </summary>
public sealed class RequestCorrelationMiddleware(
    RequestDelegate next,
    ILogger<RequestCorrelationMiddleware> logger,
    CorrelationOptions options)
{
    private static readonly Regex SafeRequestId = new("^[A-Za-z0-9._-]{8,64}$", RegexOptions.Compiled);

    public async Task InvokeAsync(HttpContext context)
    {
        var incomingHeader = context.Request.Headers[TelemetryAttributes.RequestIdHeader].FirstOrDefault();
        var incomingBaggageId = options.ClearIncomingBaggage
            ? null
            : TelemetryAttributes.GetBaggage(TelemetryAttributes.RequestId);

        if (options.ClearIncomingBaggage)
        {
            OpenTelemetry.Baggage.ClearBaggage();
            context.Request.Headers.Remove("baggage");
        }

        var requestId = Normalize(incomingHeader)
            ?? Normalize(incomingBaggageId)
            ?? Guid.CreateVersion7().ToString();

        context.Items[ApiProblem.RequestIdItemKey] = requestId;
        context.TraceIdentifier = requestId;
        context.Request.Headers[TelemetryAttributes.RequestIdHeader] = requestId;
        TelemetryAttributes.SetBaggage(TelemetryAttributes.RequestId, requestId);

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[TelemetryAttributes.RequestIdHeader] = requestId;
            var traceId = Activity.Current?.TraceId.ToString();
            if (!string.IsNullOrWhiteSpace(traceId))
            {
                context.Response.Headers[TelemetryAttributes.TraceIdHeader] = traceId;
            }

            return Task.CompletedTask;
        });

        using (logger.BeginScope(new Dictionary<string, object>
               {
                   [TelemetryAttributes.RequestId] = requestId
               }))
        {
            await next(context);
        }
    }

    private static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var candidate = value.Trim();
        return SafeRequestId.IsMatch(candidate) ? candidate : null;
    }
}

public static class CorrelationApplicationBuilderExtensions
{
    public static IApplicationBuilder UseCommerceCorrelation(
        this IApplicationBuilder app,
        CorrelationOptions? options = null) =>
        app.UseMiddleware<RequestCorrelationMiddleware>(options ?? new CorrelationOptions());
}
