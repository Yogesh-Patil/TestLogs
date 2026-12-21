using System.Diagnostics;
using System.Net;
using Commerce.Contracts;
using Commerce.ServiceDefaults;

namespace Commerce.Tests;

public sealed class RequestIdHandlerTests
{
    [Fact]
    public async Task ForwardsRequestIdAndValidScenarioFromBaggage()
    {
        using var activity = new Activity("request-id-handler-test").Start();
        TelemetryAttributes.SetBaggage(TelemetryAttributes.RequestId, "req-forward-01");
        TelemetryAttributes.SetBaggage(TelemetryAttributes.DemoScenario, DemoScenario.SlowProduct);
        var capture = new CaptureHandler();
        using var invoker = new HttpMessageInvoker(new RequestIdHandler { InnerHandler = capture });

        using var response = await invoker.SendAsync(
            new HttpRequestMessage(HttpMethod.Get, "http://products/internal/products/lookup"),
            CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(capture.LastRequest);
        Assert.Equal(
            "req-forward-01",
            capture.LastRequest.Headers.GetValues(TelemetryAttributes.RequestIdHeader).Single());
        Assert.Equal(
            DemoScenario.SlowProduct,
            capture.LastRequest.Headers.GetValues(DemoScenario.Header).Single());
    }

    [Fact]
    public async Task KeepsExistingRequestIdAndDropsInvalidScenario()
    {
        using var activity = new Activity("request-id-handler-test").Start();
        TelemetryAttributes.SetBaggage(TelemetryAttributes.RequestId, "req-baggage-01");
        TelemetryAttributes.SetBaggage(TelemetryAttributes.DemoScenario, "not-a-valid-scenario");
        var capture = new CaptureHandler();
        using var invoker = new HttpMessageInvoker(new RequestIdHandler { InnerHandler = capture });
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://products/api/products");
        request.Headers.TryAddWithoutValidation(TelemetryAttributes.RequestIdHeader, "req-explicit-01");

        using var response = await invoker.SendAsync(request, CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(capture.LastRequest);
        Assert.Equal(
            "req-explicit-01",
            capture.LastRequest.Headers.GetValues(TelemetryAttributes.RequestIdHeader).Single());
        Assert.False(capture.LastRequest.Headers.Contains(DemoScenario.Header));
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
