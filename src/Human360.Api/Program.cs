using System.Text.Json.Serialization;
using Human360.Api;
using Human360.Application;
using Human360.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

var security = SecuritySettings.From(builder.Configuration, builder.Environment.IsDevelopment());

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()); // camelCase is the web default
    o.SerializerOptions.Converters.Add(new StrictDecimalConverter());
    // Web defaults allow reading numbers from strings ("80"); the contract says numbers (F12).
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});
// Same behaviour in every environment: binding failures throw and BadRequestExceptionHandler answers (F8).
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
builder.Services.AddSecurity(security);
builder.Services.AddAuthentication(OpaqueBearerHandler.SchemeName)
    .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, OpaqueBearerHandler>(OpaqueBearerHandler.SchemeName, null);
builder.Services.AddAuthorization();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, isDevelopment: builder.Environment.IsDevelopment());
builder.Services.AddHostedService<AuthStartupLogger>();
builder.Services.AddHostedService<AuthCleanupService>();

var app = builder.Build();

await app.Services.InitializeDatabaseAsync(
    Human360.Infrastructure.DependencyInjection.ShouldSeedDemoData(builder.Configuration, app.Environment.IsDevelopment()));

if (!app.Environment.IsDevelopment() && builder.Configuration["AllowedHosts"] is null or "" or "*")
    app.Logger.LogWarning("AllowedHosts is '*': set the real host name(s) at deployment (e.g. AllowedHosts=app.example.com).");

if (security.RequireHttps && !app.Environment.IsDevelopment() && !SecurityMiddleware.HttpsPortConfigured(builder.Configuration))
    app.Logger.LogError("Security:RequireHttps is on but no HTTPS port is known, so http requests are NOT redirected. " +
        "Set https_port (or ASPNETCORE_HTTPS_PORT), use an https URL in ASPNETCORE_URLS, or set Security:RequireHttps=false " +
        "when a proxy enforces HTTPS. Behind a TLS-terminating proxy also set Security:KnownProxies/KnownNetworks.");

if (security.RequireHttps && !app.Environment.IsDevelopment() && !security.HasTrustedProxies)
    app.Logger.LogWarning("Security:KnownProxies/KnownNetworks are not set: behind a reverse proxy every client shares the proxy's IP, " +
        "so the per-IP sign-in limits become one shared bucket. Set the proxy addresses so the real client IP is used.");

// Forwarded headers first, so the client IP (rate limit) and scheme (HTTPS redirect) are the real ones.
if (security.HasTrustedProxies) app.UseForwardedHeaders();
var hsts = security.RequireHttps && !app.Environment.IsDevelopment();
app.UseSecurityHeaders(hsts);
if (hsts) app.UseHsts(); // before the exception handler: errors carry it too
app.UseExceptionHandler();
if (security.RequireHttps) app.UseHttpsRedirection();
if (security.RateLimitingEnabled) app.UseRateLimiter();
app.UseApiBodyLimit(security.MaxApiBodyBytes);
app.UseAuthentication();
app.UseAuthorization();
// Same as the default status-code pages (a ProblemDetails body), except that a 413 raised by Kestrel's limit on a
// chunked body gets the same body as the Content-Length check.
app.UseStatusCodePages(async ctx =>
{
    var http = ctx.HttpContext;
    var status = http.Response.StatusCode;
    var problem = status == StatusCodes.Status413PayloadTooLarge
        ? SecurityMiddleware.BodyTooLargeProblem()
        : new Microsoft.AspNetCore.Mvc.ProblemDetails { Status = status };
    await http.RequestServices.GetRequiredService<IProblemDetailsService>()
        .TryWriteAsync(new ProblemDetailsContext { HttpContext = http, ProblemDetails = problem });
});
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapHealthEndpoint();
app.MapAuthEndpoints();
app.MapElderEndpoints();
app.MapMeasurementEndpoints();

app.Run();

public partial class Program { }
