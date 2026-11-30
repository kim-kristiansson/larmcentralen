using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Microsoft.AspNetCore.SignalR;

namespace Larmcentralen.Api.Realtime;

/// <summary>Sends the live taps to every connected app over <see cref="LarmHub"/>. Failures are only logged.</summary>
public sealed class SignalRLiveNotifier(IHubContext<LarmHub> hub, ILogger<SignalRLiveNotifier> logger) : ILiveNotifier
{
    /// <summary>How long changes are gathered before one <see cref="LarmHub.DataChanged"/> goes out.</summary>
    public static readonly TimeSpan MergeWindow = TimeSpan.FromSeconds(2);

    private int _pending;

    public async Task AlarmReceivedAsync(AlarmEventDto alarm)
    {
        try
        {
            await hub.Clients.All.SendAsync(LarmHub.AlarmReceived, alarm);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not send AlarmReceived for event {Id}", alarm.Id);
        }
    }

    public void DataChanged()
    {
        // One tap per window: the first change starts it, later ones ride along.
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;
        _ = SendDataChangedAsync();
    }

    private async Task SendDataChangedAsync()
    {
        try
        {
            await Task.Delay(MergeWindow);
            // Cleared before sending: a change from now on starts a new window, so none is left without a tap.
            Interlocked.Exchange(ref _pending, 0);
            await hub.Clients.All.SendAsync(LarmHub.DataChanged);
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _pending, 0);
            logger.LogWarning(ex, "Could not send DataChanged");
        }
    }
}
