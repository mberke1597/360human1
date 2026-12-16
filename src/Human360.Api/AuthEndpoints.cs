using Human360.Application.Auth;
using Human360.Application.Common;

namespace Human360.Api;

public sealed record RequestCodeRequest(string? Phone);
public sealed record VerifyCodeRequest(string? Phone, string? Code);
public sealed record RefreshRequest(string? RefreshToken);

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth");

        auth.MapPost("/request-code", async (RequestCodeRequest? request, HttpContext http, RequestSignInCode useCase, CancellationToken ct) =>
            Endpoints.ToHttp(await useCase.ExecuteAsync(request?.Phone, ClientKey(http), ct), Results.Ok));

        auth.MapPost("/verify-code", async (VerifyCodeRequest? request, HttpContext http, VerifySignInCode useCase, CancellationToken ct) =>
            Endpoints.ToHttp(await useCase.ExecuteAsync(request?.Phone, request?.Code, ClientKey(http), ct), Results.Ok));

        auth.MapPost("/refresh", async (RefreshRequest? request, RefreshSession useCase, CancellationToken ct) =>
            Endpoints.ToHttp(await useCase.ExecuteAsync(request?.RefreshToken, ct), Results.Ok));

        auth.MapPost("/sign-out", async (HttpContext http, SignOutSession useCase, CancellationToken ct) =>
        {
            await useCase.ExecuteAsync(http.User.SessionId(), ct);
            return Results.NoContent();
        }).RequireAuthorization();

        app.MapGet("/api/me", async (HttpContext http, GetMe useCase, CancellationToken ct) =>
            Endpoints.ToHttp(await useCase.ExecuteAsync(http.User.UserId(), ct), Results.Ok)).RequireAuthorization();
    }

    private static string ClientKey(HttpContext http) => SecurityMiddleware.RateLimitKey(http.Connection.RemoteIpAddress);
}
