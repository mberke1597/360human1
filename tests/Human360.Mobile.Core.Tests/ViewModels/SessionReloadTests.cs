using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;

namespace Human360.Mobile.Core.Tests.ViewModels;

/// <summary>Review round 2 of U3: late answers, concurrent loads, reload after a reset, dispatcher and cancel safety.</summary>
public class SessionReloadTests
{
    /// <summary>Delegates to a FakeHumanApi; the first types request waits for a gate and ignores the token.</summary>
    private sealed class TypesGateApi(FakeHumanApi inner, TaskCompletionSource<bool> gate) : IHumanApi
    {
        public Task<CodeRequestInfo> RequestCodeAsync(string phone, CancellationToken ct) => inner.RequestCodeAsync(phone, ct);
        public Task<AuthTokens> VerifyCodeAsync(string phone, string code, CancellationToken ct) => inner.VerifyCodeAsync(phone, code, ct);
        public Task<AuthTokens> SignInWithGoogleAsync(string idToken, CancellationToken ct) => inner.SignInWithGoogleAsync(idToken, ct);
        public Task<AuthTokens> RegisterWithEmailAsync(string fullName, string email, string password, CancellationToken ct) => inner.RegisterWithEmailAsync(fullName, email, password, ct);
        public Task<AuthTokens> SignInWithEmailAsync(string email, string password, CancellationToken ct) => inner.SignInWithEmailAsync(email, password, ct);
        public Task<AuthUser> UpdateProfileAsync(string fullName, string phone, CancellationToken ct) => inner.UpdateProfileAsync(fullName, phone, ct);
        public Task<Me> GetMeAsync(CancellationToken ct) => inner.GetMeAsync(ct);
        public Task SignOutAsync(CancellationToken ct) => inner.SignOutAsync(ct);
        public Task<IReadOnlyList<ElderListItem>> GetEldersAsync(CancellationToken ct) => inner.GetEldersAsync(ct);
        public Task<ElderListItem> CreateElderAsync(CreateElderRequest request, CancellationToken ct) => inner.CreateElderAsync(request, ct);
        public Task<Elder> RenameElderAsync(int elderId, string displayName, CancellationToken ct) => inner.RenameElderAsync(elderId, displayName, ct);
        public Task<Notice> GetCurrentNoticeAsync(CancellationToken ct) => inner.GetCurrentNoticeAsync(ct);
        public Task<ConsentRecord> RecordConsentAsync(int elderId, RecordConsentRequest request, CancellationToken ct) => inner.RecordConsentAsync(elderId, request, ct);
        public Task<IReadOnlyList<ConsentRecord>> GetConsentsAsync(int elderId, CancellationToken ct) => inner.GetConsentsAsync(elderId, ct);
        public Task<ConsentRecord> WithdrawConsentAsync(int elderId, int consentId, CancellationToken ct) => inner.WithdrawConsentAsync(elderId, consentId, ct);

        private bool _gateUsed;
        public List<int> ElderCalls { get; } = [];

        public Task<Elder> GetElderAsync(int id, CancellationToken ct)
        {
            ElderCalls.Add(id);
            return inner.GetElderAsync(id, ct);
        }

        public async Task<IReadOnlyList<MeasurementTypeInfo>> GetMeasurementTypesAsync(CancellationToken ct)
        {
            if (!_gateUsed)
            {
                _gateUsed = true;
                await gate.Task;
            }
            return await inner.GetMeasurementTypesAsync(ct);
        }

        public Task<IReadOnlyList<Measurement>> GetMeasurementsAsync(
            int elderId, MeasurementType? type, CancellationToken ct,
            DateTimeOffset? from = null, DateTimeOffset? to = null, int? limit = null) =>
            inner.GetMeasurementsAsync(elderId, type, ct, from, to, limit);

        public Task<Measurement> AddMeasurementAsync(int elderId, AddMeasurementRequest request, CancellationToken ct) =>
            inner.AddMeasurementAsync(elderId, request, ct);

        public Task<string?> GetHealthAsync(CancellationToken ct) => inner.GetHealthAsync(ct);
    }

    private static TaskCompletionSource<bool> Open()
    {
        var gate = new TaskCompletionSource<bool>();
        gate.SetResult(true);
        return gate;
    }

