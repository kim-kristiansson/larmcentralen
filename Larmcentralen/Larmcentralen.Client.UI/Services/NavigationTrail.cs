namespace Larmcentralen.Client.UI.Services;

/// <summary>
/// The pages visited in this window, oldest first, mirroring the WebView's own history so "Tillbaka" can go to the
/// page you actually came from. Addresses are base-relative ("larm/5", "installningar#synk").
/// </summary>
public sealed class NavigationTrail
{
    private const int MaxLength = 100;
    private readonly List<string> _pages = [];

    /// <summary>The page shown now, or null before the first visit.</summary>
    public string? Current => _pages.Count > 0 ? _pages[^1] : null;

    /// <summary>The page before this one, or null when there is none (app start, a start-page redirect).</summary>
    public string? Previous => _pages.Count > 1 ? _pages[^2] : null;

    public int Count => _pages.Count;

    /// <summary>
    /// A new address was shown. Arriving at the page before this one is a step back (our own Tillbaka, the mouse's
    /// back button or Alt+Left); <paramref name="replace"/> swaps the current page, as NavigateTo(replace: true) does.
    /// </summary>
    public void Visit(string url, bool replace = false)
    {
        url = Normalize(url);
        if (replace && _pages.Count > 0)
        {
            _pages[^1] = url;
            // Replacing a page with the one before it (an editor saved back onto its alarm) is the same as going back.
            if (_pages.Count > 1 && _pages[^2] == url) _pages.RemoveAt(_pages.Count - 1);
            return;
        }
        if (Previous == url)
        {
            _pages.RemoveAt(_pages.Count - 1);
            return;
        }
        if (Current == url) return;
        _pages.Add(url);
        if (_pages.Count > MaxLength) _pages.RemoveAt(0);
    }

    public static string Normalize(string url)
    {
        url = url.Trim();
        var hash = url.IndexOf('#');
        var path = hash >= 0 ? url[..hash] : url;
        var rest = hash >= 0 ? url[hash..] : "";
        var q = path.IndexOf('?');
        var query = q >= 0 ? path[q..] : "";
        path = (q >= 0 ? path[..q] : path).Trim('/').ToLowerInvariant();
        return path + query + rest;
    }
}
