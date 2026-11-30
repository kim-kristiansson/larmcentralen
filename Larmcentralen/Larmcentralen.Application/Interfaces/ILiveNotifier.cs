using Larmcentralen.Application.DTOs;

namespace Larmcentralen.Application.Interfaces;

/// <summary>
/// Taps the open apps on the shoulder when something happens, so they fetch at once instead of at their next poll.
/// Only a signal: the apps still read everything through the REST API and their local copy, and a tap that is missed
/// (offline, reconnecting) is caught up by the sync they run when they connect again. Sending never fails the caller.
/// Today the API sends them over SignalR; push to phones (FCM) can be added behind the same calls.
/// </summary>
public interface ILiveNotifier
{
    /// <summary>An alarm came in by SMS and was kept as this event.</summary>
    Task AlarmReceivedAsync(AlarmEventDto alarm);

    /// <summary>
    /// Something in the knowledge base changed, so the apps should sync. Calls close together are merged into one
    /// tap, so an import doesn't make every app sync hundreds of times.
    /// </summary>
    void DataChanged();
}
