using Microsoft.AspNetCore.SignalR;

namespace Larmcentralen.Api.Realtime;

/// <summary>
/// The apps' live connection (<see cref="Path"/>). It only sends; the apps call nothing on it. Signing in is the same
/// as for the REST API: the X-Api-Key header, read key or admin key (the fallback policy turns everyone else away).
/// See <see cref="SignalRLiveNotifier"/> for what it sends.
/// </summary>
public sealed class LarmHub : Hub
{
    public const string Path = "/hubs/larm";

    /// <summary>An alarm came in by SMS. Carries the alarm event, the same shape as GET /api/alarm-events.</summary>
    public const string AlarmReceived = "AlarmReceived";

    /// <summary>The knowledge base changed: sync. Carries nothing.</summary>
    public const string DataChanged = "DataChanged";
}
