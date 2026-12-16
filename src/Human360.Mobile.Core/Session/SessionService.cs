using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Auth;

namespace Human360.Mobile.Core.Session;

/// <summary>
/// The one place that knows who is using the app and which elder is on screen (D40). A singleton; view models
/// read <see cref="SelectedElderId"/> whenever they load or save and never keep their own copy.
/// </summary>
/// <remarks>
/// <para>
/// Sign-in (Phase 2.1, P2): the app starts signed out and calls <see cref="RestoreAsync"/>; the sign-in screens call
/// <see cref="CompleteSignInAsync"/> after the code was verified. Both load the user's elders (GET /api/me) and select
/// one. <see cref="SignOutAsync"/> revokes the session on the server (best effort), wipes the stored tokens and resets.
/// A 401 that cannot be refreshed ends the session through <see cref="EndSessionAsync"/> (called by
/// <see cref="Auth.BearerTokenHandler"/>). The tokens live in <see cref="Auth.ITokenStore"/> and are read by the HTTP
/// handler only; nothing here holds or logs them.
/// </para>
/// <para>
/// <b>Threading:</b> state changes, property notifications and the <see cref="SessionChangedMessage"/> belong on the UI
/// thread, because view models react to the message by touching bound collections. <see cref="Reset(int?)"/> and
/// <see cref="SelectElder"/> therefore run through the dispatcher given to the constructor; the app passes a
/// main-thread dispatcher, tests and the default run inline. Callers on any thread may call them.
/// </para>
/// <para>
/// <see cref="Reset(int?)"/> and <see cref="SelectElder"/> cancel <see cref="Token"/> (so requests in flight stop),
/// bump <see cref="Generation"/> and send a <see cref="SessionChangedMessage"/>.
/// </para>
/// </remarks>
public sealed class SessionService : ObservableObject
{
    private readonly IMessenger _messenger;
    private readonly object _gate = new();
    private CancellationTokenSource _cts = new();
    private int? _selectedElderId;
    private int _generation;
    private bool _signedIn;
    private UserProfile? _profile;
    private SignInMethod _method;
    private string? _suggestedName;
    private readonly IHumanApi? _api;
    private readonly ITokenStore? _store;

    private readonly Action<Action> _dispatch;

    /// <summary>The text for "no elder selected" (no sign-in yet, or signed out), shared by the view models.</summary>
    public const string NoElderMessage = "Önce bir kişi seçin.";

    /// <param name="dispatcher">
    /// Runs the given action on the UI thread (the app passes MainThread dispatch). Default: run inline.
    /// </param>
    /// <param name="api">Used for GET /api/me and sign-out. Null in tests that do not sign in.</param>
    /// <param name="store">Where the tokens are kept. Null in tests that do not sign in.</param>
    public SessionService(IMessenger messenger, int? selectedElderId = null, Action<Action>? dispatcher = null,
        IHumanApi? api = null, ITokenStore? store = null)
    {
        _messenger = messenger;
        _selectedElderId = selectedElderId;
        _signedIn = selectedElderId.HasValue;
        _api = api;
        _store = store;
        _dispatch = dispatcher ?? (action => action());
    }

    /// <summary>
    /// Generation, selected elder and token read under one lock, so a view model never pairs the elder of one
    /// session with the token of another.
    /// </summary>
    public SessionSnapshot Snapshot
    {
        get { lock (_gate) return new SessionSnapshot(_generation, _selectedElderId, _cts.Token); }
    }

    /// <summary>The elder the screens show, or null when none is selected (signed out).</summary>
    public int? SelectedElderId
    {
        get { lock (_gate) return _selectedElderId; }
    }

    /// <summary>True between a successful sign-in (or restore) and sign-out / an unrefreshable 401. Drives which screens the app shows.</summary>
    public bool IsSignedIn
    {
        get { lock (_gate) return _signedIn; }
    }

    /// <summary>The signed-in user's phone number (E.164), for display; null when signed out.</summary>
    public string? PhoneNumber
    {
        get { lock (_gate) return _profile?.Phone; }
    }

    /// <summary>Who the user is, as the server last said; null when signed out or when restored offline.</summary>
    public UserProfile? Profile
    {
        get { lock (_gate) return _profile; }
    }

