using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.UI.Services;

namespace Larmcentralen.Client.UI.Tests;

/// <summary>Wording and reordering for "Vem ringer man?". Names are invented.</summary>
public class ContactOrderTextTests
{
    [Theory]
    [InlineData(1, "1:a")]
    [InlineData(2, "2:a")]
    [InlineData(3, "3:e")]
    [InlineData(4, "4:e")]
    [InlineData(11, "11:e")]
    [InlineData(12, "12:e")]
    [InlineData(21, "21:a")]
    [InlineData(22, "22:a")]
    [InlineData(101, "101:a")]
    [InlineData(111, "111:e")]
    public void Ordinals_follow_swedish(int n, string expected) => Assert.Equal(expected, ContactOrderText.Ordinal(n));

    [Theory]
    [InlineData(1, "rings först")]
    [InlineData(2, "rings som 2:a")]
    [InlineData(3, "rings som 3:e")]
    public void The_place_is_said_as_when_the_person_is_called(int position, string expected)
        => Assert.Equal(expected, ContactOrderText.Calls(position));

    [Theory]
    [InlineData(0, 2, new[] { "B", "C", "A" })]
    [InlineData(2, 0, new[] { "C", "A", "B" })]
    [InlineData(1, 0, new[] { "B", "A", "C" })]
    [InlineData(1, 2, new[] { "A", "C", "B" })]
    [InlineData(1, 1, new[] { "A", "B", "C" })]
    [InlineData(0, -1, new[] { "A", "B", "C" })]
    [InlineData(2, 9, new[] { "A", "B", "C" })]
    [InlineData(5, 0, new[] { "A", "B", "C" })]
    public void Moving_puts_the_item_at_the_new_place_and_keeps_the_rest_in_order(int from, int to, string[] expected)
    {
        string[] items = ["A", "B", "C"];
        Assert.Equal(expected, ContactOrderText.Moved(items, from, to));
        Assert.Equal(["A", "B", "C"], items);
    }

    [Fact]
    public void A_move_is_read_out_with_the_new_place()
        => Assert.Equal("Mario Luigi flyttad till plats 3.", ContactOrderText.MovedTo("Mario Luigi", 3));

    private static ContactUsage Area(string title, int position, string? next = null) => new("Area", 1, title, position, next, null);
    private static ContactUsage Unit(string title, int position, string? next = null) => new("Equipment", 2, title, position, next, title);
    private static ContactUsage Alarm(string title, int position, string? next = null, string unit = "T101") => new("Alarm", 3, title, position, next, unit);

    [Fact]
    public void Where_lists_avdelningar_units_and_counts_alarms_per_place()
    {
        List<ContactUsage> usage =
        [
            Area("SQ-linjen (OCSS)", 1), Unit("T101", 2),
            Alarm("M200.1 Temp", 1), Alarm("M200.2 Fläkt", 1), Alarm("M200.3 Dörr", 1), Alarm("M300.1 Olja", 2)
        ];
        Assert.Equal("1:a i SQ-linjen (OCSS), 2:a på T101, 1:a på 3 larm och 2:a på larmet M300.1 Olja (T101)", ContactOrderText.Where(usage));
        Assert.Null(ContactOrderText.Where([]));
    }

    [Fact]
    public void What_moves_up_names_who_is_called_first_instead_and_what_inherits_again()
    {
        List<ContactUsage> usage =
        [
            Area("SQ-linjen", 1, "Erik Prov"),
            Unit("T101", 1, "Erik Prov"),
            Unit("T102", 1),
            Alarm("M200.1 Temp", 1),
            Area("Härderiet", 2, "Sara Test"),
            Unit("T103", 3, "Sara Test"),
        ];
        Assert.Equal(
            "Erik Prov rings först i stället i SQ-linjen och på T101. "
            + "T102 och larmet M200.1 Temp (T101) har då ingen egen ordning kvar och ärver igen. "
            + "Sara Test och de efter flyttar upp ett steg i Härderiet och på T103.",
            ContactOrderText.WhatMovesUp(usage));
    }

    [Fact]
    public void An_avdelning_left_empty_is_said_plainly_and_nothing_to_say_is_null()
    {
        Assert.Equal("SQ-linjen får ingen kontaktordning kvar.", ContactOrderText.WhatMovesUp([Area("SQ-linjen", 1)]));
        Assert.Null(ContactOrderText.WhatMovesUp([Area("SQ-linjen", 3)]));
        Assert.Null(ContactOrderText.WhatMovesUp([]));
    }
}
