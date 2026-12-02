using static Larmcentralen.Client.UI.Pages.AlarmDetail;

namespace Larmcentralen.Client.UI.Tests;

/// <summary>"Föreslå en instruktion" on a larm that has none: offered to everyone, admins included.</summary>
public class SuggestNewTests
{
    [Fact]
    public void A_larm_without_instruktion_offers_a_suggestion()
        => Assert.Equal(SuggestNew.Empty, SuggestNewFor(solutionCount: 0, acknowledgeOnly: false));

    [Fact]
    public void A_kvitteringslarm_without_instruktion_offers_one_under_the_Kvittera_step()
        => Assert.Equal(SuggestNew.AfterAcknowledge, SuggestNewFor(solutionCount: 0, acknowledgeOnly: true));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nothing_extra_is_offered_when_there_already_is_an_instruktion(bool acknowledgeOnly)
        => Assert.Equal(SuggestNew.None, SuggestNewFor(solutionCount: 1, acknowledgeOnly));
}