    /// <summary>True while signed in but name and phone are not saved yet: the app shows "Sizi tanıyalım" before the tabs.</summary>
    public bool NeedsProfile
    {
        get { lock (_gate) return _signedIn && _profile is { ProfileComplete: false }; }
    }

    /// <summary>How this session was started (this run only; unknown after a restore).</summary>
    public SignInMethod Method
    {
        get { lock (_gate) return _method; }
    }

    /// <summary>The name Google gave, to prefill the profile form; null otherwise.</summary>
    public string? SuggestedName
    {
        get { lock (_gate) return _suggestedName; }
    }

    /// <summary>After "Sizi tanıyalım" was saved: replaces the profile (no elder change, no reset) and lets the app move on.</summary>
    public void ApplyProfile(AuthUser user) => _dispatch(() =>
    {
        lock (_gate) _profile = UserProfile.From(user);
        OnPropertyChanged(nameof(Profile));
        OnPropertyChanged(nameof(PhoneNumber));
        OnPropertyChanged(nameof(NeedsProfile));
    });

    /// <summary>Starts at 0 and grows with every reset or elder change. A view model that loaded under another generation reloads.</summary>
    public int Generation
    {
        get { lock (_gate) return _generation; }
    }

    /// <summary>Cancelled when the session ends; combine it with a request's own token.</summary>
    public CancellationToken Token
    {
        get { lock (_gate) return _cts.Token; }
    }

    /// <summary>Clears the selection and cancels requests in flight, without touching the sign-in state or the stored tokens (use <see cref="EndSessionAsync"/> to sign out locally).</summary>
    /// <remarks>Runs on the UI thread through the dispatcher (see the class remarks).</remarks>
    public void Reset() => Reset(null);

    /// <summary>Like <see cref="Reset()"/>, then selects <paramref name="selectedElderId"/> (for example after a server change).</summary>
    /// <remarks>Runs on the UI thread through the dispatcher (see the class remarks).</remarks>
    public void Reset(int? selectedElderId) => _dispatch(() => ResetCore(selectedElderId));

    /// <summary>Selects another elder. Does nothing when it is the one already selected.</summary>
    /// <remarks>Runs on the UI thread through the dispatcher (see the class remarks).</remarks>
    public void SelectElder(int elderId) => _dispatch(() =>
    {
        if (SelectedElderId != elderId) ResetCore(elderId);
    });

    /// <summary>Outcome of <see cref="RestoreAsync"/>.</summary>
    public enum RestoreResult
    {
        /// <summary>No stored session, or the server no longer accepts it: show the sign-in screen.</summary>
        SignedOut,
        SignedIn,
        /// <summary>A session is stored but the server could not be reached: signed in, with the last elder; screens show their own retry.</summary>
        Offline,
    }

    /// <summary>At app start: uses the stored session if there is one (the HTTP handler refreshes an expired access token once).</summary>
    public async Task<RestoreResult> RestoreAsync(CancellationToken ct = default)
    {
        var api = _api ?? throw new InvalidOperationException("SessionService needs an IHumanApi to restore a session.");
        var store = _store ?? throw new InvalidOperationException("SessionService needs an ITokenStore to restore a session.");
        var stored = await store.GetAsync();
        if (stored is null) return RestoreResult.SignedOut;

        try
        {
            var me = await api.GetMeAsync(ct);
            var elderId = PickElder(me, stored.ElderId);
            if (elderId != stored.ElderId) await SaveElderAsync(store, elderId);
            _dispatch(() => ResetCore(elderId, signedIn: true, UserProfile.From(me.User)));
            return RestoreResult.SignedIn;
        }
        catch (ApiUnauthorizedException)
        {
            // The handler already wiped the tokens and ended the session; make sure of it.
            await store.ClearAsync();
            return RestoreResult.SignedOut;
        }
        catch (HumanApiException)
        {
            _dispatch(() => ResetCore(stored.ElderId, signedIn: true, null));
            return RestoreResult.Offline;
        }
    }

