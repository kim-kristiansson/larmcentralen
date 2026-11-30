using Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Client.UI.Services;

/// <summary>Swedish wording for "Vem ringer man?" orders: positions, and what removing a contact does.</summary>
public static class ContactOrderText
{
    /// <summary>
    /// The list with the item at <paramref name="from"/> moved to <paramref name="to"/> (dragged there, or one step with
    /// the arrow keys). Positions outside the list are clamped; the input is not changed.
    /// </summary>
    public static List<T> Moved<T>(IReadOnlyList<T> items, int from, int to)
    {
        var list = items.ToList();
        if (from < 0 || from >= list.Count) return list;
        to = Math.Clamp(to, 0, list.Count - 1);
        var item = list[from];
        list.RemoveAt(from);
        list.Insert(to, item);
        return list;
    }

    /// <summary>"1:a", "2:a", "3:e", "11:e", "21:a": Swedish ordinals as numbers.</summary>
    public static string Ordinal(int n)
    {
        var lastTwo = n % 100;
        var last = n % 10;
        return lastTwo is not (11 or 12) && last is 1 or 2 ? $"{n}:a" : $"{n}:e";
    }

    /// <summary>"rings först", "rings som 2:a".</summary>
    public static string Calls(int position) => position == 1 ? "rings först" : $"rings som {Ordinal(position)}";

    /// <summary>"Mario Luigi flyttad till plats 3." (read out after a move).</summary>
    public static string MovedTo(string name, int position) => $"{name} flyttad till plats {position}.";

    /// <summary>
    /// Where the contact is called from, short: "1:a i SQ-linjen (OCSS), 2:a på T101, 1:a på 3 larm". Alarms are counted
    /// per position; a single alarm is named with its unit. Null when the contact is in no order.
    /// </summary>
    public static string? Where(IReadOnlyList<ContactUsage> usage)
    {
        var parts = new List<string>();
        parts.AddRange(usage.Where(u => u.Scope == "Area").Select(u => $"{Ordinal(u.Position)} i {u.Title}"));
        parts.AddRange(usage.Where(u => u.Scope == "Equipment").Select(u => $"{Ordinal(u.Position)} på {u.Title}"));
        foreach (var group in usage.Where(u => u.Scope == "Alarm").GroupBy(u => u.Position).OrderBy(g => g.Key))
            parts.Add(group.Count() == 1
                ? $"{Ordinal(group.Key)} på larmet {group.First().Title}{(group.First().UnitTitle is { } unit ? $" ({unit})" : "")}"
                : $"{Ordinal(group.Key)} på {group.Count()} larm");
        return parts.Count == 0 ? null : Join(parts);
    }

    /// <summary>
    /// What happens to the orders when the contact goes: who is called first instead, and which units and alarms
    /// inherit again because their own order becomes empty. Null when nothing changes beyond the person leaving.
    /// </summary>
    public static string? WhatMovesUp(IReadOnlyList<ContactUsage> usage)
    {
        var sentences = new List<string>();
        foreach (var group in usage.Where(u => u.Position == 1 && u.NextName is not null).GroupBy(u => u.NextName!))
            sentences.Add($"{group.Key} rings först i stället {Join(group.Select(Place).ToList())}.");

        var emptied = usage.Where(u => u.Position == 1 && u.NextName is null).ToList();
        var areas = emptied.Where(u => u.Scope == "Area").Select(u => u.Title).ToList();
        if (areas.Count > 0)
            sentences.Add($"{Join(areas)} får ingen kontaktordning kvar.");
        var inherit = emptied.Where(u => u.Scope != "Area").Select(Name).ToList();
        if (inherit.Count > 0)
            sentences.Add($"{Capitalise(Join(inherit))} har då ingen egen ordning kvar och ärver igen.");

        foreach (var group in usage.Where(u => u.Position > 1 && u.NextName is not null).GroupBy(u => u.NextName!))
            sentences.Add($"{group.Key} och de efter flyttar upp ett steg {Join(group.Select(Place).ToList())}.");
        return sentences.Count == 0 ? null : string.Join(" ", sentences);
    }

    /// <summary>"i SQ-linjen", "på T101", "på larmet M200.4 Temperatur (T101)".</summary>
    private static string Place(ContactUsage u) => u.Scope switch
    {
        "Area" => $"i {u.Title}",
        "Equipment" => $"på {u.Title}",
        _ => $"på larmet {u.Title}{(u.UnitTitle is { } unit ? $" ({unit})" : "")}"
    };

    /// <summary>"T101", "larmet M200.4 Temperatur (T101)".</summary>
    private static string Name(ContactUsage u)
        => u.Scope == "Equipment" ? u.Title : $"larmet {u.Title}{(u.UnitTitle is { } unit ? $" ({unit})" : "")}";

    private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Format.Swedish) + text[1..];

    /// <summary>"a", "a och b", "a, b och c".</summary>
    public static string Join(IReadOnlyList<string> parts) => parts.Count switch
    {
        0 => "",
        1 => parts[0],
        _ => string.Join(", ", parts.Take(parts.Count - 1)) + " och " + parts[^1]
    };
}
