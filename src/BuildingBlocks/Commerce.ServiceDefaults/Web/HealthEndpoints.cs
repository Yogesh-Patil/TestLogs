using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Commerce.ServiceDefaults;

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapCommerceHealthEndpoints(
        this IEndpointRouteBuilder endpoints,
        string serviceName,
        Func<CancellationToken, Task<bool>>? readiness = null)
    {
        endpoints.MapGet("/health/live", () => Results.Ok(new
        {
            status = "live",
            service = serviceName
        }));

        endpoints.MapGet("/health/ready", async (CancellationToken cancellationToken) =>
        {
            var ready = readiness is null || await readiness(cancellationToken);
            var payload = new
            {
                status = ready ? "ready" : "not_ready",
                service = serviceName
            };

            return ready
                ? Results.Ok(payload)
                : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
        });

        return endpoints;
    }
}
