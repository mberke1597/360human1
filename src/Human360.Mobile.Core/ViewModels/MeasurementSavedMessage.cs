using Human360.Mobile.Core.Api;

namespace Human360.Mobile.Core.ViewModels;

/// <summary>
/// Sent on the injected IMessenger after a measurement is saved, so History can refresh.
/// <see cref="ElderId"/> is the elder the reading was saved for and <see cref="Generation"/> the session generation
/// the save started in; History ignores messages of another elder or another generation.
/// </summary>
public sealed record MeasurementSavedMessage(int ElderId, int Generation, Measurement Measurement);
