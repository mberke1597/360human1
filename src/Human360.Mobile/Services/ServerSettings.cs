using Human360.Mobile.Core.Api;

namespace Human360.Mobile.Services;

/// <summary>
/// The API address. Debug: the address chosen with "Sunucu", kept in Preferences, defaulting to the emulator's view
/// of the laptop. Release: only the build-time https address (<see cref="BuildConfig.ApiBaseUrl"/>); Preferences are
/// not read and the address cannot be changed (pentest M3, M4). The rules live in <see cref="ServerAddressPolicy"/>.
/// </summary>
public sealed class ServerSettings
{
    public const string PreferenceKey = "serverUrl";

    private const int TimeoutSeconds = 10;

    private readonly ServerAddressPolicy _policy;

    public ServerSettings() : this(BuildPolicy())
    {
    }

    internal ServerSettings(ServerAddressPolicy policy) => _policy = policy;

    /// <summary>Raised after a new address is saved.</summary>
    public event EventHandler? Changed;

    /// <summary>Current base address: absolute, and ends with "/" so relative API paths keep it.</summary>
    public Uri BaseAddress
    {
        get
        {
            string? stored = _policy.UsesStoredAddress ? Preferences.Default.Get(PreferenceKey, string.Empty) : null;
            return _policy.Resolve(stored);
        }
    }

    public HttpClient CreateHttpClient() => CreateHttpClient(null);

    /// <summary>A client for the current address; <paramref name="handler"/> (the bearer-token handler) wraps the network when given.</summary>
    public HttpClient CreateHttpClient(DelegatingHandler? handler)
    {
        // No redirects: a redirect would re-send the request (and, on the same host, the bearer token) somewhere the user did not choose.
        var network = new HttpClientHandler { AllowAutoRedirect = false };
        if (handler is not null) handler.InnerHandler = network;
        var client = handler is null ? new HttpClient(network) : new HttpClient(handler);
        client.BaseAddress = BaseAddress;
        client.Timeout = TimeSpan.FromSeconds(TimeoutSeconds);
        return client;
    }

    /// <summary>Validates and saves a new address. On failure <paramref name="error"/> holds the Turkish message.</summary>
    public bool TryChange(string? input, out string? error)
    {
        if (!_policy.AllowsChange)
        {
            error = "Sunucu adresi bu sürümde değiştirilemez.";
            return false;
        }
        if (!_policy.TryNormalise(input, out var normalised, out error)) return false;

        Preferences.Default.Set(PreferenceKey, normalised);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private static ServerAddressPolicy BuildPolicy() =>
#if DEBUG
        new(IsDebug: true, ServerAddressPolicy.DebugDefault(BuildConfig.DebugServer));
#else
        new(IsDebug: false, BuildConfig.ApiBaseUrl);
#endif
}
