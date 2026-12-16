using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Session;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.Support;

/// <summary>A fresh messenger and session (demo elder selected) per test, and the view models wired to them.</summary>
internal sealed class TestEnv
{
    public IMessenger Messenger { get; } = new WeakReferenceMessenger();

    public SessionService Session { get; }

    public TestEnv(int? elderId = ApiOptions.DemoElderId, Action<Action>? dispatcher = null) =>
        Session = new SessionService(Messenger, elderId, dispatcher);

    public AddMeasurementViewModel Add(IHumanApi api, TimeProvider? time = null, Func<Guid>? newId = null) =>
        new(api, time ?? TestData.Time(), Session, Messenger, newId);

    public HistoryViewModel History(IHumanApi api, TimeProvider? time = null, bool loadDatabaseLabel = true) =>
        new(api, time ?? TestData.Time(), Session, Messenger, loadDatabaseLabel);
}
