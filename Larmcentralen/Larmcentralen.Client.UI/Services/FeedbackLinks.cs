namespace Larmcentralen.Client.UI.Services;

/// <summary>Addresses of the Från operatörerna admin pages.</summary>
public static class FeedbackLinks
{
    public const string Suggestions = "installningar/forslag";
    public const string Review = "installningar/ses-over";

    public static string Suggestion(int id) => $"{Suggestions}?forslag={id}";
    /// <summary>The instruktion on one larm (so one enhet) under Alla instruktioner, where every row is.</summary>
    public static string ReviewOf(int solutionId, int alarmId) => $"{Review}?flik=alla&instruktion={solutionId}&larm={alarmId}";
}
