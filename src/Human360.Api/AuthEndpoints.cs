using Human360.Application.Auth;
using Human360.Application.Common;

namespace Human360.Api;

public sealed record RequestCodeRequest(string? Phone);
public sealed record VerifyCodeRequest(string? Phone, string? Code);
public sealed record GoogleSignInRequest(string? IdToken);
public sealed record RegisterEmailRequest(string? Email, string? Password, string? FullName);
public sealed record EmailSignInRequest(string? Email, string? Password);
public sealed record UpdateProfileRequest(string? FullName, string? Phone);
public sealed record RefreshRequest(string? RefreshToken);

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth");

        // Phone+code sign-in is development only: without Development or Auth:PhoneSignIn:Enabled=true the routes do not exist (404).
        auth.MapPost("/request-code", async (RequestCodeRequest? request, HttpContext http, AuthOptions options, RequestSignInCode useCase, CancellationToken ct) =>
            !options.PhoneSignInEnabled ? Results.NotFound()
                : Endpoints.ToHttp(await useCase.ExecuteAsync(request?.Phone, ClientKey(http), ct), Results.Ok));

        auth.MapPost("/verify-code", async (VerifyCodeRequest? request, HttpContext http, AuthOptions options, VerifySignInCode useCase, CancellationToken ct) =>
            !options.PhoneSignInEnabled ? Results.NotFound()
                : Endpoints.ToHttp(await useCase.ExecuteAsync(request?.Phone, request?.Code, ClientKey(http), ct), Results.Ok));

        auth.MapPost("/google", async (GoogleSignInRequest? request, HttpContext http, SignInWithGoogle useCase, CancellationToken ct) =>
            Endpoints.ToHttp(await useCase.ExecuteAsync(request?.IdToken, ClientKey(http), ct), Results.Ok));

        // E-mail + password. No "forgot password" (no mail sender): the contract says to sign in with Google.
        auth.MapPost("/email/register", async (RegisterEmailRequest? request, HttpContext http, RegisterWithEmail useCase, CancellationToken ct) =>
            Endpoints.ToHttp(await useCase.ExecuteAsync(request?.Email, request?.Password, request?.FullName, ClientKey(http), ct), Results.Ok));

        auth.MapPost("/email/sign-in", async (EmailSignInRequest? request, HttpContext http, SignInWithEmail useCase, CancellationToken ct) =>
            Endpoints.ToHttp(await useCase.ExecuteAsync(request?.Email, request?.Password, ClientKey(http), ct), Results.Ok));

        auth.MapPost("/refresh", async (RefreshRequest? request, RefreshSession useCase, CancellationToken ct) =>
            Endpoints.ToHttp(await useCase.ExecuteAsync(request?.RefreshToken, ct), Results.Ok));

        auth.MapPost("/sign-out", async (HttpContext http, SignOutSession useCase, CancellationToken ct) =>
        {
            await useCase.ExecuteAsync(http.User.SessionId(), ct);
            return Results.NoContent();
        }).RequireAuthorization();

        app.MapGet("/api/me", async (HttpContext http, GetMe useCase, CancellationToken ct) =>
            Endpoints.ToHttp(await useCase.ExecuteAsync(http.User.UserId(), ct), Results.Ok)).RequireAuthorization();

        app.MapPut("/api/me/profile", async (UpdateProfileRequest? request, HttpContext http, UpdateProfile useCase, CancellationToken ct) =>
            Endpoints.ToHttp(await useCase.ExecuteAsync(http.User.UserId(), request?.FullName, request?.Phone, ct), Results.Ok)).RequireAuthorization();
    }

    private static string ClientKey(HttpContext http) => SecurityMiddleware.RateLimitKey(http.Connection.RemoteIpAddress);
}
