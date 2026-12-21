using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Commerce.ServiceDefaults;

public static class ProblemDetailsExtensions
{
    public static IServiceCollection AddCommerceWebDefaults(this IServiceCollection services)
    {
        services.AddProblemDetails(options =>
        {
            options.CustomizeProblemDetails = context =>
            {
                context.ProblemDetails.Extensions["traceId"] =
                    Activity.Current?.TraceId.ToString() ?? ApiProblem.GetTraceId(context.HttpContext);
                context.ProblemDetails.Extensions["requestId"] =
                    ApiProblem.GetRequestId(context.HttpContext);
            };
        });

        services.AddExceptionHandler<CommerceExceptionHandler>();
        services.AddTransient<RequestIdHandler>();
        return services;
    }

    public static WebApplication UseCommerceProblemDetails(this WebApplication app)
    {
        app.UseExceptionHandler();

        app.UseStatusCodePages(async statusCodeContext =>
        {
            var context = statusCodeContext.HttpContext;
            if (context.Response.HasStarted || context.Response.StatusCode < 400)
            {
                return;
            }

            var status = context.Response.StatusCode;
            var (code, title) = status switch
            {
                StatusCodes.Status400BadRequest => ("bad_request", "Bad request"),
                StatusCodes.Status401Unauthorized => ("unauthorized", "Unauthorized"),
                StatusCodes.Status403Forbidden => ("forbidden", "Forbidden"),
                StatusCodes.Status404NotFound => ("not_found", "Resource not found"),
                StatusCodes.Status405MethodNotAllowed => ("method_not_allowed", "Method not allowed"),
                StatusCodes.Status409Conflict => ("conflict", "Conflict"),
                StatusCodes.Status429TooManyRequests => ("rate_limited", "Too many requests"),
                StatusCodes.Status502BadGateway => ("bad_gateway", "Bad gateway"),
                StatusCodes.Status503ServiceUnavailable => ("service_unavailable", "Service unavailable"),
                StatusCodes.Status504GatewayTimeout => ("gateway_timeout", "Gateway timeout"),
                _ => ("request_failed", "Request failed")
            };

            await ApiProblem.WriteAsync(context, status, code, title);
        });

        return app;
    }
}
