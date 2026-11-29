using System.Globalization;
using Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Client.UI.Services;

/// <summary>The tabs on the Kontakter page.</summary>
public enum ContactsTab { People, Roles, Order }

/// <summary>
/// Where contact things are edited. Each avdelning's default calling order ("Kontaktordning") lives on the Kontakter
/// page, tab Kontaktordning; a unit's own order in its Ändra view on Utrustning; an alarm's in Redigera larm.
/// </summary>
public static class ContactLinks
{
    public const string ContactsPage = "installningar/kontakter";

    /// <summary>"installningar/kontakter?flik=kontaktordning&amp;avdelning=3": the tab, scrolled to that avdelning.</summary>
    public static string Kontaktordning(int? areaId = null)
        => areaId is { } id
            ? $"{ContactsPage}?flik=kontaktordning&avdelning={id.ToString(CultureInfo.InvariantCulture)}"
            : $"{ContactsPage}?flik=kontaktordning";

    /// <summary>Where an inherited order is edited: an avdelning's in Kontaktordning, a unit's in its Ändra view.</summary>
    public static string OrderSource(ContactOrderSource? source) => source switch
    {
        { Scope: "Equipment" } => $"installningar/utrustning?enhet={source.ScopeId.ToString(CultureInfo.InvariantCulture)}",
        { } => Kontaktordning(source.ScopeId),
        _ => Kontaktordning()
    };

    /// <summary>The tab a link asks for (?flik=): "kontaktordning", "roller", anything else is Kontaktpersoner.</summary>
    public static ContactsTab ParseTab(string? flik) => flik?.Trim().ToLowerInvariant() switch
    {
        "kontaktordning" => ContactsTab.Order,
        "roller" => ContactsTab.Roles,
        _ => ContactsTab.People
    };

    /// <summary>
    /// "Kontaktordning: Anna Exempel, Erik Prov, Sara Test…" for the first few names, or null when there is no order
    /// (the page then says "Ingen kontaktordning").
    /// </summary>
    public static string? Summary(IReadOnlyList<string> names, int shown = 3)
        => names.Count == 0 ? null
            : "Kontaktordning: " + string.Join(", ", names.Take(shown)) + (names.Count > shown ? "…" : "");
}