    [Fact]
    public async Task A_reset_while_the_badge_loads_writes_no_stale_label_and_leaves_the_header_to_reload()
    {
        var env = new TestEnv();
        var gate = new TaskCompletionSource<bool>();
        var api = new FakeHumanApi { NextHealthGate = gate, HealthProvider = "PostgreSQL" };
        var history = env.History(api);
        var load = history.LoadCommand.ExecuteAsync(null);

        env.Session.Reset(); // nobody selected, so no reload yet
        gate.SetResult(true); // the fake ignores the token and answers late
        await load;

        Assert.Null(history.DatabaseLabel);
        Assert.Equal(string.Empty, history.ElderName);

        env.Session.SelectElder(1); // the loaded list reloads, and must fetch the header again
        Assert.Equal("Ayşe Demir", history.ElderName);
        Assert.Equal("PostgreSQL", history.DatabaseLabel);
        Assert.Equal(2, api.HealthCalls);
    }

    [Fact]
    public void Reset_and_select_run_through_the_dispatcher_and_notify_from_there()
    {
        var queue = new Queue<Action>();
        var env = new TestEnv(dispatcher: queue.Enqueue);
        var received = new List<SessionChangedMessage>();
        env.Messenger.Register<object, SessionChangedMessage>(this, (_, m) => received.Add(m));

        env.Session.Reset(3);
        env.Session.SelectElder(4);

        Assert.Equal(2, queue.Count);
        Assert.Equal(0, env.Session.Generation); // nothing happened off the dispatcher
        Assert.Empty(received);

        while (queue.Count > 0) queue.Dequeue()();

        Assert.Equal(2, env.Session.Generation);
        Assert.Equal(4, env.Session.SelectedElderId);
        Assert.Equal([1, 2], received.Select(m => m.Generation));
    }

    [Fact]
    public void A_throwing_cancellation_callback_does_not_stop_the_notifications()
    {
        var env = new TestEnv();
        env.Session.Token.Register(() => throw new InvalidOperationException("boom"));
        var received = new List<SessionChangedMessage>();
        var changed = new List<string?>();
        env.Messenger.Register<object, SessionChangedMessage>(this, (_, m) => received.Add(m));
        env.Session.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        env.Session.Reset(2);

        Assert.Equal(1, env.Session.Generation);
        Assert.Equal(2, env.Session.SelectedElderId);
        Assert.Single(received);
        Assert.Contains(nameof(SessionService.SelectedElderId), changed);
        Assert.Contains(nameof(SessionService.Generation), changed);
    }

    [Fact]
    public void Snapshot_reads_generation_elder_and_token_together()
    {
        var env = new TestEnv(elderId: 5);
        var before = env.Session.Snapshot;

        env.Session.Reset(6);
        var after = env.Session.Snapshot;

        Assert.Equal((0, (int?)5), (before.Generation, before.SelectedElderId));
        Assert.True(before.Token.IsCancellationRequested);
        Assert.Equal((1, (int?)6), (after.Generation, after.SelectedElderId));
        Assert.False(after.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task A_load_started_after_a_reset_is_not_dropped_by_the_older_one_still_running()
    {
        var env = new TestEnv(elderId: 1);
        var gate = new TaskCompletionSource<bool>();
        var api = new TypesGateApi(new FakeHumanApi(), gate);
        var add = env.Add(api);
        var first = add.LoadCommand.ExecuteAsync(null); // waits for the types

        env.Session.SelectElder(2); // the form was loaded before, so it reloads itself for elder 2

        Assert.Contains(2, api.ElderCalls);
        Assert.Equal(4, add.Types.Count);
        Assert.Equal("Ayşe Demir", add.ElderName);

        gate.SetResult(true); // the old load now wakes up: it must neither duplicate types nor overwrite anything
        await first;

        Assert.Equal(4, add.Types.Count);
        Assert.Equal(4, add.TypeChoices.Count);
        Assert.Null(add.FormError);
        Assert.Equal([2], api.ElderCalls);
    }

    [Fact]
    public async Task Add_form_reloads_itself_for_the_new_elder_after_a_reset()
    {
        var env = new TestEnv(elderId: 1);
        var api = new TypesGateApi(new FakeHumanApi(), Open());
        var add = env.Add(api);
        await add.LoadCommand.ExecuteAsync(null);

        add.ValueText = "88";
        env.Session.SelectElder(2);

        Assert.Equal([1, 2], api.ElderCalls);
        Assert.Equal(string.Empty, add.ValueText);
        Assert.Equal(4, add.Types.Count);
        Assert.NotNull(add.SelectedType);
    }

    [Fact]
    public void A_view_model_that_never_loaded_does_not_load_on_a_reset()
    {
        var env = new TestEnv(elderId: 1);
        var api = new TypesGateApi(new FakeHumanApi(), Open());
        var add = env.Add(api);
        var history = env.History(new FakeHumanApi { ReadFailure = new InvalidOperationException("must not be called") });

        env.Session.SelectElder(2);

        Assert.Empty(api.ElderCalls);
        Assert.Empty(add.Types);
        Assert.Empty(history.Items);
        Assert.Null(history.ErrorMessage);
    }
}
