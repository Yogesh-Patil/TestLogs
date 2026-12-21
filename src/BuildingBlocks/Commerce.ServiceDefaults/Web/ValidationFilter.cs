using FluentValidation;
using Microsoft.AspNetCore.Http;

namespace Commerce.ServiceDefaults;

public sealed class ValidationFilter<T>(IValidator<T> validator) : IEndpointFilter
    where T : class
{
    public async ValueTask<object?> InvokeAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var candidate = context.Arguments.OfType<T>().FirstOrDefault();
        if (candidate is null)
        {
            return await next(context);
        }

        var result = await validator.ValidateAsync(candidate, context.HttpContext.RequestAborted);
        if (result.IsValid)
        {
            return await next(context);
        }

        return ApiProblem.Validation(context.HttpContext, result);
    }
}
