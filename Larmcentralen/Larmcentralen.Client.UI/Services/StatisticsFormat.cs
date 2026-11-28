namespace Larmcentralen.Client.UI.Services;

/// <summary>Words and numbers for the Statistik page.</summary>
public static class StatisticsFormat
{
    /// <summary>The periods to choose from, in days, with their button text. 30 days is the default.</summary>
    public static readonly IReadOnlyList<(int Days, string Label)> Periods =
        [(7, "7 dagar"), (30, "30 dagar"), (90, "90 dagar"), (365, "12 månader")];

    public const int DefaultDays = 30;

    /// <summary>"30 dagarna", "12 månaderna": as in "de senaste 30 dagarna" and "mot förra 30 dagarna".</summary>
    public static string PeriodName(int days) => days == 365 ? "12 månaderna" : $"{days} dagarna";

    /// <summary>The change in whole per cent, rounded; null when there was nothing before to compare with.</summary>
    public static int? PercentChange(int current, int previous)
        => previous <= 0 ? null : (int)Math.Round((current - previous) * 100.0 / previous, MidpointRounding.AwayFromZero);

    /// <summary>"18 %": a part of a whole, rounded; "–" when the whole is zero.</summary>
    public static string Share(int part, int total)
        => total <= 0 ? "–" : $"{Math.Round(part * 100.0 / total, MidpointRounding.AwayFromZero):0} %";

    /// <summary>"13,7": events per day with one decimal, Swedish style.</summary>
    public static string PerDay(int total, int days)
        => (days <= 0 ? 0 : total / (double)days).ToString("0.0", Format.Swedish);

    /// <summary>"29 okt – 28 nov" in local time, with the year when the two differ.</summary>
    public static string Range(DateTime fromUtc, DateTime toUtc)
    {
        var from = ToLocal(fromUtc);
        var to = ToLocal(toUtc);
        var fromFormat = from.Year == to.Year ? "d MMM" : "d MMM yyyy";
        return $"{from.ToString(fromFormat, Format.Swedish)} – {to.ToString(from.Year == to.Year ? "d MMM" : "d MMM yyyy", Format.Swedish)}";
    }

    /// <summary>"3 nov" in local time.</summary>
    public static string Day(DateTime utc) => ToLocal(utc).ToString("d MMM", Format.Swedish);

    /// <summary>"Mån", "Tis" … "Sön", Monday first, as the heatmap rows (index 0 to 6).</summary>
    public static readonly IReadOnlyList<string> Weekdays = ["Mån", "Tis", "Ons", "Tor", "Fre", "Lör", "Sön"];

    private static DateTime ToLocal(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
}