    /// <summary>
    /// After the code was verified: keeps the tokens in the store, loads the user's elders, selects one and signs in.
    /// If the elders cannot be loaded the sign-in is undone (tokens wiped) and the error is rethrown.
    /// </summary>
    public async Task CompleteSignInAsync(AuthTokens tokens, CancellationToken ct = default,
        SignInMethod method = SignInMethod.Unknown, string? suggestedName = null)
    {
        var api = _api ?? throw new InvalidOperationException("SessionService needs an IHumanApi to sign in.");
        var store = _store ?? throw new InvalidOperationException("SessionService needs an ITokenStore to sign in.");
        await store.SetAsync(StoredSession.From(tokens, null));
        try
        {
            var me = await api.GetMeAsync(ct);
            var elderId = PickElder(me, null);
            await SaveElderAsync(store, elderId);
            lock (_gate)
            {
                _method = method;
                _suggestedName = suggestedName;
            }
            _dispatch(() => ResetCore(elderId, signedIn: true, UserProfile.From(me.User)));
        }
        catch
        {
            await store.ClearAsync();
            throw;
        }
    }

    /// <summary>Signs out: revokes this device's session on the server (best effort, a few seconds), then <see cref="EndSessionAsync"/>.</summary>
    public async Task SignOutAsync()
    {
        if (_api is not null && _store is not null && await _store.GetAsync() is not null)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _api.SignOutAsync(timeout.Token);
            }
            catch (Exception ex) when (ex is HumanApiException or OperationCanceledException)
            {
                // Offline or already expired: the local sign-out must still happen; the server session ends by itself.
            }
        }
        await EndSessionAsync();
    }

    /// <summary>Ends the session on this device only: wipes the stored tokens, cancels requests and signs out. Also the response to a 401 that cannot be refreshed.</summary>
    public async Task EndSessionAsync()
    {
        if (_store is not null)
        {
            try
            {
                await _store.ClearAsync();
            }
            catch (Exception)
            {
                // A store that cannot be cleared must not keep the user signed in on screen.
            }
        }
        _dispatch(() => ResetCore(null, signedIn: false));
    }

    private static int? PickElder(Me me, int? preferred) =>
        preferred is { } p && me.Elders.Any(e => e.Id == p) ? p : me.Elders.Count > 0 ? me.Elders[0].Id : null;

    private static async Task SaveElderAsync(ITokenStore store, int? elderId)
    {
        if (await store.GetAsync() is { } current) await store.SetAsync(current with { ElderId = elderId });
    }

    private void ResetCore(int? selectedElderId, bool? signedIn = null, UserProfile? profile = null)
    {
        CancellationTokenSource old;
        int generation;
        lock (_gate)
        {
            old = _cts;
            _cts = new CancellationTokenSource();
            _selectedElderId = selectedElderId;
            if (signedIn is { } value)
            {
                _signedIn = value;
                _profile = value ? profile : null;
                if (!value)
                {
                    _method = SignInMethod.Unknown;
                    _suggestedName = null;
                }
            }
            generation = ++_generation;
        }

        // Outside the lock: cancellation callbacks and message recipients may call back into this service.
        // A callback that throws must not stop the notifications: the state has already changed.
        // The old source is not disposed: requests still hold its token, and a cancelled source holds no resources.
        try
        {
            old.Cancel();
        }
        catch (AggregateException)
        {
        }

        OnPropertyChanged(nameof(SelectedElderId));
        OnPropertyChanged(nameof(Generation));
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(PhoneNumber));
        OnPropertyChanged(nameof(Profile));
        OnPropertyChanged(nameof(NeedsProfile));
        _messenger.Send(new SessionChangedMessage(generation, selectedElderId));
    }
}

/// <summary>One consistent read of the session: see <see cref="SessionService.Snapshot"/>.</summary>
public readonly record struct SessionSnapshot(int Generation, int? SelectedElderId, CancellationToken Token);

public enum SignInMethod { Unknown, Google, Email, Phone }

/// <summary>The signed-in person's own details (GET /api/me).</summary>
public sealed record UserProfile(int Id, string? FullName, string? Email, string? Phone, bool ProfileComplete)
{
    public static UserProfile From(AuthUser user) => new(user.Id, user.FullName, user.Email, user.Phone, user.ProfileComplete);
}
