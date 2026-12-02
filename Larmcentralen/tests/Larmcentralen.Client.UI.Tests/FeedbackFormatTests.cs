using Larmcentralen.Client.UI.Services;

namespace Larmcentralen.Client.UI.Tests;

public class FeedbackFormatTests
{
    [Theory]
    [InlineData(2026, 12, 2, "2 dec")]
    [InlineData(2025, 11, 14, "14 nov 2025")]
    public void Day_is_the_date_only(int year, int month, int day, string expected)
        => Assert.Equal(expected, FeedbackFormat.Day(new DateOnly(year, month, day), new DateOnly(2026, 12, 2)));

    [Fact]
    public void List_joins_with_och()
    {
        Assert.Equal("T101", FeedbackFormat.List(["T101"]));
        Assert.Equal("T101 och T103", FeedbackFormat.List(["T101", "T103"]));
        Assert.Equal("T101, T102 och T103", FeedbackFormat.List(["T101", "T102", "T103"]));
    }
}
