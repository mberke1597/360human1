namespace Human360.Mobile.Core.Api;

/// <summary>
/// Decides which API address the app may use (pentest M3, M4). Pure logic, so both builds are unit-tested.
/// </summary>
/// <remarks>
/// Debug builds follow the developer's "Sunucu" choice (http is fine: emulator 10.0.2.2 and the LAN, D16).
/// Release builds use only the address fixed at build time, which must be https: no stored address is read
/// and none can be set, so a restored backup or edited Preferences file cannot redirect a bearer token.
/// </remarks>
/// <param name="IsDebug">True for Debug builds. Passed in so tests can cover both.</param>
/// <param name="DefaultBaseUrl">Debug: the emulator address. Release: the build-time https address.</param>
public sealed record ServerAddressPolicy(bool IsDebug, string DefaultBaseUrl)
{
    /// <summary>Last-resort Release address when the build-time one is unusable. Never resolves; nothing is hosted yet.</summary>
    public const string UnhostedFallbackUrl = "https://api.360human.invalid/";

    /// <summary>
    /// Debug default: the build-time preview server (<c>Human360DebugServer</c>) when it is a valid http/https address,
    /// otherwise the emulator address. Release never calls this.
    /// </summary>
    public static string DebugDefault(string? configured) =>
        new ServerAddressPolicy(true, ApiOptions.EmulatorBaseUrl).TryNormalise(configured, out var ok, out _)
            ? ok
            : ApiOptions.EmulatorBaseUrl;

    /// <summary>Only Debug reads the stored address.</summary>
    public bool UsesStoredAddress => IsDebug;

    /// <summary>Only Debug lets the user change the address.</summary>
    public bool AllowsChange => IsDebug;

    /// <summary>The address to use: the stored one in Debug when it is valid, otherwise the default.</summary>
    /// <param name="stored">The stored address; ignored (not even looked at) in Release.</param>
    public Uri Resolve(string? stored)
    {
        if (UsesStoredAddress && TryNormalise(stored, out var chosen, out _)) return new Uri(chosen);
        return TryNormalise(DefaultBaseUrl, out var fallback, out _)
            ? new Uri(fallback)
            : new Uri(UnhostedFallbackUrl);
    }

    /// <summary>
    /// Accepts absolute addresses with a host: http or https in Debug, https only in Release.
    /// The result ends with "/" so relative API paths keep a base path.
    /// </summary>
    public bool TryNormalise(string? input, out string normalised, out string? error)
    {
        normalised = string.Empty;
        var text = input?.Trim() ?? string.Empty;

        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Host.Length > 0)
        {
            if (uri.Scheme == Uri.UriSchemeHttps || (IsDebug && uri.Scheme == Uri.UriSchemeHttp))
            {
                normalised = uri.AbsoluteUri.EndsWith('/') ? uri.AbsoluteUri : uri.AbsoluteUri + "/";
                error = null;
                return true;
            }
        }

        error = IsDebug
            ? "Adres http:// veya https:// ile başlayan tam bir adres olmalı (ör. http://192.168.1.20:5080/)."
            : "Adres https:// ile başlayan tam bir adres olmalı.";
        return false;
    }
}
