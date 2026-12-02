using Larmcentralen.Client.UI.Pages;
using static Larmcentralen.Client.UI.Pages.AlarmDetail;

namespace Larmcentralen.Client.UI.Tests;

/// <summary>"Föreslå en instruktion" on a larm that has none.</summary>
public class SuggestNewTests
{
    [Fact]
    public void An_operator_can_suggest_one_on_a_larm_without_instruktion()
        => Assert.Equal(SuggestNew.Empty, SuggestNewFor(canEdit: false, solutionCount: 0, acknowledgeOnly: false));

    [Fact]
    public void An_operator_can_suggest_one_on_a_kvitteringslarm_without_instruktion_too()
        => Assert.Equal(SuggestNew.AfterAcknowledge, SuggestNewFor(canEdit: false, solutionCount: 0, acknowledgeOnly: true));

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Nothing_is_offered_when_there_already_is_an_instruktion(bool canEdit, bool acknowledgeOnly)
        => Assert.Equal(SuggestNew.None, SuggestNewFor(canEdit, solutionCount: 1, acknowledgeOnly));

    [Fact]
    public void An_admin_writes_one_with_Ny_instruktion_instead()
    {
        Assert.Equal(SuggestNew.AdminEmpty, SuggestNewFor(canEdit: true, solutionCount: 0, acknowledgeOnly: false));
        Assert.Equal(SuggestNew.None, SuggestNewFor(canEdit: true, solutionCount: 0, acknowledgeOnly: true));
    }
}
