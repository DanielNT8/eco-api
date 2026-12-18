using System.Diagnostics;
using EcoBO.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace EcoAPI.Infrastructure;

public static class ProblemDetailsHelper
{
    private const string ErrorTypeBaseUrl = "https://eco-api.eco.info.vn/errors/";

    public static string ToKebabCase(string errorCode)
        => errorCode.ToLowerInvariant().Replace('_', '-');

    public static string GetTraceId(HttpContext context)
        => Activity.Current?.Id ?? context.TraceIdentifier;

    public static ProblemDetails Create(
        HttpContext context,
        int statusCode,
        string errorCode,
        string title,
        string detail)
    {
        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Type = $"{ErrorTypeBaseUrl}{ToKebabCase(errorCode)}",
            Instance = context.Request.Path
        };

        problemDetails.Extensions["traceId"] = GetTraceId(context);
        problemDetails.Extensions["errorCode"] = errorCode;

        return problemDetails;
    }

    public static ObjectResult CreateObjectResult(
        HttpContext context,
        int statusCode,
        string errorCode,
        string title,
        string detail)
    {
        var problemDetails = Create(context, statusCode, errorCode, title, detail);
        var result = new ObjectResult(problemDetails)
        {
            StatusCode = statusCode
        };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }

    public static async Task WriteAsync(HttpContext context, ProblemDetails problemDetails)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = problemDetails.Status ?? StatusCodes.Status500InternalServerError;

        var problemDetailsService = context.RequestServices.GetService<IProblemDetailsService>();
        if (problemDetailsService != null)
        {
            var written = await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                ProblemDetails = problemDetails
            });
            if (written)
            {
                return;
            }
        }

        await context.Response.WriteAsJsonAsync(
            problemDetails,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: context.RequestAborted);
    }

    public static ValidationProblemDetails CreateValidation(
        HttpContext context,
        IDictionary<string, string[]> errors,
        string detail = "One or more validation errors occurred.")
    {
        var problemDetails = new ValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Validation Failed",
            Detail = detail,
            Type = $"{ErrorTypeBaseUrl}{ToKebabCase(ErrorCodes.VALIDATION_FAILED)}",
            Instance = context.Request.Path
        };

        problemDetails.Extensions["traceId"] = GetTraceId(context);
        problemDetails.Extensions["errorCode"] = ErrorCodes.VALIDATION_FAILED;

        return problemDetails;
    }

    public static ValidationProblemDetails CreateValidationFromModelState(
        HttpContext context,
        ModelStateDictionary modelState)
    {
        var errors = modelState
            .Where(kvp => kvp.Value?.Errors.Count > 0)
            .ToDictionary(
                kvp => string.IsNullOrEmpty(kvp.Key) ? "request" : kvp.Key,
                kvp => kvp.Value!.Errors
                    .Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Invalid value." : e.ErrorMessage)
                    .ToArray());

        return CreateValidation(context, errors);
    }

    public static void Enrich(ProblemDetails problemDetails, HttpContext context)
    {
        var status = problemDetails.Status ?? context.Response.StatusCode;
        var defaultErrorCode = MapDefaultErrorCode(status);

        if (!problemDetails.Extensions.ContainsKey("errorCode"))
        {
            problemDetails.Extensions["errorCode"] = defaultErrorCode;
        }

        var errorCode = problemDetails.Extensions["errorCode"]?.ToString() ?? defaultErrorCode;

        if (string.IsNullOrWhiteSpace(problemDetails.Type) || problemDetails.Type == "about:blank")
        {
            problemDetails.Type = $"{ErrorTypeBaseUrl}{ToKebabCase(errorCode)}";
        }

        problemDetails.Instance ??= context.Request.Path;

        if (!problemDetails.Extensions.ContainsKey("traceId"))
        {
            problemDetails.Extensions["traceId"] = GetTraceId(context);
        }
    }

    private static string MapDefaultErrorCode(int statusCode) => statusCode switch
    {
        StatusCodes.Status400BadRequest => ErrorCodes.VALIDATION_FAILED,
        StatusCodes.Status401Unauthorized => ErrorCodes.AUTH_UNAUTHORIZED,
        StatusCodes.Status403Forbidden => ErrorCodes.AUTH_FORBIDDEN,
        StatusCodes.Status404NotFound => ErrorCodes.RESOURCE_NOT_FOUND,
        StatusCodes.Status409Conflict => ErrorCodes.CONFLICT,
        _ => ErrorCodes.INTERNAL_SERVER_ERROR
    };
}
