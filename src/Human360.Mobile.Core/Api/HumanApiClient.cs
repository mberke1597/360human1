using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization.Metadata;

namespace Human360.Mobile.Core.Api;

/// <summary>
/// HttpClient implementation of <see cref="IHumanApi"/>. The caller sets <c>HttpClient.BaseAddress</c>
/// (see <see cref="ApiOptions"/>). Paths are relative without a leading slash, so a base path is kept.
/// </summary>
public sealed class HumanApiClient(HttpClient http) : IHumanApi
{
    private const string ConflictDetailFallback = "Bu kayıt kimliği farklı bir ölçüm için kullanılmış.";
    private const string ValidationTitleFallback = "Doğrulama hatası";

    public Task<Elder> GetElderAsync(int id, CancellationToken ct) =>
        GetAsync($"api/elders/{id}", HumanApiJsonContext.Default.Elder, ct);

    public Task<IReadOnlyList<MeasurementTypeInfo>> GetMeasurementTypesAsync(CancellationToken ct) =>
        GetAsync("api/measurement-types", HumanApiJsonContext.Default.IReadOnlyListMeasurementTypeInfo, ct);

    public Task<IReadOnlyList<Measurement>> GetMeasurementsAsync(
        int elderId, MeasurementType? type, CancellationToken ct,
        DateTimeOffset? from = null, DateTimeOffset? to = null, int? limit = null)
    {
        var parts = new List<string>(4);
        if (type is { } t) parts.Add($"type={t}");
        // UTC with "Z": no "+" to percent-encode (api-contract.md requires an explicit offset).
        if (from is { } f) parts.Add($"from={FormatUtc(f)}");
        if (to is { } u) parts.Add($"to={FormatUtc(u)}");
        if (limit is { } l) parts.Add($"limit={l.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
        var query = parts.Count == 0 ? string.Empty : "?" + string.Join('&', parts);
        return GetAsync($"api/elders/{elderId}/measurements{query}", HumanApiJsonContext.Default.IReadOnlyListMeasurement, ct);
    }

    public async Task<Measurement> AddMeasurementAsync(
        int elderId, AddMeasurementRequest request, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"api/elders/{elderId}/measurements")
        {
            Content = JsonContent.Create(request, HumanApiJsonContext.Default.AddMeasurementRequest),
        };
        message.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        return await ExecuteAsync(message, HumanApiJsonContext.Default.Measurement, ct, isSave: true);
    }

    public Task<IReadOnlyList<ElderListItem>> GetEldersAsync(CancellationToken ct) =>
        GetAsync("api/elders", HumanApiJsonContext.Default.IReadOnlyListElderListItem, ct);

    public async Task<ElderListItem> CreateElderAsync(CreateElderRequest request, CancellationToken ct)
    {
        using var message = Post("api/elders", JsonContent.Create(request, HumanApiJsonContext.Default.CreateElderRequest));
        return await ExecuteAsync(message, HumanApiJsonContext.Default.ElderListItem, ct);
    }

