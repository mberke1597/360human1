using Human360.Mobile.Core.Auth;

namespace Human360.Mobile.Services;

/// <summary>
/// The session in Android's SecureStorage (Keystore-backed), as one value. Never Preferences, files or logs (pentest M9).
/// A value that cannot be read (a restored file without its Keystore key, a corrupt value) is treated as no session and
/// everything in SecureStorage is wiped.
/// </summary>
public sealed class SecureTokenStore : ITokenStore
{
    private const string Key = "session.v1";

    public async Task<StoredSession?> GetAsync()
    {
        try
        {
            var json = await SecureStorage.Default.GetAsync(Key);
            return string.IsNullOrEmpty(json) ? null : StoredSessionJson.Deserialize(json);
        }
        catch (Exception)
        {
            SecureStorage.Default.RemoveAll();
            return null;
        }
    }

    public async Task SetAsync(StoredSession session) =>
        await SecureStorage.Default.SetAsync(Key, StoredSessionJson.Serialize(session));

    public Task ClearAsync()
    {
        SecureStorage.Default.RemoveAll();
        return Task.CompletedTask;
    }
}
