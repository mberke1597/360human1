using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.ViewModels;

/// <summary>How the view models follow the session (D40): selected elder, reset, generation and elder-tagged messages.</summary>
public class SessionViewModelTests
{
    /// <summary>Records the elder id of every call, per call kind.</summary>
    private sealed class ElderRecordingApi : IHumanApi
    {
        public Task<CodeRequestInfo> RequestCodeAsync(string phone, CancellationToken ct) => _inner.RequestCodeAsync(phone, ct);
        public Task<AuthTokens> VerifyCodeAsync(string phone, string code, CancellationToken ct) => _inner.VerifyCodeAsync(phone, code, ct);
        public Task<AuthTokens> SignInWithGoogleAsync(string idToken, CancellationToken ct) => _inner.SignInWithGoogleAsync(idToken, ct);
        public Task<AuthTokens> RegisterWithEmailAsync(string fullName, string email, string password, CancellationToken ct) => _inner.RegisterWithEmailAsync(fullName, email, password, ct);
        public Task<AuthTokens> SignInWithEmailAsync(string email, string password, CancellationToken ct) => _inner.SignInWithEmailAsync(email, password, ct);
        public Task<AuthUser> UpdateProfileAsync(string fullName, string phone, CancellationToken ct) => _inner.UpdateProfileAsync(fullName, phone, ct);
        public Task<Me> GetMeAsync(CancellationToken ct) => _inner.GetMeAsync(ct);
        public Task SignOutAsync(CancellationToken ct) => _inner.SignOutAsync(ct);
        public Task<IReadOnlyList<ElderListItem>> GetEldersAsync(CancellationToken ct) => _inner.GetEldersAsync(ct);
        public Task<ElderListItem> CreateElderAsync(CreateElderRequest request, CancellationToken ct) => _inner.CreateElderAsync(request, ct);
        public Task<Elder> RenameElderAsync(int elderId, string displayName, CancellationToken ct) => _inner.RenameElderAsync(elderId, displayName, ct);
        public Task<Notice> GetCurrentNoticeAsync(CancellationToken ct) => _inner.GetCurrentNoticeAsync(ct);
        public Task<ConsentRecord> RecordConsentAsync(int elderId, RecordConsentRequest request, CancellationToken ct) => _inner.RecordConsentAsync(elderId, request, ct);
        public Task<IReadOnlyList<ConsentRecord>> GetConsentsAsync(int elderId, CancellationToken ct) => _inner.GetConsentsAsync(elderId, ct);
        public Task<ConsentRecord> WithdrawConsentAsync(int elderId, int consentId, CancellationToken ct) => _inner.WithdrawConsentAsync(elderId, consentId, ct);

        private readonly FakeHumanApi _inner = new();
        public List<int> ElderCalls { get; } = [];
        public List<int> MeasurementCalls { get; } = [];
        public List<int> AddCalls { get; } = [];
        public List<CancellationToken> Tokens { get; } = [];
        public TaskCompletionSource<bool>? NextAddGate { get => _inner.NextAddGate; set => _inner.NextAddGate = value; }

        public Task<Elder> GetElderAsync(int id, CancellationToken ct)
        {
            ElderCalls.Add(id);
            Tokens.Add(ct);
            return _inner.GetElderAsync(id, ct);
        }

        public Task<IReadOnlyList<MeasurementTypeInfo>> GetMeasurementTypesAsync(CancellationToken ct) =>
            _inner.GetMeasurementTypesAsync(ct);

        public Task<IReadOnlyList<Measurement>> GetMeasurementsAsync(
            int elderId, MeasurementType? type, CancellationToken ct,
            DateTimeOffset? from = null, DateTimeOffset? to = null, int? limit = null)
        {
            MeasurementCalls.Add(elderId);
            Tokens.Add(ct);
            return _inner.GetMeasurementsAsync(elderId, type, ct, from, to, limit);
        }

        public Task<Measurement> AddMeasurementAsync(int elderId, AddMeasurementRequest request, CancellationToken ct)
        {
            AddCalls.Add(elderId);
            Tokens.Add(ct);
            return _inner.AddMeasurementAsync(elderId, request, ct);
        }

        public Task<string?> GetHealthAsync(CancellationToken ct) => _inner.GetHealthAsync(ct);
    }

