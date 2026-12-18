using EcoBO.Common;
using EcoBO.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace EcoAPI.Infrastructure;

public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly IProblemDetailsService _problemDetailsService;
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(
        IProblemDetailsService problemDetailsService,
        ILogger<GlobalExceptionHandler> logger)
    {
        _problemDetailsService = problemDetailsService;
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ProblemDetails problemDetails;

        if (exception is AppException appException)
        {
            _logger.LogWarning(
                appException,
                "Application error {ErrorCode} ({StatusCode}) on {Method} {Path}",
                appException.ErrorCode,
                appException.StatusCode,
                httpContext.Request.Method,
                httpContext.Request.Path);

            problemDetails = ProblemDetailsHelper.Create(
                httpContext,
                appException.StatusCode,
                appException.ErrorCode,
                appException.Title,
                appException.Message);
        }
        else
        {
            _logger.LogError(
                exception,
                "Unhandled exception on {Method} {Path}",
                httpContext.Request.Method,
                httpContext.Request.Path);

            problemDetails = ProblemDetailsHelper.Create(
                httpContext,
                StatusCodes.Status500InternalServerError,
                ErrorCodes.INTERNAL_SERVER_ERROR,
                "Internal Server Error",
                "An unexpected error occurred. Please try again later.");
        }

        httpContext.Response.StatusCode = problemDetails.Status ?? StatusCodes.Status500InternalServerError;

        return await _problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = problemDetails
        });
    }
}
