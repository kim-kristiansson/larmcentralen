namespace Larmcentralen.Api.Services;

/// <summary>
/// Server settings for 46elks (config section "Elks"). The login and the numbers are not here: admins set them under
/// SMS-larm.
/// </summary>
public class ElksOptions
{
    /// <summary>How often new SMS are fetched from 46elks' SMS history, in seconds. 0 turns fetching off (webhook only).</summary>
    public int FetchIntervalSeconds { get; set; } = 15;
}
