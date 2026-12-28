using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Orders.Api.Domain;

namespace Orders.Api.Infrastructure;

/// <summary>
/// Translates expected exceptions to ProblemDetails. Everything else becomes a 500 response
/// without internal details, written by the default exception handler.
/// </summary>
public sealed class ExceptionToProblemDetailsHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        (int Status, string Title, string Detail)? problem = exception switch
        {
            InvalidOrderException =>
                (StatusCodes.Status400BadRequest, "The order is invalid", exception.Message),
            InvalidOrderTransitionException =>
                (StatusCodes.Status409Conflict, "The order status does not allow this", exception.Message),
            DbUpdateConcurrencyException =>
                (StatusCodes.Status409Conflict, "The order was changed at the same time", "Read the order again and retry."),
            _ => null
        };

        if (problem is not { } known)
        {
            return ValueTask.FromResult(false);
        }

        httpContext.Response.StatusCode = known.Status;

        return problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = known.Status,
                Title = known.Title,
                Detail = known.Detail
            }
        });
    }
}
