using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.UI.Services;

namespace Larmcentralen.Client.UI.Tests;

/// <summary>"Gör så här" in the search list: Kvittera always first, åtgärder counted, nothing said plainly.</summary>
public class GuidanceTests
{
    [Theory]
    [InlineData(true, 0, "Kvittera")]
    [InlineData(true, 1, "Kvittera · 1 åtgärd")]
    [InlineData(true, 3, "Kvittera · 3 åtgärder")]
    [InlineData(false, 1, "1 åtgärd")]
    [InlineData(false, 2, "2 åtgärder")]
    [InlineData(false, 0, "Ingen åtgärd ännu")]
    public void The_text_matches_the_case(bool acknowledgeOnly, int solutions, string expected)
        => Assert.Equal(expected, Format.Guidance(new AlarmGuidance(acknowledgeOnly, solutions)));
}
