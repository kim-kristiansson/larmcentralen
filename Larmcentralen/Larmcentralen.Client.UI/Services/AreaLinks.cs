using System.Globalization;

namespace Larmcentralen.Client.UI.Services;

/// <summary>
/// Where avdelningar and units are edited: avdelningar on their own page (Inställningar → Avdelningar), units on
/// Enheter, where they are still grouped by avdelning.
/// </summary>
public static class AreaLinks
{
    public const string AreasPage = "installningar/avdelningar";
    public const string UnitsPage = "installningar/utrustning";

    /// <summary>"installningar/avdelningar?avdelning=3": the Avdelningar page with that avdelning open for editing.</summary>
    public static string Area(int areaId) => $"{AreasPage}?avdelning={areaId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>"installningar/utrustning?visa=3": Enheter, scrolled to that avdelning's units.</summary>
    public static string UnitsIn(int areaId) => $"{UnitsPage}?visa={areaId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>"installningar/utrustning?enhet=7": Enheter with that unit open for editing.</summary>
    public static string Unit(int unitId) => $"{UnitsPage}?enhet={unitId.ToString(CultureInfo.InvariantCulture)}";
}
