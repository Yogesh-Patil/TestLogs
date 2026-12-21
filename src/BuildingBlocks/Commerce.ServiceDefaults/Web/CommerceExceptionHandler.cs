using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Commerce.ServiceDefaults;

public sealed class CommerceExceptionHandler(
    ILogger<CommerceExceptionHandler> logger,
    IHostEnvironment environment) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (httpContext.Response.HasStarted)
        {
            return false;
        }

        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            logger.LogInformation(
                "Request was aborted by the client: {Method} {Path}",
                httpContext.Request.Method,
                httpContext.Request.Path.Value);
            return true;
        }

        if (exception is BadHttpRequestException badRequest)
        {
            logger.LogWarning(
                "Malformed request: {Method} {Path} status {StatusCode}",
                httpContext.Request.Method,
                httpContext.Request.Path.Value,
                badRequest.StatusCode);

            await ApiProblem.WriteAsync(
                httpContext,
                badRequest.StatusCode,
                "bad_request",
                "Bad request",
                environment.IsDevelopment()
                    ? badRequest.Message
                    : "The request could not be read.");

            return true;
        }

        logger.LogError(
            exception,
            "Unhandled exception processing {Method} {Path} trace_id {TraceId}",
            httpContext.Request.Method,
            httpContext.Request.Path.Value,
            Activity.Current?.TraceId.ToString());

        await ApiProblem.WriteAsync(
            httpContext,
            StatusCodes.Status500InternalServerError,
            "internal_error",
            "Internal server error",
            environment.IsDevelopment()
                ? exception.Message
                : "An unexpected error occurred. Use the traceId to find more information.");

        return true;
    }
}
