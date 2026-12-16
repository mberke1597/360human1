using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Human360.Mobile.Core.Api;

namespace Human360.Mobile.Core.Auth;

/// <summary>
/// Adds the access token to requests for the API host and, when the server answers 401, refreshes the tokens once
/// (single-flight: parallel 401s share one refresh) and repeats the request once (M9 items 3 and 4).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>The token goes only to the configured API host (scheme, host and port), never anywhere else.</item>
/// <item>The sign-in endpoints (request-code, verify-code, refresh) are sent without a token and never refreshed.</item>
/// <item>A refresh the server rejects (401 or 400) ends the session: the store is wiped and
/// <c>onSessionEnded</c> runs (the app resets <c>SessionService</c> and shows the sign-in screen). The original 401 is returned.</item>
/// <item>A refresh that fails for another reason (no network, 5xx, 429) keeps the tokens and surfaces as a network error:
/// the user stays signed in and can retry.</item>
/// <item>Request bodies are buffered so the retry can send them again.</item>
/// </list>
/// </remarks>
public sealed class BearerTokenHandler(ITokenStore store, Uri apiBase, Func<Task> onSessionEnded) : DelegatingHandler
{
    private const string RefreshPath = "api/auth/refresh";
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (!IsApiHost(request.RequestUri) || IsAuthEndpoint(request.RequestUri!))
            return await base.SendAsync(request, ct);

        if (request.Content is not null) await request.Content.LoadIntoBufferAsync(ct);

        var session = await store.GetAsync();
        var usedToken = session?.AccessToken;
        var first = await SendWithTokenAsync(request, usedToken, ct);
        if (first.StatusCode != HttpStatusCode.Unauthorized) return first;

        var newToken = await RefreshAsync(usedToken, ct);
        if (newToken is null) return first; // session ended (or nothing to refresh): hand the 401 to the caller

        first.Dispose();
        return await SendWithTokenAsync(request, newToken, ct);
    }

    private async Task<HttpResponseMessage> SendWithTokenAsync(HttpRequestMessage original, string? token, CancellationToken ct)
    {
        using var copy = await CloneAsync(original, ct);
        copy.Headers.Authorization = string.IsNullOrEmpty(token) ? null : new AuthenticationHeaderValue("Bearer", token);
        return await base.SendAsync(copy, ct);
    }

    /// <summary>The access token to retry with, or null when the session is over.</summary>
    private async Task<string?> RefreshAsync(string? usedToken, CancellationToken ct)
    {
        await _refreshGate.WaitAsync(ct);
        try
        {
            var current = await store.GetAsync();
            if (current is null)
            {
                await onSessionEnded();
                return null;
            }
            // Another request refreshed while this one waited: use its token, do not spend the refresh token again.
            if (current.AccessToken != usedToken) return current.AccessToken;

            using var refresh = new HttpRequestMessage(HttpMethod.Post, new Uri(apiBase, RefreshPath))
            {
                Content = JsonContent.Create(new RefreshBody(current.RefreshToken), HumanApiJsonContext.Default.RefreshBody),
            };
            refresh.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await base.SendAsync(refresh, ct); // network errors propagate: tokens stay

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.BadRequest)
            {
                await store.ClearAsync();
                await onSessionEnded();
                return null;
            }
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Token refresh failed with status {(int)response.StatusCode}.");

            var tokens = await response.Content.ReadFromJsonAsync(HumanApiJsonContext.Default.AuthTokens, ct)
                ?? throw new HttpRequestException("Token refresh returned no body.");
            await store.SetAsync(current.WithTokens(tokens));
            return tokens.AccessToken;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private bool IsApiHost(Uri? uri) =>
        uri is not null && uri.IsAbsoluteUri
        && string.Equals(uri.Scheme, apiBase.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(uri.Host, apiBase.Host, StringComparison.OrdinalIgnoreCase)
        && uri.Port == apiBase.Port;

    private bool IsAuthEndpoint(Uri uri)
    {
        var path = uri.AbsolutePath;
        var prefix = apiBase.AbsolutePath.TrimEnd('/') + "/api/auth/";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && !path.EndsWith("/sign-out", StringComparison.OrdinalIgnoreCase); // sign-out needs the token
    }

    private static async Task<HttpRequestMessage> CloneAsync(HttpRequestMessage source, CancellationToken ct)
    {
        var copy = new HttpRequestMessage(source.Method, source.RequestUri) { Version = source.Version };
        foreach (var header in source.Headers.Where(h => h.Key != "Authorization")) copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
        if (source.Content is not null)
        {
            var bytes = await source.Content.ReadAsByteArrayAsync(ct);
            copy.Content = new ByteArrayContent(bytes);
            foreach (var header in source.Content.Headers) copy.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        return copy;
    }
}
