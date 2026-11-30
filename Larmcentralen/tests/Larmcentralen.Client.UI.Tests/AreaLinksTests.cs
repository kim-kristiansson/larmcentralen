using Larmcentralen.Client.UI.Services;

namespace Larmcentralen.Client.UI.Tests;

/// <summary>Avdelningar have their own page; units stay on Enheter, grouped by avdelning.</summary>
public class AreaLinksTests
{
    [Fact]
    public void Avdelningar_and_units_have_their_own_pages()
    {
        Assert.Equal("installningar/avdelningar?avdelning=3", AreaLinks.Area(3));
        Assert.Equal("installningar/utrustning?visa=3", AreaLinks.UnitsIn(3));
        Assert.Equal("installningar/utrustning?enhet=7", AreaLinks.Unit(7));
    }

    [Fact]
    public void A_unit_link_is_the_same_as_where_its_own_order_is_edited()
        => Assert.Equal(AreaLinks.Unit(7),
            ContactLinks.OrderSource(new Larmcentralen.Client.Core.Models.ContactOrderSource("Equipment", 7, "T101", [])));
}
