namespace Human360.Mobile.Core.Auth;

public enum GoogleSignInOutcome
{
    /// <summary>An ID token was obtained.</summary>
    Success,
    /// <summary>The user closed the Google sheet: do nothing.</summary>
    Cancelled,
    /// <summary>No Google account on this phone.</summary>
    NoAccount,
    /// <summary>Anything else (no Google Play services, a provider error).</summary>
    Failed,
}

public sealed record GoogleSignInResult(GoogleSignInOutcome Outcome, string? IdToken = null, string? DisplayName = null)
{
    /// <summary>Never print the ID token into a log line.</summary>
    public override string ToString() => $"GoogleSignInResult {{ {Outcome}, token hidden }}";
}

/// <summary>Platform side of "Google ile devam et" (Android: Credential Manager, Sign in with Google). Implemented in the MAUI project.</summary>
public interface IGoogleSignIn
{
    Task<GoogleSignInResult> GetIdTokenAsync(CancellationToken ct);
}
