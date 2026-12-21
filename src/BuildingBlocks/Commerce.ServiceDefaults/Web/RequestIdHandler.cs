using System.Diagnostics;
using Commerce.Contracts;

namespace Commerce.ServiceDefaults;

/// <summary>
/// Forwards correlation values on internal service-to-service calls. Trace context
/// itself is injected by the OpenTelemetry HTTP client instrumentation.
/// </summary>
public sealed class RequestIdHandler : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var requestId = TelemetryAttributes.GetBaggage(TelemetryAttributes.RequestId)
            ?? Activity.Current?.GetBaggageItem(TelemetryAttributes.RequestId);

        if (!string.IsNullOrWhiteSpace(requestId) &&
            !request.Headers.Contains(TelemetryAttributes.RequestIdHeader))
        {
            request.Headers.TryAddWithoutValidation(TelemetryAttributes.RequestIdHeader, requestId);
        }

        var scenario = TelemetryAttributes.GetBaggage(TelemetryAttributes.DemoScenario)
            ?? Activity.Current?.GetBaggageItem(TelemetryAttributes.DemoScenario);

        if (DemoScenario.IsValid(scenario) && !request.Headers.Contains(DemoScenario.Header))
        {
            request.Headers.TryAddWithoutValidation(DemoScenario.Header, scenario);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
