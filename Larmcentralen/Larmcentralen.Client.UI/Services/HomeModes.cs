using Larmcentralen.Client.Core.Storage;

namespace Larmcentralen.Client.UI.Services;

/// <summary>The three uses a device can have (tabs and start page): where each lives and how it is described.</summary>
public static class HomeModes
{
    public sealed record Info(HomeMode Mode, string Route, string Title, string Description);

    public static readonly IReadOnlyList<Info> All =
    [
        new(HomeMode.Search, "sok", "Sök", "Sök larm och instruktioner. Passar operatörsdatorn."),
        new(HomeMode.Alerts, "aviseringar", "Aviseringar", "Se larm som kommer in och få aviseringar. Passar mobilen."),
        new(HomeMode.Statistics, "statistik", "Statistik", "Hur ofta larmen kommer. Passar kontoret och underhåll."),
    ];

    public static Info For(HomeMode mode) => All.First(i => i.Mode == mode);
}
