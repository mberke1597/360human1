using Human360.Mobile.Core.Api;

namespace Human360.Mobile.Core.Tests.Support;

/// <summary>In-memory IHumanApi that records what the view models ask for.</summary>
internal sealed class FakeHumanApi : IHumanApi
{
    private int _nextId = 100;

    public Elder Elder { get; set; } = TestData.Elder;

    public IReadOnlyList<MeasurementTypeInfo> Types { get; set; } = TestData.Types;

    public List<Measurement> Measurements { get; } = [];

    /// <summary>When set, every read fails with this exception.</summary>
    public Exception? ReadFailure { get; set; }

    /// <summary>When set, AddMeasurementAsync fails with this exception (the request is still recorded).</summary>
    public Exception? AddFailure { get; set; }

    /// <summary>When set, the next GetMeasurementsAsync call waits for this gate before answering.</summary>
    public TaskCompletionSource<bool>? NextMeasurementsGate { get; set; }

    /// <summary>When set, the next AddMeasurementAsync call waits for this gate before answering.</summary>
    public TaskCompletionSource<bool>? NextAddGate { get; set; }

    public List<AddMeasurementRequest> AddRequests { get; } = [];

    public List<MeasurementType?> MeasurementFilters { get; } = [];

    public Task<Elder> GetElderAsync(int id, CancellationToken ct) =>
        Respond(() => Elder);

    public Task<IReadOnlyList<MeasurementTypeInfo>> GetMeasurementTypesAsync(CancellationToken ct) =>
        Respond(() => Types);

    /// <summary>Every read: (type, from, to, limit).</summary>
    public List<(MeasurementType? Type, DateTimeOffset? From, DateTimeOffset? To, int? Limit)> MeasurementQueries { get; } = [];

    public Task<IReadOnlyList<Measurement>> GetMeasurementsAsync(
        int elderId, MeasurementType? type, CancellationToken ct,
        DateTimeOffset? from = null, DateTimeOffset? to = null, int? limit = null)
    {
        MeasurementFilters.Add(type);
        MeasurementQueries.Add((type, from, to, limit));
        var gate = NextMeasurementsGate;
        NextMeasurementsGate = null;
        return ReadMeasurementsAsync(type, from, to, limit, gate);
    }

    private async Task<IReadOnlyList<Measurement>> ReadMeasurementsAsync(
        MeasurementType? type, DateTimeOffset? from, DateTimeOffset? to, int? limit, TaskCompletionSource<bool>? gate)
    {
        if (gate is not null) await gate.Task;
        if (ReadFailure is { } failure) throw failure;
        return Measurements
            .Where(m => type is null || m.Type == type)
            .Where(m => from is null || m.MeasuredAt >= from)
            .Where(m => to is null || m.MeasuredAt < to)
            .OrderByDescending(m => m.MeasuredAt)
            .Take(limit ?? 500)
            .ToList();
    }

    public async Task<Measurement> AddMeasurementAsync(int elderId, AddMeasurementRequest request, CancellationToken ct)
    {
        AddRequests.Add(request);
        var gate = NextAddGate;
        NextAddGate = null;
        if (gate is not null) await gate.Task;
        if (AddFailure is { } failure) throw failure;

        var unit = TestData.Info(request.Type).Unit;
        var saved = new Measurement(
            _nextId++, elderId, request.Type, request.Value, request.SecondaryValue, unit,
            request.HealthStatus, request.Note, request.MeasuredAt ?? TestData.UtcNow, IsOutOfRange: false, ClientId: request.ClientId);
        Measurements.Add(saved);
        return saved;
    }

    /// <summary>Provider reported by GET /api/health. The real API says "InMemory" or "PostgreSQL".</summary>
    public string? HealthProvider { get; set; } = "InMemory";

    /// <summary>When set, the health check fails with this exception.</summary>
    public Exception? HealthFailure { get; set; }

    public int HealthCalls { get; private set; }

    /// <summary>When set, the next GetHealthAsync call waits for this gate (ignoring the token) before answering.</summary>
    public TaskCompletionSource<bool>? NextHealthGate { get; set; }

