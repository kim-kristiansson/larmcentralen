using Larmcentralen.Client.UI.Services;

namespace Larmcentralen.Client.UI.Tests;

public class StatisticsFormatTests
{
    [Theory]
    [InlineData(118, 100, 18)]
    [InlineData(91, 100, -9)]
    [InlineData(5, 5, 0)]
    [InlineData(3, 2, 50)]
    public void Change_is_whole_per_cent_against_the_previous_period(int current, int previous, int expected)
        => Assert.Equal(expected, StatisticsFormat.PercentChange(current, previous));

    [Fact]
    public void No_change_is_given_when_there_was_nothing_before()
        => Assert.Null(StatisticsFormat.PercentChange(4, 0));

    [Fact]
    public void Shares_and_per_day_are_written_the_Swedish_way()
    {
        Assert.Equal("71 %", StatisticsFormat.Share(293, 412));
        Assert.Equal("–", StatisticsFormat.Share(0, 0));
        Assert.Equal("13,7", StatisticsFormat.PerDay(412, 30));
        Assert.Equal("0,0", StatisticsFormat.PerDay(0, 7));
    }

    [Fact]
    public void Periods_have_names_for_the_sentences()
    {
        Assert.Equal("30 dagarna", StatisticsFormat.PeriodName(30));
        Assert.Equal("12 månaderna", StatisticsFormat.PeriodName(365));
        Assert.Equal([7, 30, 90, 365], StatisticsFormat.Periods.Select(p => p.Days));
        Assert.Contains(StatisticsFormat.DefaultDays, StatisticsFormat.Periods.Select(p => p.Days));
    }
}
