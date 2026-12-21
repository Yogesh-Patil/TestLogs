using System.Diagnostics;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Commerce.ServiceDefaults;

public static class ApiProblem
{
    public const string RequestIdItemKey = "Commerce.RequestId";

    public static IResult Create(
        HttpContext context,
        int status,
        string code,
        string title,
        string? detail = null,
        IDictionary<string, string[]>? errors = null)
    {
        var problem = new ProblemDetails
        {
            Type = $"https://httpstatuses.com/{status}",
            Title = title,
            Status = status,
            Detail = detail,
            Instance = context.Request.Path
        };

        problem.Extensions["code"] = code;
        problem.Extensions["traceId"] = GetTraceId(context);
        problem.Extensions["requestId"] = GetRequestId(context);

        if (errors is not null)
        {
            problem.Extensions["errors"] = errors;
        }

        return Results.Json(problem, statusCode: status, contentType: "application/problem+json");
    }

    public static IResult Validation(HttpContext context, ValidationResult validationResult)
    {
        var errors = validationResult.Errors
            .GroupBy(error => ToJsonPath(error.PropertyName))
            .ToDictionary(
                group => group.Key,
                group => group.Select(error => error.ErrorMessage).Distinct().ToArray());

        return Create(
            context,
            StatusCodes.Status400BadRequest,
            "validation_failed",
            "Request validation failed",
            "One or more fields are invalid.",
            errors);
    }

    public static Task WriteAsync(
        HttpContext context,
        int status,
        string code,
        string title,
        string? detail = null,
        IDictionary<string, string[]>? errors = null) =>
        Create(context, status, code, title, detail, errors).ExecuteAsync(context);

    public static string GetRequestId(HttpContext context)
    {
        if (context.Items.TryGetValue(RequestIdItemKey, out var item) && item is string stored)
        {
            return stored;
        }

        if (context.Request.Headers.TryGetValue(TelemetryAttributes.RequestIdHeader, out var header) &&
            !string.IsNullOrWhiteSpace(header))
        {
            return header.ToString();
        }

        return context.TraceIdentifier;
    }

    public static string GetTraceId(HttpContext context)
    {
        var traceId = Activity.Current?.TraceId.ToString();
        return string.IsNullOrWhiteSpace(traceId) ? GetRequestId(context) : traceId;
    }

    private static string ToJsonPath(string propertyName)
    {
        if (string.IsNullOrWhiteSpace(propertyName))
        {
            return "$";
        }

        var segments = propertyName.Split('.');
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (segment.Length > 0 && char.IsUpper(segment[0]))
            {
                segments[i] = char.ToLowerInvariant(segment[0]) + segment[1..];
            }
        }

        return string.Join('.', segments);
    }
}