    public async Task<string?> GetHealthAsync(CancellationToken ct)
    {
        HealthCalls++;
        var gate = NextHealthGate;
        NextHealthGate = null;
        if (gate is not null) await gate.Task;
        return HealthFailure is { } failure ? throw failure : await Respond(() => HealthProvider);
    }

    // ---- sign-in ---------------------------------------------------------------------------

    public List<string> CodeRequests { get; } = [];
    public List<(string Phone, string Code)> Verifications { get; } = [];
    public int SignOutCalls { get; private set; }

    public Exception? RequestCodeFailure { get; set; }
    public Exception? VerifyFailure { get; set; }
    public Exception? MeFailure { get; set; }
    public Exception? SignOutFailure { get; set; }
    public int ResendAfterSeconds { get; set; } = 30;

    public AuthTokens Tokens { get; set; } = TestData.Tokens;
    public Me Me { get; set; } = TestData.MeWithDemoElder;

    public Task<CodeRequestInfo> RequestCodeAsync(string phone, CancellationToken ct)
    {
        CodeRequests.Add(phone);
        return RequestCodeFailure is { } f ? Task.FromException<CodeRequestInfo>(f)
            : Task.FromResult(new CodeRequestInfo(300, ResendAfterSeconds));
    }

    public Task<AuthTokens> VerifyCodeAsync(string phone, string code, CancellationToken ct)
    {
        Verifications.Add((phone, code));
        return VerifyFailure is { } f ? Task.FromException<AuthTokens>(f) : Task.FromResult(Tokens);
    }

    public int MeCalls { get; private set; }

    public Task<Me> GetMeAsync(CancellationToken ct)
    {
        MeCalls++;
        return MeFailure is { } f ? Task.FromException<Me>(f) : Task.FromResult(Me);
    }

    public List<string> GoogleTokens { get; } = [];
    public List<(string FullName, string Email, string Password)> Registrations { get; } = [];
    public List<(string Email, string Password)> EmailSignIns { get; } = [];
    public List<(string FullName, string Phone)> ProfileUpdates { get; } = [];
    public Exception? GoogleFailure { get; set; }
    public Exception? RegisterFailure { get; set; }
    public Exception? EmailSignInFailure { get; set; }
    public Exception? ProfileFailure { get; set; }

    public Task<AuthTokens> SignInWithGoogleAsync(string idToken, CancellationToken ct)
    {
        GoogleTokens.Add(idToken);
        return GoogleFailure is { } f ? Task.FromException<AuthTokens>(f) : Task.FromResult(Tokens);
    }

    public Task<AuthTokens> RegisterWithEmailAsync(string fullName, string email, string password, CancellationToken ct)
    {
        Registrations.Add((fullName, email, password));
        return RegisterFailure is { } f ? Task.FromException<AuthTokens>(f) : Task.FromResult(Tokens);
    }

    public Task<AuthTokens> SignInWithEmailAsync(string email, string password, CancellationToken ct)
    {
        EmailSignIns.Add((email, password));
        return EmailSignInFailure is { } f ? Task.FromException<AuthTokens>(f) : Task.FromResult(Tokens);
    }

    public Task<AuthUser> UpdateProfileAsync(string fullName, string phone, CancellationToken ct)
    {
        ProfileUpdates.Add((fullName, phone));
        return ProfileFailure is { } f ? Task.FromException<AuthUser>(f)
            : Task.FromResult(new AuthUser(7, fullName, null, phone, false, true));
    }

    public Task SignOutAsync(CancellationToken ct)
    {
        SignOutCalls++;
        return SignOutFailure is { } f ? Task.FromException(f) : Task.CompletedTask;
    }

    // ---- elders and consents (P3) ----------------------------------------------------------

    public List<ElderListItem> Elders { get; } = [new ElderListItem(1, "Ayşe Demir", 1948, "Owner", ElderConsentStatus.Active)];

    public Notice Notice { get; set; } = new("2026-12-taslak-1", "abc123", "TASLAK - aydınlatma metni.", true);

    public List<ConsentRecord> Consents { get; } = [];

