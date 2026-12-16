using Human360.Mobile.Core.Auth;

namespace Human360.Mobile.Core.Tests.Support;

internal sealed class FakeTokenStore(StoredSession? initial = null) : ITokenStore
{
    public StoredSession? Current { get; set; } = initial;
    public int ClearCalls { get; private set; }
    public Exception? ClearFailure { get; set; }

    public Task<StoredSession?> GetAsync() => Task.FromResult(Current);

    public Task SetAsync(StoredSession session)
    {
        Current = session;
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        ClearCalls++;
        if (ClearFailure is { } f) return Task.FromException(f);
        Current = null;
        return Task.CompletedTask;
    }
}