    private static async Task Fill(AddMeasurementViewModel vm)
    {
        await vm.LoadCommand.ExecuteAsync(null);
        vm.ValueText = "80";
        vm.SelectedHealthStatus = HealthStatus.Good;
    }

    private static async Task Settle(HistoryViewModel vm)
    {
        for (var i = 0; i < 50 && vm.IsBusy; i++) await Task.Delay(10);
    }

    [Fact]
    public async Task View_models_use_the_selected_elder_of_the_session()
    {
        var env = new TestEnv(elderId: 5);
        var api = new ElderRecordingApi();
        var add = env.Add(api);
        var history = env.History(api);

        await Fill(add);
        await add.SaveCommand.ExecuteAsync(null);
        await history.LoadCommand.ExecuteAsync(null);

        Assert.Equal([5], api.AddCalls);
        Assert.Contains(5, api.MeasurementCalls);
        Assert.All(api.ElderCalls, id => Assert.Equal(5, id));
    }

    [Fact]
    public async Task Selecting_another_elder_reloads_header_and_rows_for_that_elder()
    {
        var env = new TestEnv(elderId: 1);
        var api = new ElderRecordingApi();
        var history = env.History(api);
        await history.LoadCommand.ExecuteAsync(null);

        env.Session.SelectElder(2); // a loaded list reloads itself for the new elder

        Assert.Equal([1, 2], api.ElderCalls);
        Assert.Equal([1, 2], api.MeasurementCalls);
    }

