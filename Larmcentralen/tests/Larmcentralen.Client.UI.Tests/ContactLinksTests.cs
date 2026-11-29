using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.UI.Services;

namespace Larmcentralen.Client.UI.Tests;

/// <summary>Where Kontaktordning and inherited orders are edited, and how the Kontakter page reads its link.</summary>
public class ContactLinksTests
{
    [Fact]
    public void Kontaktordning_links_go_to_the_tab_and_to_one_avdelning()
    {
        Assert.Equal("installningar/kontakter?flik=kontaktordning", ContactLinks.Kontaktordning());
        Assert.Equal("installningar/kontakter?flik=kontaktordning&avdelning=3", ContactLinks.Kontaktordning(3));
    }

    [Fact]
    public void An_inherited_order_is_edited_where_it_comes_from()
    {
        Assert.Equal("installningar/kontakter?flik=kontaktordning&avdelning=1",
            ContactLinks.OrderSource(new ContactOrderSource("Area", 1, "SQ-linjen", [])));
        Assert.Equal("installningar/utrustning?enhet=7",
            ContactLinks.OrderSource(new ContactOrderSource("Equipment", 7, "T101", [])));
        Assert.Equal("installningar/kontakter?flik=kontaktordning", ContactLinks.OrderSource(null));
    }

    [Theory]
    [InlineData("kontaktordning", ContactsTab.Order)]
    [InlineData(" Kontaktordning ", ContactsTab.Order)]
    [InlineData("roller", ContactsTab.Roles)]
    [InlineData("kontaktpersoner", ContactsTab.People)]
    [InlineData("okänd", ContactsTab.People)]
    [InlineData(null, ContactsTab.People)]
    public void The_tab_in_a_link_is_read_forgivingly(string? flik, ContactsTab expected)
        => Assert.Equal(expected, ContactLinks.ParseTab(flik));

    [Fact]
    public void The_summary_names_the_first_three_and_says_when_there_are_more()
    {
        Assert.Null(ContactLinks.Summary([]));
        Assert.Equal("Kontaktordning: Anna Exempel", ContactLinks.Summary(["Anna Exempel"]));
        Assert.Equal("Kontaktordning: A, B, C", ContactLinks.Summary(["A", "B", "C"]));
        Assert.Equal("Kontaktordning: A, B, C…", ContactLinks.Summary(["A", "B", "C", "D"]));
    }
}
