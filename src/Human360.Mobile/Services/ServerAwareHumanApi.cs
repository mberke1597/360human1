using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Auth;

namespace Human360.Mobile.Services;

/// <summary>
/// IHumanApi that follows the server address. After the address changes, the next call uses a new HttpClient.
/// Calls already in flight keep the old one, so nothing is disposed under them.
/// </summary>
public sealed class ServerAwareHumanApi : IHumanApi
{
    private readonly ServerSettings _settings;
    private readonly ITokenStore _store;
    private readonly Func<Task> _onSessionEnded;
    private volatile HumanApiClient _client;

    /// <param name="store">Where the tokens are kept; the handler reads them for every request.</param>
    /// <param name="onSessionEnded">Runs when a 401 cannot be refreshed (the app signs out locally).</param>
    public ServerAwareHumanApi(ServerSettings settings, ITokenStore store, Func<Task> onSessionEnded)
    {
        _settings = settings;
        _store = store;
        _onSessionEnded = onSessionEnded;
        _client = NewClient();
        settings.Changed += (_, _) => _client = NewClient();
    }

    private HumanApiClient NewClient() => new(_settings.CreateHttpClient(
        new BearerTokenHandler(_store, _settings.BaseAddress, _onSessionEnded)));

    public Task<Elder> GetElderAsync(int id, CancellationToken ct) =>
        _client.GetElderAsync(id, ct);

    public Task<IReadOnlyList<MeasurementTypeInfo>> GetMeasurementTypesAsync(CancellationToken ct) =>
        _client.GetMeasurementTypesAsync(ct);

    public Task<IReadOnlyList<Measurement>> GetMeasurementsAsync(
        int elderId, MeasurementType? type, CancellationToken ct,
        DateTimeOffset? from = null, DateTimeOffset? to = null, int? limit = null) =>
        _client.GetMeasurementsAsync(elderId, type, ct, from, to, limit);

    public Task<Measurement> AddMeasurementAsync(int elderId, AddMeasurementRequest request, CancellationToken ct) =>
        _client.AddMeasurementAsync(elderId, request, ct);

    public Task<string?> GetHealthAsync(CancellationToken ct) =>
        _client.GetHealthAsync(ct);

    public Task<CodeRequestInfo> RequestCodeAsync(string phone, CancellationToken ct) =>
        _client.RequestCodeAsync(phone, ct);

    public Task<AuthTokens> VerifyCodeAsync(string phone, string code, CancellationToken ct) =>
        _client.VerifyCodeAsync(phone, code, ct);

    public Task<AuthTokens> SignInWithGoogleAsync(string idToken, CancellationToken ct) =>
        _client.SignInWithGoogleAsync(idToken, ct);

    public Task<AuthTokens> RegisterWithEmailAsync(string fullName, string email, string password, CancellationToken ct) =>
        _client.RegisterWithEmailAsync(fullName, email, password, ct);

    public Task<AuthTokens> SignInWithEmailAsync(string email, string password, CancellationToken ct) =>
        _client.SignInWithEmailAsync(email, password, ct);

    public Task<AuthUser> UpdateProfileAsync(string fullName, string phone, CancellationToken ct) =>
        _client.UpdateProfileAsync(fullName, phone, ct);

    public Task<Me> GetMeAsync(CancellationToken ct) =>
        _client.GetMeAsync(ct);

    public Task SignOutAsync(CancellationToken ct) =>
        _client.SignOutAsync(ct);

    public Task<IReadOnlyList<ElderListItem>> GetEldersAsync(CancellationToken ct) =>
        _client.GetEldersAsync(ct);

    public Task<ElderListItem> CreateElderAsync(CreateElderRequest request, CancellationToken ct) =>
        _client.CreateElderAsync(request, ct);

    public Task<Elder> RenameElderAsync(int elderId, string displayName, CancellationToken ct) =>
        _client.RenameElderAsync(elderId, displayName, ct);

    public Task<Notice> GetCurrentNoticeAsync(CancellationToken ct) =>
        _client.GetCurrentNoticeAsync(ct);

    public Task<ConsentRecord> RecordConsentAsync(int elderId, RecordConsentRequest request, CancellationToken ct) =>
        _client.RecordConsentAsync(elderId, request, ct);

    public Task<IReadOnlyList<ConsentRecord>> GetConsentsAsync(int elderId, CancellationToken ct) =>
        _client.GetConsentsAsync(elderId, ct);

    public Task<ConsentRecord> WithdrawConsentAsync(int elderId, int consentId, CancellationToken ct) =>
        _client.WithdrawConsentAsync(elderId, consentId, ct);
}