    public List<RecordConsentRequest> ConsentRequests { get; } = [];
    public List<CreateElderRequest> CreateRequests { get; } = [];
    public List<(int ElderId, string Name)> RenameRequests { get; } = [];
    public List<(int ElderId, int ConsentId)> WithdrawRequests { get; } = [];
    public int NoticeCalls { get; private set; }
    public int EldersCalls { get; private set; }

    public Exception? EldersFailure { get; set; }
    public Exception? CreateFailure { get; set; }
    public Exception? NoticeFailure { get; set; }
    public Exception? ConsentFailure { get; set; }
    public Exception? RenameFailure { get; set; }
    public Exception? WithdrawFailure { get; set; }

    public Task<IReadOnlyList<ElderListItem>> GetEldersAsync(CancellationToken ct)
    {
        EldersCalls++;
        return EldersFailure is { } f ? Task.FromException<IReadOnlyList<ElderListItem>>(f)
            : Task.FromResult<IReadOnlyList<ElderListItem>>(Elders.ToList());
    }

    public Task<ElderListItem> CreateElderAsync(CreateElderRequest request, CancellationToken ct)
    {
        CreateRequests.Add(request);
        if (CreateFailure is { } f) return Task.FromException<ElderListItem>(f);
        var created = new ElderListItem(Elders.Count == 0 ? 1 : Elders.Max(e => e.Id) + 1, request.DisplayName, request.BirthYear, "Owner", ElderConsentStatus.None);
        Elders.Add(created);
        return Task.FromResult(created);
    }

    public Task<Elder> RenameElderAsync(int elderId, string displayName, CancellationToken ct)
    {
        RenameRequests.Add((elderId, displayName));
        if (RenameFailure is { } f) return Task.FromException<Elder>(f);
        var i = Elders.FindIndex(e => e.Id == elderId);
        if (i >= 0) Elders[i] = Elders[i] with { DisplayName = displayName };
        return Task.FromResult(new Elder(elderId, displayName, null, null));
    }

    public Task<Notice> GetCurrentNoticeAsync(CancellationToken ct)
    {
        NoticeCalls++;
        return NoticeFailure is { } f ? Task.FromException<Notice>(f) : Task.FromResult(Notice);
    }

    public Task<ConsentRecord> RecordConsentAsync(int elderId, RecordConsentRequest request, CancellationToken ct)
    {
        ConsentRequests.Add(request);
        if (ConsentFailure is { } f) return Task.FromException<ConsentRecord>(f);
        var record = new ConsentRecord(
            Consents.Count + 1, elderId, request.Subject, request.RepresentativeName, request.RepresentativeRelation,
            request.AttestationConfirmed ?? false, request.NoticeVersion, request.NoticeHash, request.Purposes,
            ConsentRecordStatus.Active, TestData.UtcNow, null);
        Consents.Add(record);
        SetStatus(elderId);
        return Task.FromResult(record);
    }

    public Task<IReadOnlyList<ConsentRecord>> GetConsentsAsync(int elderId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ConsentRecord>>(Consents.Where(c => c.ElderId == elderId).OrderByDescending(c => c.Id).ToList());

    public Task<ConsentRecord> WithdrawConsentAsync(int elderId, int consentId, CancellationToken ct)
    {
        WithdrawRequests.Add((elderId, consentId));
        if (WithdrawFailure is { } f) return Task.FromException<ConsentRecord>(f);
        var i = Consents.FindIndex(c => c.Id == consentId);
        Consents[i] = Consents[i] with { Status = ConsentRecordStatus.Withdrawn, WithdrawnAt = TestData.UtcNow };
        SetStatus(elderId);
        return Task.FromResult(Consents[i]);
    }

    private void SetStatus(int elderId)
    {
        var mine = Consents.Where(c => c.ElderId == elderId).ToList();
        var status = mine.Any(c => c.Status == ConsentRecordStatus.Active) ? ElderConsentStatus.Active
            : mine.Count > 0 ? ElderConsentStatus.Withdrawn : ElderConsentStatus.None;
        var i = Elders.FindIndex(e => e.Id == elderId);
        if (i >= 0) Elders[i] = Elders[i] with { ConsentStatus = status };
    }

    private Task<T> Respond<T>(Func<T> produce) =>
        ReadFailure is { } ex ? Task.FromException<T>(ex) : Task.FromResult(produce());
}
