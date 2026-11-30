using Larmcentralen.Client.UI.Services;

namespace Larmcentralen.Client.UI.Tests;

/// <summary>Tillbaka goes to the page you came from, and never back into an editor you left.</summary>
public class NavigationTrailTests
{
    private static NavigationTrail Trail(params string[] pages)
    {
        var trail = new NavigationTrail();
        foreach (var page in pages) trail.Visit(page);
        return trail;
    }

    [Fact]
    public void There_is_no_previous_page_at_start()
    {
        var trail = Trail("larm/5");
        Assert.Null(trail.Previous);
    }

    [Fact]
    public void The_previous_page_is_the_one_you_came_from()
    {
        var trail = Trail("aviseringar", "larm/5");
        Assert.Equal("aviseringar", trail.Previous);
    }

    [Fact]
    public void Arriving_at_the_previous_page_is_a_step_back()
    {
        var trail = Trail("sok", "aviseringar", "larm/5");
        trail.Visit("aviseringar");
        Assert.Equal("aviseringar", trail.Current);
        Assert.Equal("sok", trail.Previous);
    }

    [Fact]
    public void A_start_page_redirect_leaves_nothing_to_go_back_to()
    {
        var trail = Trail("");
        trail.Visit("sok", replace: true);
        Assert.Equal("sok", trail.Current);
        Assert.Null(trail.Previous);
    }

    [Fact]
    public void A_new_alarm_saved_takes_the_editors_place()
    {
        var trail = Trail("installningar/utrustning", "larm/ny?enhet=7");
        trail.Visit("larm/12", replace: true);
        Assert.Equal("installningar/utrustning", trail.Previous);
    }

    [Fact]
    public void Replacing_an_editor_with_the_page_before_it_is_a_step_back()
    {
        var trail = Trail("sok", "larm/5", "larm/5/redigera");
        trail.Visit("larm/5", replace: true);
        Assert.Equal(2, trail.Count);
        Assert.Equal("sok", trail.Previous);
    }

    [Fact]
    public void The_same_page_again_is_not_a_new_step()
    {
        var trail = Trail("sok", "larm/5", "/larm/5/");
        Assert.Equal(2, trail.Count);
    }

    [Fact]
    public void Addresses_compare_without_case_and_slashes_in_the_path_but_keep_the_query()
    {
        Assert.Equal("larm/ny?enhet=7", NavigationTrail.Normalize("/Larm/Ny/?enhet=7"));
        Assert.Equal("installningar#synk", NavigationTrail.Normalize("installningar#synk"));
    }
}