    public async Task<Elder> RenameElderAsync(int elderId, string displayName, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Patch, $"api/elders/{elderId}")
        {
            Content = JsonContent.Create(new RenameElderBody(displayName), HumanApiJsonContext.Default.RenameElderBody),
        };
        message.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        return await ExecuteAsync(message, HumanApiJsonContext.Default.Elder, ct);
    }

    public Task<Notice> GetCurrentNoticeAsync(CancellationToken ct) =>
        GetAsync("api/notices/current", HumanApiJsonContext.Default.Notice, ct);

    public async Task<ConsentRecord> RecordConsentAsync(int elderId, RecordConsentRequest request, CancellationToken ct)
    {
        using var message = Post($"api/elders/{elderId}/consents", JsonContent.Create(request, HumanApiJsonContext.Default.RecordConsentRequest));
        return await ExecuteAsync(message, HumanApiJsonContext.Default.ConsentRecord, ct);
    }

    public Task<IReadOnlyList<ConsentRecord>> GetConsentsAsync(int elderId, CancellationToken ct) =>
        GetAsync($"api/elders/{elderId}/consents", HumanApiJsonContext.Default.IReadOnlyListConsentRecord, ct);

    public async Task<ConsentRecord> WithdrawConsentAsync(int elderId, int consentId, CancellationToken ct)
    {
        using var message = Post($"api/elders/{elderId}/consents/{consentId}/withdraw", null);
        return await ExecuteAsync(message, HumanApiJsonContext.Default.ConsentRecord, ct);
    }

    public async Task<string?> GetHealthAsync(CancellationToken ct)
    {
        var health = await GetAsync("api/health", HumanApiJsonContext.Default.HealthResponse, ct);
        return health.Database;
    }

    public async Task<CodeRequestInfo> RequestCodeAsync(string phone, CancellationToken ct)
    {
        using var message = Post("api/auth/request-code", JsonContent.Create(new RequestCodeBody(phone), HumanApiJsonContext.Default.RequestCodeBody));
        return await ExecuteAsync(message, HumanApiJsonContext.Default.CodeRequestInfo, ct);
    }

    public async Task<AuthTokens> VerifyCodeAsync(string phone, string code, CancellationToken ct)
    {
        using var message = Post("api/auth/verify-code", JsonContent.Create(new VerifyCodeBody(phone, code), HumanApiJsonContext.Default.VerifyCodeBody));
        return await ExecuteAsync(message, HumanApiJsonContext.Default.AuthTokens, ct);
    }

    public async Task<AuthTokens> SignInWithGoogleAsync(string idToken, CancellationToken ct)
    {
        using var message = Post("api/auth/google", JsonContent.Create(new GoogleSignInBody(idToken), HumanApiJsonContext.Default.GoogleSignInBody));
        return await ExecuteSignInAsync(message, HumanApiJsonContext.Default.AuthTokens, ct);
    }

    public async Task<AuthTokens> RegisterWithEmailAsync(string fullName, string email, string password, CancellationToken ct)
    {
        using var message = Post("api/auth/email/register", JsonContent.Create(new EmailRegisterBody(email, password, fullName), HumanApiJsonContext.Default.EmailRegisterBody));
        return await ExecuteSignInAsync(message, HumanApiJsonContext.Default.AuthTokens, ct);
    }

    public async Task<AuthTokens> SignInWithEmailAsync(string email, string password, CancellationToken ct)
    {
        using var message = Post("api/auth/email/sign-in", JsonContent.Create(new EmailSignInBody(email, password), HumanApiJsonContext.Default.EmailSignInBody));
        return await ExecuteSignInAsync(message, HumanApiJsonContext.Default.AuthTokens, ct);
    }

    public async Task<AuthUser> UpdateProfileAsync(string fullName, string phone, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, "api/me/profile")
        {
            Content = JsonContent.Create(new ProfileBody(fullName, phone), HumanApiJsonContext.Default.ProfileBody),
        };
        message.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        return await ExecuteAsync(message, HumanApiJsonContext.Default.AuthUser, ct);
    }

    /// <summary>Sign-in calls: a 401, 409 (account exists) or 503 here is not "session expired" or "unreachable"; the server's own Turkish text is kept.</summary>
    private async Task<T> ExecuteSignInAsync<T>(HttpRequestMessage request, JsonTypeInfo<T> typeInfo, CancellationToken ct)
    {
        using HttpResponseMessage response = await SendAsync(request, ct);
        if (response.IsSuccessStatusCode) return await ReadBodyAsync(response, typeInfo, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.ServiceUnavailable or HttpStatusCode.Conflict)
        {
            var notConfigured = response.StatusCode == HttpStatusCode.ServiceUnavailable;
            throw new ApiSignInException(
                await ReadDetailAsync(response, ct) ?? (notConfigured ? "Giriş şu anda kullanılamıyor." : "Giriş doğrulanamadı."), notConfigured);
        }
        throw await ToExceptionAsync(response, isSave: false, ct);
    }

    public Task<Me> GetMeAsync(CancellationToken ct) => GetAsync("api/me", HumanApiJsonContext.Default.Me, ct);

    public async Task SignOutAsync(CancellationToken ct)
    {
        using var message = Post("api/auth/sign-out", null);
        using var response = await SendAsync(message, ct);
        if (!response.IsSuccessStatusCode) throw await ToExceptionAsync(response, isSave: false, ct);
    }

    private static HttpRequestMessage Post(string path, HttpContent? content)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = content };
        message.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        return message;
    }

    private static string FormatUtc(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private async Task<T> GetAsync<T>(string path, JsonTypeInfo<T> typeInfo, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, path);
        message.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        return await ExecuteAsync(message, typeInfo, ct);
    }

    private async Task<T> ExecuteAsync<T>(HttpRequestMessage request, JsonTypeInfo<T> typeInfo, CancellationToken ct, bool isSave = false)
    {
        using HttpResponseMessage response = await SendAsync(request, ct);
        if (response.IsSuccessStatusCode)
        {
            return await ReadBodyAsync(response, typeInfo, ct);
        }
        throw await ToExceptionAsync(response, isSave, ct);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            return await http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new ApiUnavailableException(ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // HttpClient timeout: the caller did not cancel, so it is a network problem.
            throw new ApiUnavailableException(ex);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UriFormatException or NotSupportedException)
        {
            // Missing BaseAddress, malformed URI or unsupported request setup.
            throw new ApiUnavailableException(ex);
        }
    }

    private static async Task<T> ReadBodyAsync<T>(HttpResponseMessage response, JsonTypeInfo<T> typeInfo, CancellationToken ct)
    {
        try
        {
            var value = await response.Content.ReadFromJsonAsync(typeInfo, ct);
            return value ?? throw new ApiUnavailableException();
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        {
            // NotSupportedException: the body is not JSON (for example text/html from a proxy).
            throw new ApiUnavailableException(ex);
        }
    }

    private static async Task<HumanApiException> ToExceptionAsync(HttpResponseMessage response, bool isSave, CancellationToken ct)
    {
        switch (response.StatusCode)
        {
            case HttpStatusCode.BadRequest:
                var (title, errors) = await ReadProblemAsync(response, ct);
                return new ApiValidationException(title ?? ValidationTitleFallback, errors);
            case HttpStatusCode.NotFound:
                return new ApiNotFoundException();
            case HttpStatusCode.Conflict when isSave:
                return new ApiConsentRequiredException();
            case HttpStatusCode.UnprocessableEntity when isSave:
                return new ApiConflictException(await ReadDetailAsync(response, ct) ?? ConflictDetailFallback);
            case HttpStatusCode.ServiceUnavailable when isSave:
                return new ApiRetryableException();
            case HttpStatusCode.Unauthorized:
                return new ApiUnauthorizedException();
            case HttpStatusCode.Forbidden:
                return new ApiForbiddenException();
            case HttpStatusCode.RequestEntityTooLarge:
                return new ApiPayloadTooLargeException();
            case HttpStatusCode.TooManyRequests:
                return new ApiRateLimitedException();
            case HttpStatusCode.ServiceUnavailable:
                // A read that finds the server down is "unreachable"; only a save has a retry text of its own (above).
                return new ApiUnavailableException();
            case >= HttpStatusCode.InternalServerError:
                return new ApiServerErrorException();
            default:
                return new ApiUnavailableException();
        }
    }

    private static async Task<string?> ReadDetailAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync(HumanApiJsonContext.Default.ProblemResponse, ct);
            return string.IsNullOrWhiteSpace(problem?.Detail) ? null : problem.Detail;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        {
            return null;
        }
    }

    private static async Task<(string? Title, IReadOnlyDictionary<string, string[]> Errors)> ReadProblemAsync(
        HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync(HumanApiJsonContext.Default.ProblemResponse, ct);
            return (problem?.Title, NormaliseErrors(problem?.Errors));
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or NotSupportedException)
        {
            // The 400 body is not a readable problem document: keep the fallback title, no field errors.
            return (null, new Dictionary<string, string[]>());
        }
    }

    /// <summary>Merges keys such as "$.Value" or "value" into camelCase field names with their messages.</summary>
    private static IReadOnlyDictionary<string, string[]> NormaliseErrors(
        IReadOnlyDictionary<string, string[]>? raw)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (rawKey, messages) in raw ?? new Dictionary<string, string[]>())
        {
            var key = NormaliseKey(rawKey);
            if (!result.TryGetValue(key, out var list))
            {
                list = new List<string>();
                result[key] = list;
            }
            list.AddRange((messages ?? []).Where(m => !string.IsNullOrWhiteSpace(m)));
        }
        return result.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal);
    }

    private static string NormaliseKey(string raw)
    {
        var trimmed = raw.StartsWith("$.", StringComparison.Ordinal) ? raw[2..]
            : raw.StartsWith('$') ? raw[1..]
            : raw;
        var last = trimmed.Split('.').Last();
        return last.Length == 0 ? raw : char.ToLowerInvariant(last[0]) + last[1..];
    }
}
