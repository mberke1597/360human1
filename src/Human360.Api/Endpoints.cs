using Human360.Application.Common;
using Human360.Application.Consents;
using Human360.Application.Elders;
using Human360.Application.Measurements;
using Human360.Infrastructure;

namespace Human360.Api;

public static class Endpoints
{
    public static void MapHealthEndpoint(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/health", (DatabaseStatus db) => Results.Ok(new { status = "ok", database = db.Provider }));

    public static void MapElderEndpoints(this IEndpointRouteBuilder app)
    {
        var elders = app.MapGroup("/api/elders").RequireAuthorization();

        // Create / list: any signed-in user; the list holds only elders with an ElderAccess row for that user.
        elders.MapPost("", async (CreateElderRequest? request, HttpContext http, CreateElder useCase, CancellationToken ct) =>
            ToHttp(await useCase.ExecuteAsync(http.User.UserId(), request, ct), e => Results.Created($"/api/elders/{e.Id}", e)));

        elders.MapGet("", async (HttpContext http, ListElders useCase, CancellationToken ct) =>
            ToHttp(await useCase.ExecuteAsync(http.User.UserId(), ct), Results.Ok));

        var one = ElderGroup(app);
        one.MapGet("", async (int id, GetElder useCase, CancellationToken ct) =>
            ToHttp(await useCase.ExecuteAsync(id, ct), Results.Ok));
        one.MapPatch("", async (int id, RenameElderRequest? request, RenameElder useCase, CancellationToken ct) =>
            ToHttp(await useCase.ExecuteAsync(id, request, ct), Results.Ok));

        // The notice has no personal data: public, so it can be shown before sign-in too.
        app.MapGet("/api/notices/current", (GetNotice useCase) => Results.Ok(useCase.Execute()));

        var consents = one.MapGroup("/consents");
        consents.MapGet("", async (int id, ListConsents useCase, CancellationToken ct) =>
            ToHttp(await useCase.ExecuteAsync(id, ct), Results.Ok));
        consents.MapPost("", async (int id, RecordConsentRequest? request, HttpContext http, RecordConsent useCase, CancellationToken ct) =>
            ToHttp(await useCase.ExecuteAsync(id, http.User.UserId(), request, ct),
                c => Results.Created($"/api/elders/{id}/consents/{c.Id}", c)));
        consents.MapPost("/withdraw", async (int id, HttpContext http, WithdrawAllConsents useCase, CancellationToken ct) =>
            ToHttp(await useCase.ExecuteAsync(id, http.User.UserId(), ct), Results.Ok));
        consents.MapPost("/{consentId:int}/withdraw", async (int id, int consentId, HttpContext http, WithdrawConsent useCase, CancellationToken ct) =>
            ToHttp(await useCase.ExecuteAsync(id, consentId, http.User.UserId(), ct), Results.Ok));
    }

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
        ResultStatus.ConsentRequired => Results.Problem(statusCode: StatusCodes.Status409Conflict,
            title: "Rıza gerekli", detail: result.Message),
        ResultStatus.AlreadyExists => Results.Problem(statusCode: StatusCodes.Status409Conflict,
            title: "Hesap zaten var", detail: result.Message),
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
