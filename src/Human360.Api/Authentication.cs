using System.Security.Claims;
using System.Text.Encodings.Web;
using Human360.Application.Abstractions;
using Human360.Application.Auth;
using Human360.Application.Common;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Human360.Api;

/// <summary>
/// Authenticates "Authorization: Bearer h360_..." access tokens by looking up their hash in the session table.
/// Opaque tokens (not JWT): nothing to sign, and revoking a session takes effect on the next request.
/// </summary>
public sealed class OpaqueBearerHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Bearer";
    public const string SessionIdClaim = "sid";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(header)) return AuthenticateResult.NoResult();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();

        var token = header["Bearer ".Length..].Trim();
        var session = await Context.RequestServices.GetRequiredService<ValidateAccessToken>().ExecuteAsync(token, Context.RequestAborted);
        if (session is null) return AuthenticateResult.Fail("Invalid or expired token.");

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, session.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new Claim(SessionIdClaim, session.SessionId.ToString()),
        ], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }
}

public static class PrincipalExtensions
{
    public static int UserId(this ClaimsPrincipal user) =>
        int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!, System.Globalization.CultureInfo.InvariantCulture);

    public static Guid SessionId(this ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(OpaqueBearerHandler.SessionIdClaim)!);
}

/// <summary>
/// Per-elder authorization (pentest F2): the signed-in user needs an ElderAccess row for the elder in the route.
/// Without one the answer is 403 for any id, existing or not, so the response never tells whether an elder exists.
/// </summary>
public sealed class ElderAccessFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!int.TryParse(http.GetRouteValue("id")?.ToString(), out var elderId)) return Results.Problem(statusCode: StatusCodes.Status403Forbidden);

        var access = http.RequestServices.GetRequiredService<IElderAccessRepository>();
        if (!await access.HasAccessAsync(http.User.UserId(), elderId, http.RequestAborted))
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Erişim yok", detail: AuthMessages.ElderForbidden);
        return await next(context);
    }
}
