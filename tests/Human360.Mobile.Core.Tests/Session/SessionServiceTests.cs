using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.Tests.Support;

namespace Human360.Mobile.Core.Tests.Session;

public class SessionServiceTests
{
    [Fact]
    public void Starts_with_the_given_elder_at_generation_zero()
    {
        var env = new TestEnv();

        Assert.Equal(ApiOptions.DemoElderId, env.Session.SelectedElderId);
        Assert.Equal(0, env.Session.Generation);
        Assert.False(env.Session.Token.IsCancellationRequested);
    }

    [Fact]
    public void Reset_cancels_the_token_clears_the_selection_bumps_generation_and_sends_a_message()
    {
        var env = new TestEnv();
        var oldToken = env.Session.Token;
        SessionChangedMessage? received = null;
        env.Messenger.Register<object, SessionChangedMessage>(this, (_, m) => received = m);

        env.Session.Reset();

        Assert.True(oldToken.IsCancellationRequested);
        Assert.False(env.Session.Token.IsCancellationRequested);
        Assert.Null(env.Session.SelectedElderId);
        Assert.Equal(1, env.Session.Generation);
        Assert.Equal(new SessionChangedMessage(1, null), received);
    }

    [Fact]
    public void Reset_with_an_elder_selects_it()
    {
        var env = new TestEnv(elderId: null);

        env.Session.Reset(7);

        Assert.Equal(7, env.Session.SelectedElderId);
        Assert.Equal(1, env.Session.Generation);
    }

    [Fact]
    public void Selecting_the_same_elder_changes_nothing_but_another_elder_is_a_new_generation()
    {
        var env = new TestEnv();
        var token = env.Session.Token;

        env.Session.SelectElder(ApiOptions.DemoElderId);
        Assert.Equal(0, env.Session.Generation);
        Assert.False(token.IsCancellationRequested);

        env.Session.SelectElder(2);
        Assert.Equal(2, env.Session.SelectedElderId);
        Assert.Equal(1, env.Session.Generation);
        Assert.True(token.IsCancellationRequested);
    }
}
