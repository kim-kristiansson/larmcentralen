using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.UI.Components;

namespace Larmcentralen.Client.UI.Tests;

/// <summary>The "Ring" card's line under each name. Names are invented.</summary>
public class CallCardTests
{
    [Theory]
    [InlineData(null, "Teamledare")]
    [InlineData("  ", "Teamledare")]
    [InlineData("vardagar 07–16", "Teamledare · vardagar 07–16")]
    public void Role_and_note_are_one_line(string? note, string expected)
        => Assert.Equal(expected, CallCard.RoleAndNote(new Contact(1, "Anna Exempel", "+46700001111", 1, "Teamledare", note)));
}