    [Fact]
    public async Task Generation_change_without_a_message_still_reloads_in_the_add_form()
    {
        // A view model that missed the message (created later, or the message was lost) notices the new generation itself.
        var env = new TestEnv(elderId: 1);
        var api = new ElderRecordingApi();
        var add = env.Add(api);
        await add.LoadCommand.ExecuteAsync(null);
        add.ValueText = "77";
        env.Messenger.UnregisterAll(add); // simulate a view model that never got the message

        env.Session.Reset(1); // same elder, new generation
        Assert.Equal("77", add.ValueText); // no message, nothing cleared yet
        await add.LoadCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, add.ValueText);
        Assert.Equal([1, 1], api.ElderCalls);
    }

    [Fact]
    public async Task Reset_clears_both_view_models()
    {
        var env = new TestEnv();
        var api = new FakeHumanApi();
        api.Measurements.Add(new Measurement(
            1, 1, MeasurementType.Pulse, 70, null, "bpm", HealthStatus.Good, null, TestData.UtcNow, false));
        var add = env.Add(api);
        var history = env.History(api);
        await Fill(add);
        add.Note = "not";
        add.UseCustomTime = true;
        await history.LoadCommand.ExecuteAsync(null);
        history.SelectedFilter = MeasurementType.Pulse;
        await Settle(history);
        api.AddFailure = new ApiUnavailableException();
        await add.SaveCommand.ExecuteAsync(null); // leaves a form error and a pending clientId
        Assert.NotNull(add.FormError);
        Assert.NotEmpty(history.Items);

        env.Session.Reset();

        Assert.Empty(add.Types);
        Assert.Empty(add.TypeChoices);
        Assert.Null(add.SelectedType);
        Assert.Equal(string.Empty, add.ElderName);
        Assert.Equal(string.Empty, add.ValueText);
        Assert.Equal(string.Empty, add.Note);
        Assert.Null(add.SelectedHealthStatus);
        Assert.False(add.UseCustomTime);
        Assert.Null(add.FormError);
        Assert.Null(add.SuccessMessage);

        Assert.Empty(history.Items);
        Assert.Empty(history.Types);
        Assert.Single(history.Filters);
        Assert.Null(history.SelectedFilter);
        Assert.True(history.Filters[0].IsSelected);
        Assert.Equal(string.Empty, history.ElderName);
        Assert.Equal(string.Empty, history.CountText);
        Assert.Null(history.ErrorMessage);
        Assert.Null(history.DatabaseLabel);
        Assert.False(history.IsEmpty);
    }

    [Fact]
    public async Task Reset_drops_the_pending_client_id_so_the_next_save_gets_a_new_one()
    {
        var env = new TestEnv();
        var api = new FakeHumanApi();
        var ids = new List<Guid>();
        var add = env.Add(api, newId: () => { var id = Guid.NewGuid(); ids.Add(id); return id; });
        await Fill(add);
        api.AddFailure = new ApiUnavailableException();
        await add.SaveCommand.ExecuteAsync(null);

        env.Session.Reset(1);
        api.AddFailure = null;
        await Fill(add);
        await add.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, ids.Count);
        Assert.NotEqual(ids[0], api.AddRequests[1].ClientId);
    }

    [Fact]
    public async Task Reset_without_an_elder_shows_a_message_instead_of_calling_the_server()
    {
        var env = new TestEnv();
        var api = new ElderRecordingApi();
        var add = env.Add(api);
        var history = env.History(api);

        env.Session.Reset();
        await add.LoadCommand.ExecuteAsync(null);
        await history.LoadCommand.ExecuteAsync(null);

        Assert.Equal(SessionService.NoElderMessage, add.FormError);
        Assert.Equal(SessionService.NoElderMessage, history.ErrorMessage);
        Assert.Empty(api.ElderCalls);
        Assert.Empty(api.MeasurementCalls);
    }

    [Fact]
    public async Task A_save_for_elder_B_does_not_refresh_the_history_of_elder_A()
    {
        var env = new TestEnv(elderId: 1);
        var api = new ElderRecordingApi();
        var history = env.History(api);
        await history.LoadCommand.ExecuteAsync(null);
        var before = api.MeasurementCalls.Count;
        var saved = new Measurement(
            9, 2, MeasurementType.Pulse, 80, null, "bpm", HealthStatus.Good, null, TestData.UtcNow, false);

        env.Messenger.Send(new MeasurementSavedMessage(2, env.Session.Generation, saved));
        await Settle(history);

        Assert.Equal(before, api.MeasurementCalls.Count);

        // Right elder, but a generation that is no longer current.
        env.Messenger.Send(new MeasurementSavedMessage(1, env.Session.Generation - 1, saved with { ElderId = 1 }));
        await Settle(history);

        Assert.Equal(before, api.MeasurementCalls.Count);

        env.Messenger.Send(new MeasurementSavedMessage(1, env.Session.Generation, saved with { ElderId = 1 }));
        await Settle(history);

        Assert.Equal(before + 1, api.MeasurementCalls.Count);
    }

    [Fact]
    public async Task Reset_during_a_load_cancels_the_request_and_shows_no_error()
    {
        var env = new TestEnv();
        var gate = new TaskCompletionSource<bool>();
        var api = new FakeHumanApi { NextMeasurementsGate = gate };
        var history = env.History(api);
        var load = history.LoadCommand.ExecuteAsync(null);

        env.Session.Reset(1);
        gate.SetResult(true); // the fake ignores the token; the view model must discard the late answer
        await load;

        Assert.Null(history.ErrorMessage);
        Assert.Empty(history.Items);
        Assert.False(history.IsBusy);
    }

    [Fact]
    public async Task Requests_carry_a_token_that_the_session_cancels()
    {
        var env = new TestEnv();
        var api = new ElderRecordingApi();
        var history = env.History(api);
        await history.LoadCommand.ExecuteAsync(null);
        var token = api.Tokens.Last();

        env.Session.Reset();

        Assert.True(token.IsCancellationRequested);
    }

    [Fact]
    public async Task A_save_finished_after_a_reset_leaves_the_new_session_untouched_but_still_announces_it()
    {
        var env = new TestEnv();
        var gate = new TaskCompletionSource<bool>();
        var api = new ElderRecordingApi { NextAddGate = gate };
        var add = env.Add(api);
        var recorder = new MessageRecorder();
        env.Messenger.Register<MeasurementSavedMessage>(recorder);
        await Fill(add);
        var save = add.SaveCommand.ExecuteAsync(null);

        env.Session.Reset(2);
        add.ValueText = "90"; // typed by the next session
        gate.SetResult(true);
        await save;

        Assert.Equal("90", add.ValueText);
        Assert.Null(add.SuccessMessage);
        Assert.False(add.IsBusy);
        var message = Assert.Single(recorder.Received);
        Assert.Equal(1, message.ElderId);
        GC.KeepAlive(recorder);
    }
}
