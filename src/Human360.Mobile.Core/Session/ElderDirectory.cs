using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.Api;
using Human360.Mobile.Core.Auth;

namespace Human360.Mobile.Core.Session;

/// <summary>Sent when the list of elders or one elder's name or consent status changed.</summary>
public sealed record EldersChangedMessage;

/// <summary>
/// The elders the signed-in user may open (GET /api/elders) and which one is selected (P3). The selection itself lives
/// in <see cref="SessionService"/> (every screen reads it there); this class keeps the list, picks a default (the
/// remembered elder, else the first) and remembers the choice in the secure session store, so it survives app restarts
/// and is wiped on sign-out. A singleton.
/// </summary>
public sealed class ElderDirectory(IHumanApi api, SessionService session, IMessenger messenger, ITokenStore? store = null)
    : ObservableObject
{
    private IReadOnlyList<ElderListItem> _elders = [];

    public IReadOnlyList<ElderListItem> Elders
    {
        get => _elders;
        private set => SetProperty(ref _elders, value);
    }

    /// <summary>True once a load succeeded and the user has nobody yet: the empty state "Henüz kimse eklenmedi".</summary>
    public bool IsEmpty { get; private set; }

    /// <summary>The selected elder, or null when none is selected.</summary>
    public ElderListItem? Selected => session.SelectedElderId is { } id ? _elders.FirstOrDefault(e => e.Id == id) : null;

    /// <summary>Loads the list and makes sure the selection is one of them. Failures keep the old list and are rethrown.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        var list = await api.GetEldersAsync(ct);
        Apply(list.OrderBy(e => e.Id).ToList());
        var wanted = await PickAsync();
        if (wanted != session.SelectedElderId)
        {
            if (wanted is { } id) session.SelectElder(id);
            else session.Reset(null);
        }
        await PersistAsync(wanted);
        messenger.Send(new EldersChangedMessage());
    }

    /// <summary>Selects an elder from the list and remembers the choice.</summary>
    public async Task SelectAsync(int elderId)
    {
        if (_elders.All(e => e.Id != elderId)) return;
        session.SelectElder(elderId);
        await PersistAsync(elderId);
    }

    /// <summary>Adds a freshly created elder to the list and selects it.</summary>
    public async Task AddAndSelectAsync(ElderListItem elder)
    {
        Apply(_elders.Where(e => e.Id != elder.Id).Append(elder).OrderBy(e => e.Id).ToList());
        session.SelectElder(elder.Id);
        await PersistAsync(elder.Id);
        messenger.Send(new EldersChangedMessage());
    }

    /// <summary>Replaces one elder after a rename or a consent change.</summary>
    public void Update(ElderListItem elder)
    {
        Apply(_elders.Select(e => e.Id == elder.Id ? elder : e).ToList());
        messenger.Send(new EldersChangedMessage());
    }

    private void Apply(IReadOnlyList<ElderListItem> list)
    {
        Elders = list;
        IsEmpty = list.Count == 0;
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(Selected));
    }

    private async Task<int?> PickAsync()
    {
        if (session.SelectedElderId is { } current && _elders.Any(e => e.Id == current)) return current;
        if (store is not null && await store.GetAsync() is { ElderId: { } stored } && _elders.Any(e => e.Id == stored)) return stored;
        return _elders.Count > 0 ? _elders[0].Id : null;
    }

    private async Task PersistAsync(int? elderId)
    {
        if (store is null) return;
        try
        {
            if (await store.GetAsync() is { } current && current.ElderId != elderId) await store.SetAsync(current with { ElderId = elderId });
        }
        catch (Exception)
        {
            // Remembering the choice is a convenience; the selection itself already changed.
        }
    }
}
