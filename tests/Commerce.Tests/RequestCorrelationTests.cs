using System.Diagnostics;
using Commerce.ServiceDefaults;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging.Abstractions;

namespace Commerce.Tests;

public sealed class RequestCorrelationTests
{
    [Fact]
    public async Task ValidIncomingRequestId_IsPreservedAndEchoed()
    {
        using var activity = new Activity("correlation-test").Start();
        var responseFeature = new CapturingResponseFeature();
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(responseFeature);
        context.Request.Headers[TelemetryAttributes.RequestIdHeader] = "client-req-0001";

        var nextCalled = false;
        string? observedBaggage = null;
        var middleware = new RequestCorrelationMiddleware(
            _ =>
            {
                nextCalled = true;
                observedBaggage = TelemetryAttributes.GetBaggage(TelemetryAttributes.RequestId);
                return Task.CompletedTask;
            },
            NullLogger<RequestCorrelationMiddleware>.Instance,
            new CorrelationOptions());

        await middleware.InvokeAsync(context);
        await responseFeature.FireOnStartingAsync();

        Assert.True(nextCalled);
        Assert.Equal("client-req-0001", context.Items[ApiProblem.RequestIdItemKey]);
        Assert.Equal("client-req-0001", context.TraceIdentifier);
        Assert.Equal("client-req-0001", context.Request.Headers[TelemetryAttributes.RequestIdHeader].ToString());
        Assert.Equal("client-req-0001", context.Response.Headers[TelemetryAttributes.RequestIdHeader].ToString());
        Assert.Equal(activity.TraceId.ToString(), context.Response.Headers[TelemetryAttributes.TraceIdHeader].ToString());
        Assert.Equal("client-req-0001", observedBaggage);
    }

    [Fact]
    public async Task InvalidIncomingRequestId_IsReplacedWithGeneratedId()
    {
        using var activity = new Activity("correlation-test").Start();
        var responseFeature = new CapturingResponseFeature();
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(responseFeature);
        context.Request.Headers[TelemetryAttributes.RequestIdHeader] = "bad id!";

        string? observedBaggage = null;
        var middleware = new RequestCorrelationMiddleware(
            _ =>
            {
                observedBaggage = TelemetryAttributes.GetBaggage(TelemetryAttributes.RequestId);
                return Task.CompletedTask;
            },
            NullLogger<RequestCorrelationMiddleware>.Instance,
            new CorrelationOptions());

        await middleware.InvokeAsync(context);
        await responseFeature.FireOnStartingAsync();

        var requestId = Assert.IsType<string>(context.Items[ApiProblem.RequestIdItemKey]);
        Assert.NotEqual("bad id!", requestId);
        Assert.True(Guid.TryParse(requestId, out _));
        Assert.Equal(requestId, context.Request.Headers[TelemetryAttributes.RequestIdHeader].ToString());
        Assert.Equal(requestId, context.Response.Headers[TelemetryAttributes.RequestIdHeader].ToString());
        Assert.Equal(activity.TraceId.ToString(), context.Response.Headers[TelemetryAttributes.TraceIdHeader].ToString());
        Assert.Equal(requestId, observedBaggage);
    }

    [Fact]
    public async Task ClearIncomingBaggage_DropsUntrustedBaggageAndRequestBaggageId()
    {
        using var activity = new Activity("correlation-test").Start();
        TelemetryAttributes.SetBaggage(TelemetryAttributes.RequestId, "baggage-req-0001");
        var responseFeature = new CapturingResponseFeature();
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(responseFeature);
        context.Request.Headers["baggage"] = "app.request.id=baggage-req-0001";

        string? observedBaggage = null;
        var middleware = new RequestCorrelationMiddleware(
            _ =>
            {
                observedBaggage = TelemetryAttributes.GetBaggage(TelemetryAttributes.RequestId);
                return Task.CompletedTask;
            },
            NullLogger<RequestCorrelationMiddleware>.Instance,
            new CorrelationOptions(ClearIncomingBaggage: true));

        await middleware.InvokeAsync(context);
        await responseFeature.FireOnStartingAsync();

        var requestId = Assert.IsType<string>(context.Items[ApiProblem.RequestIdItemKey]);
        Assert.NotEqual("baggage-req-0001", requestId);
        Assert.False(context.Request.Headers.ContainsKey("baggage"));
        Assert.NotEqual("baggage-req-0001", observedBaggage);
        Assert.Equal(requestId, observedBaggage);
        Assert.Equal(requestId, context.Response.Headers[TelemetryAttributes.RequestIdHeader].ToString());
    }

    [Fact]
    public async Task WithoutActivity_OmitsTraceHeaderButStillSetsRequestId()
    {
        var responseFeature = new CapturingResponseFeature();
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpResponseFeature>(responseFeature);
        context.Request.Headers[TelemetryAttributes.RequestIdHeader] = "client-req-0002";

        var middleware = new RequestCorrelationMiddleware(
            _ => Task.CompletedTask,
            NullLogger<RequestCorrelationMiddleware>.Instance,
            new CorrelationOptions());

        await middleware.InvokeAsync(context);
        await responseFeature.FireOnStartingAsync();

        Assert.Equal("client-req-0002", context.Response.Headers[TelemetryAttributes.RequestIdHeader].ToString());
        Assert.False(context.Response.Headers.ContainsKey(TelemetryAttributes.TraceIdHeader));
    }

    private sealed class CapturingResponseFeature : HttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> _starting = [];

        public override void OnStarting(Func<object, Task> callback, object state) =>
            _starting.Add((callback, state));

        public async Task FireOnStartingAsync()
        {
            foreach (var (callback, state) in _starting)
            {
                await callback(state);
            }
        }
    }
}
