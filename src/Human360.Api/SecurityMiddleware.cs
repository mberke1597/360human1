using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;

namespace Human360.Api;

/// <summary>Security-related settings, all configurable (appsettings, environment variables) with safe defaults.</summary>
public sealed record SecuritySettings(
    int MaxApiBodyBytes,
    bool RateLimitingEnabled,
    int RateLimitPermits,
    int AuthRateLimitPermits,
    TimeSpan RateLimitWindow,
    bool RequireHttps,
    IReadOnlyList<IPAddress> KnownProxies,
    IReadOnlyList<string> KnownNetworks)
{
    public static SecuritySettings From(IConfiguration c, bool isDevelopment) => new(
        MaxApiBodyBytes: Math.Max(1, c.GetValue("Limits:MaxApiBodyBytes", 64 * 1024)),
        RateLimitingEnabled: c.GetValue("RateLimiting:Enabled", true),
        RateLimitPermits: Math.Max(1, c.GetValue("RateLimiting:PostPermitLimit", 60)),
        AuthRateLimitPermits: Math.Max(1, c.GetValue("RateLimiting:AuthPostPermitLimit", 20)),
        RateLimitWindow: TimeSpan.FromSeconds(Math.Max(1, c.GetValue("RateLimiting:WindowSeconds", 60))),
        RequireHttps: c.GetValue<bool?>("Security:RequireHttps") ?? !isDevelopment,
        KnownProxies: c.GetSection("Security:KnownProxies").Get<string[]>()?.Select(IPAddress.Parse).ToList() ?? [],
        KnownNetworks: c.GetSection("Security:KnownNetworks").Get<string[]>() ?? []);

    public bool HasTrustedProxies => KnownProxies.Count > 0 || KnownNetworks.Count > 0;
}

public static class SecurityMiddleware
{
    public const string BodyTooLargeTitle = "İstek çok büyük";
    public const string BodyTooLargeMessage = "İstek gövdesi izin verilen boyutu aşıyor.";

    /// <summary>The web PoC is same-origin only: own scripts (type=module), own CSS, own fonts. No inline script or style.</summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>The 413 body, shared by the Content-Length check and Kestrel's limit on chunked bodies.</summary>
    public static ProblemDetails BodyTooLargeProblem() => new()
    {
        Status = StatusCodes.Status413PayloadTooLarge,
        Title = BodyTooLargeTitle,
        Detail = BodyTooLargeMessage,
    };

