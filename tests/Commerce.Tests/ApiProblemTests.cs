using System.Diagnostics;
using System.Text.Json;
using Commerce.ServiceDefaults;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Commerce.Tests;

public sealed class ApiProblemTests
{
    private sealed record ProblemResponse(
        int StatusCode,
        string? ContentType,
        JsonElement Body,
        string TraceId);

    [Fact]
    public async Task Validation_ReturnsLowerCamelErrorsAndCorrelationExtensions()
    {
        var validation = new ValidationResult(
        [
            new ValidationFailure("Items[0].Quantity", "quantity must be between 1 and 99."),
            new ValidationFailure("Items[0].Quantity", "quantity must be between 1 and 99."),
            new ValidationFailure("User.Name", "Name is required.")
        ]);

        var response = await ExecuteAsync(context =>
        {
            context.Items[ApiProblem.RequestIdItemKey] = "req-validation-01";
            return ApiProblem.Validation(context, validation);
        });

        Assert.Equal(StatusCodes.Status400BadRequest, response.StatusCode);
        Assert.NotNull(response.ContentType);
        Assert.StartsWith("application/problem+json", response.ContentType);
        Assert.Equal("https://httpstatuses.com/400", response.Body.GetProperty("type").GetString());
        Assert.Equal("Request validation failed", response.Body.GetProperty("title").GetString());
        Assert.Equal("One or more fields are invalid.", response.Body.GetProperty("detail").GetString());
        Assert.Equal("/api/orders", response.Body.GetProperty("instance").GetString());
        Assert.Equal("validation_failed", response.Body.GetProperty("code").GetString());
        Assert.Equal("req-validation-01", response.Body.GetProperty("requestId").GetString());
        Assert.Equal(response.TraceId, response.Body.GetProperty("traceId").GetString());

        var errors = response.Body.GetProperty("errors");
        var quantityErrors = errors.GetProperty("items[0].quantity");
        Assert.Equal(1, quantityErrors.GetArrayLength());
        Assert.Equal("quantity must be between 1 and 99.", quantityErrors[0].GetString());
        Assert.Equal("Name is required.", errors.GetProperty("user.name")[0].GetString());
    }

    [Fact]
    public async Task Create_IncludesCustomCodeDetailAndErrors()
    {
        var response = await ExecuteAsync(context =>
        {
            context.Items[ApiProblem.RequestIdItemKey] = "req-custom-01";
            return ApiProblem.Create(
                context,
                StatusCodes.Status503ServiceUnavailable,
                "demo_injected_fault",
                "Simulated dependency failure",
                "The development-only fault scenario is active.",
                new Dictionary<string, string[]> { ["field"] = ["bad value"] });
        });

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, response.StatusCode);
        Assert.Equal("https://httpstatuses.com/503", response.Body.GetProperty("type").GetString());
        Assert.Equal("demo_injected_fault", response.Body.GetProperty("code").GetString());
        Assert.Equal("Simulated dependency failure", response.Body.GetProperty("title").GetString());
        Assert.Equal("The development-only fault scenario is active.", response.Body.GetProperty("detail").GetString());
        Assert.Equal("req-custom-01", response.Body.GetProperty("requestId").GetString());
        Assert.Equal(response.TraceId, response.Body.GetProperty("traceId").GetString());
        Assert.Equal("bad value", response.Body.GetProperty("errors").GetProperty("field")[0].GetString());
    }

    [Fact]
    public void GetRequestId_PrefersItemThenHeaderThenTraceIdentifier()
    {
        var context = new DefaultHttpContext { TraceIdentifier = "trace-identifier" };

        Assert.Equal("trace-identifier", ApiProblem.GetRequestId(context));

        context.Request.Headers[TelemetryAttributes.RequestIdHeader] = "header-request-01";
        Assert.Equal("header-request-01", ApiProblem.GetRequestId(context));

        context.Items[ApiProblem.RequestIdItemKey] = "item-request-01";
        Assert.Equal("item-request-01", ApiProblem.GetRequestId(context));
    }

    private static async Task<ProblemResponse> ExecuteAsync(Func<DefaultHttpContext, IResult> create)
    {
        using var activity = new Activity("api-problem-test").Start();
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/orders";
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddProblemDetails()
            .BuildServiceProvider();
        context.RequestServices = services;
        await using var body = new MemoryStream();
        context.Response.Body = body;

        var result = create(context);
        await result.ExecuteAsync(context);

        body.Position = 0;
        using var document = await JsonDocument.ParseAsync(body);
        return new ProblemResponse(
            context.Response.StatusCode,
            context.Response.ContentType,
            document.RootElement.Clone(),
            activity.TraceId.ToString());
    }
}
