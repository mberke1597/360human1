using Microsoft.AspNetCore.Diagnostics;

namespace Human360.Api;

/// <summary>Turns request binding failures (e.g. malformed JSON) into a 400 ValidationProblemDetails instead of 500.
/// Needs <c>RouteHandlerOptions.ThrowOnBadRequest = true</c> in every environment (F8).</summary>
public sealed class BadRequestExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (exception is not BadHttpRequestException bad) return false;

        context.Response.StatusCode = bad.StatusCode;
        if (bad.StatusCode == StatusCodes.Status413PayloadTooLarge) // Kestrel's limit on a chunked body
            return await problemDetails.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = context,
                Exception = exception,
                ProblemDetails = SecurityMiddleware.BodyTooLargeProblem(),
            });

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails = new HttpValidationProblemDetails(new Dictionary<string, string[]>
            {
                ["body"] = ["İstek gövdesi okunamadı. Geçerli bir JSON gönderin."],
            })
            {
                Title = "Doğrulama hatası",
                Status = bad.StatusCode,
            },
        });
    }
}
