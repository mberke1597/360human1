using Human360.Application.Common;
using Human360.Application.Elders;
using Human360.Application.Measurements;
using Human360.Infrastructure;

namespace Human360.Api;

public static class Endpoints
{
    public static void MapHealthEndpoint(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/health", (DatabaseStatus db) => Results.Ok(new { status = "ok", database = db.Provider }));

    public static void MapElderEndpoints(this IEndpointRouteBuilder app) =>
        ElderGroup(app).MapGet("", async (int id, GetElder useCase, CancellationToken ct) =>
            ToHttp(await useCase.ExecuteAsync(id, ct), Results.Ok));

    /// <summary>Every /api/elders/{id}/... route: a valid token (401) and an ElderAccess row for that elder (403).</summary>
    private static RouteGroupBuilder ElderGroup(IEndpointRouteBuilder app) =>
        app.MapGroup("/api/elders/{id:int}").RequireAuthorization().AddEndpointFilter<ElderAccessFilter>();

    public static void MapMeasurementEndpoints(this IEndpointRouteBuilder app)
    {
        // Rule data (ranges, units), no personal data: stays public.
        app.MapGet("/api/measurement-types", (GetMeasurementTypes useCase) => Results.Ok(useCase.Execute()));

        var group = ElderGroup(app).MapGroup("/measurements");

        group.MapGet("", async (int id, string? type, string? from, string? to, string? limit, GetMeasurements useCase, CancellationToken ct) =>
            ToHttp(await useCase.ExecuteAsync(id, type, from, to, limit, ct), Results.Ok));

        group.MapGet("/{measurementId:int}", async (int id, int measurementId, GetMeasurement useCase, CancellationToken ct) =>
                ToHttp(await useCase.ExecuteAsync(id, measurementId, ct), Results.Ok))
            .WithName("GetMeasurement");

        group.MapPost("", async (int id, AddMeasurementRequest? request, AddMeasurement useCase, CancellationToken ct) =>
            ToHttp(await useCase.ExecuteAsync(id, request, ct),
                m => Results.Created($"/api/elders/{id}/measurements/{m.Id}", m)));
    }

    internal static IResult ToHttp<T>(Result<T> result, Func<T, IResult> onOk) => result.Status switch
    {
        ResultStatus.Ok => onOk(result.Value!),
        ResultStatus.NotFound => Results.Problem(statusCode: StatusCodes.Status404NotFound,
            title: "Bulunamadı", detail: result.Message),
        ResultStatus.Conflict => Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
            title: "Kayıt kimliği çakışması", detail: result.Message),
        ResultStatus.Unavailable => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Geçici hata", detail: result.Message),
        ResultStatus.Unauthorized => Results.Problem(statusCode: StatusCodes.Status401Unauthorized,
            title: "Oturum geçersiz", detail: result.Message),
        ResultStatus.RateLimited => RateLimited(result),
        ResultStatus.Invalid => Results.ValidationProblem(result.Errors.ToDictionary(kv => kv.Key, kv => kv.Value),
            title: "Doğrulama hatası"),
        _ => Results.Problem(statusCode: StatusCodes.Status500InternalServerError),
    };

    private static IResult RateLimited<T>(Result<T> result) => new WithRetryAfter(
        Results.Problem(statusCode: StatusCodes.Status429TooManyRequests, title: "Çok fazla istek", detail: result.Message),
        result.RetryAfterSeconds ?? 1);

    private sealed class WithRetryAfter(IResult inner, int seconds) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return inner.ExecuteAsync(httpContext);
        }
    }
}
