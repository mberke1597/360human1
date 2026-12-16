namespace Human360.Mobile.Core.Session;

/// <summary>
/// Sent by <see cref="SessionService"/> after the session was reset or another elder was selected.
/// Every view model that caches data for an elder clears it when this arrives.
/// </summary>
public sealed record SessionChangedMessage(int Generation, int? SelectedElderId);
