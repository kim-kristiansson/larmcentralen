using Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Client.Core.Storage;

/// <summary>What a device is mainly used for. Chosen on first start; its page becomes the start page.</summary>
public enum HomeMode
{
    /// <summary>Sök: search alarms and solutions (the operator PC).</summary>
    Search,
    /// <summary>Aviseringar: incoming alarms and their notifications (the phone).</summary>
    Alerts,
    /// <summary>Statistik: how often alarms come (the office, maintenance).</summary>
    Statistics
}

/// <summary>
/// Choices that belong to this device, not to the company: the start page and which priorities notify. Kept in the
/// local store's settings, never sent to the server. Load once with <see cref="InitializeAsync"/>, then read the
/// properties.
/// </summary>
public sealed class DevicePreferences(LocalStore store)
{
    private const string HomeModeSetting = "HomeMode";
    private const string NotifySeveritiesSetting = "NotifySeverities";

    public event EventHandler? Changed;

    /// <summary>Null until the device has been given a use (first start shows the chooser).</summary>
    public HomeMode? HomeMode { get; private set; }

    /// <summary>
    /// The priorities that give a notification on this device (used by push on phones). Empty, the default, gives none.
    /// </summary>
    public IReadOnlySet<string> NotifySeverities { get; private set; } = new HashSet<string>();

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        HomeMode = Enum.TryParse<HomeMode>(await store.GetSettingAsync(HomeModeSetting, ct), out var mode) && Enum.IsDefined(mode)
            ? mode
            : null;
        NotifySeverities = ParseSeverities(await store.GetSettingAsync(NotifySeveritiesSetting, ct));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task SetHomeModeAsync(HomeMode mode, CancellationToken ct = default)
    {
        await store.SetSettingAsync(HomeModeSetting, mode.ToString(), ct);
        HomeMode = mode;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Saves the chosen priorities. Values that aren't a priority are ignored.</summary>
    public async Task SetNotifySeveritiesAsync(IEnumerable<string> severities, CancellationToken ct = default)
    {
        var chosen = Severity.All.Where(severities.Contains).ToList();
        await store.SetSettingAsync(NotifySeveritiesSetting, string.Join(",", chosen), ct);
        NotifySeverities = chosen.ToHashSet();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static HashSet<string> ParseSeverities(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(Severity.All.Contains).ToHashSet();
}
