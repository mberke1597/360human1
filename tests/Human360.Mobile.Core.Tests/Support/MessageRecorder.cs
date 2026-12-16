using CommunityToolkit.Mvvm.Messaging;
using Human360.Mobile.Core.ViewModels;

namespace Human360.Mobile.Core.Tests.Support;

/// <summary>Collects MeasurementSavedMessage values sent on the default messenger.</summary>
internal sealed class MessageRecorder : IRecipient<MeasurementSavedMessage>
{
    public List<MeasurementSavedMessage> Received { get; } = [];

    public void Receive(MeasurementSavedMessage message) => Received.Add(message);
}