    /// <summary>
    /// Rate-limit partition key for a client address. No address (in-process test server) shares one "unknown" bucket.
    /// IPv4-mapped IPv6 addresses count as the IPv4 address, and IPv6 clients are keyed by their /64 prefix, so a
    /// client cannot get a fresh bucket by rotating addresses inside its own subnet.
    /// </summary>
    public static string RateLimitKey(IPAddress? ip)
    {
        if (ip is null) return "unknown";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6) return ip.ToString();
        return "v6:" + Convert.ToHexString(ip.GetAddressBytes().AsSpan(0, 8));
    }

    /// <summary>True when the HTTPS redirect can find a port: https_port / HTTPS_PORT, or an https URL in urls.</summary>
    public static bool HttpsPortConfigured(IConfiguration c) =>
        !string.IsNullOrWhiteSpace(c["https_port"])
        || !string.IsNullOrWhiteSpace(c["HTTPS_PORT"])
        || !string.IsNullOrWhiteSpace(c["ASPNETCORE_HTTPS_PORT"])
        || new[] { c["urls"], c["URLS"], c["ASPNETCORE_URLS"] }
            .Any(u => u?.Contains("https://", StringComparison.OrdinalIgnoreCase) == true);

    public static IServiceCollection AddSecurity(this IServiceCollection services, SecuritySettings s)
    {
        if (s.HasTrustedProxies)
        {
            services.Configure<ForwardedHeadersOptions>(o =>
            {
                o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                o.KnownProxies.Clear();
                o.KnownIPNetworks.Clear(); // defaults trust loopback; only what is configured is trusted
                foreach (var p in s.KnownProxies) o.KnownProxies.Add(p);
                foreach (var n in s.KnownNetworks) o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(n));
            });
        }

        if (s.RateLimitingEnabled)
        {
            services.AddRateLimiter(o =>
            {
                o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                // Only writes are limited: POST under /api, per client IP.
                // Sign-in endpoints get their own, stricter bucket per IP (the code and attempt limits sit in the use cases).
                o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                    HttpMethods.IsPost(ctx.Request.Method) && ctx.Request.Path.StartsWithSegments("/api")
                        ? RateLimitPartition.GetFixedWindowLimiter(
                            (ctx.Request.Path.StartsWithSegments("/api/auth") ? "auth:" : "") + RateLimitKey(ctx.Connection.RemoteIpAddress),
                            key => new FixedWindowRateLimiterOptions
                            {
                                PermitLimit = key.StartsWith("auth:", StringComparison.Ordinal) ? Math.Min(s.RateLimitPermits, s.AuthRateLimitPermits) : s.RateLimitPermits,
                                Window = s.RateLimitWindow,
                                QueueLimit = 0,
                                AutoReplenishment = true,
                            })
                        : RateLimitPartition.GetNoLimiter("none"));
                o.OnRejected = async (context, ct) =>
                {
                    var http = context.HttpContext;
                    http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
                        http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retry.TotalSeconds)).ToString();
                    await http.RequestServices.GetRequiredService<IProblemDetailsService>().TryWriteAsync(new ProblemDetailsContext
                    {
                        HttpContext = http,
                        ProblemDetails =
                        {
                            Status = StatusCodes.Status429TooManyRequests,
                            Title = "Çok fazla istek",
                            Detail = "Kısa sürede çok fazla kayıt gönderildi. Lütfen biraz bekleyip tekrar deneyin.",
                        },
                    });
                };
            });
        }
        return services;
    }

    /// <summary>Adds the same headers to every response, also to error responses (set in OnStarting, because the
    /// exception handler clears headers).</summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app, bool hsts = false) => app.Use((ctx, next) =>
    {
        ctx.Response.OnStarting(() =>
        {
            var h = ctx.Response.Headers;
            h.XContentTypeOptions = "nosniff";
            h["Referrer-Policy"] = "no-referrer";
            h.XFrameOptions = "DENY";
            h.ContentSecurityPolicy = ContentSecurityPolicy;
            if (ctx.Request.Path.StartsWithSegments("/api")) h.CacheControl = "no-store";
            // UseHsts runs before the exception handler, which clears response headers on an unhandled exception;
            // this puts HSTS back on those error responses. Same exclusions as the HSTS middleware.
            if (hsts && ctx.Request.IsHttps && !h.ContainsKey(HeaderNames.StrictTransportSecurity)
                && ctx.Request.Host.Host is not ("localhost" or "127.0.0.1" or "[::1]"))
                h.StrictTransportSecurity = "max-age=2592000";
            return Task.CompletedTask;
        });
        return next();
    });

    /// <summary>Rejects API requests with a body larger than the limit: by Content-Length with a 413 ProblemDetails,
    /// and for chunked bodies by lowering Kestrel's limit (it answers 413 while the body is read).</summary>
    public static IApplicationBuilder UseApiBodyLimit(this IApplicationBuilder app, int maxBytes) => app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            if (ctx.Request.ContentLength > maxBytes)
            {
                ctx.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                await ctx.RequestServices.GetRequiredService<IProblemDetailsService>().TryWriteAsync(new ProblemDetailsContext
                {
                    HttpContext = ctx,
                    ProblemDetails = BodyTooLargeProblem(),
                });
                return;
            }
            var feature = ctx.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (feature is { IsReadOnly: false }) feature.MaxRequestBodySize = maxBytes;
        }
        await next();
    });
}
