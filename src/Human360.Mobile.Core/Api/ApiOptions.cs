namespace Human360.Mobile.Core.Api;

/// <summary>Where the API lives. The caller uses <see cref="BaseUrl"/> to set HttpClient.BaseAddress.</summary>
public sealed record ApiOptions(string BaseUrl)
{
    /// <summary>The Android emulator reaches the host laptop at 10.0.2.2. Debug builds and tests only: Release uses the https build-time address (ServerAddressPolicy).</summary>
    public const string EmulatorBaseUrl = "http://10.0.2.2:5080/";

    /// <summary>The PoC has one hard-coded elder (seed data). Removed in Phase 2.3.</summary>
    public const int DemoElderId = 1;
}
