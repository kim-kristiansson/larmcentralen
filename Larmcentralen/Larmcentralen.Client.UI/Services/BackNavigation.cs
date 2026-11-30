using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.JSInterop;

namespace Larmcentralen.Client.UI.Services;

/// <summary>
/// "Tillbaka" goes to the page you came from (the window's history), or to a parent page when there is none: on app
/// start, or after a link straight to the page. Editors leave through <see cref="LeaveAsync"/> so that after saving
/// or cancelling, Tillbaka never leads back into the editor.
/// Navigate with <see cref="Replace"/> instead of NavigateTo(replace: true), or the trail can't tell it was a swap.
/// </summary>
public sealed class BackNavigation : IDisposable
{
    private readonly NavigationManager _nav;
    private readonly IJSRuntime _js;
    private readonly NavigationTrail _trail = new();
    private bool _replacing;

    public BackNavigation(NavigationManager nav, IJSRuntime js)
    {
        _nav = nav;
        _js = js;
        _trail.Visit(_nav.ToBaseRelativePath(_nav.Uri));
        _nav.LocationChanged += OnLocationChanged;
    }

    /// <summary>True when Tillbaka goes to an earlier page rather than the fallback.</summary>
    public bool HasPrevious => _trail.Previous is not null;

    private void OnLocationChanged(object? sender, LocationChangedEventArgs e)
    {
        var replace = _replacing;
        _replacing = false;
        _trail.Visit(_nav.ToBaseRelativePath(e.Location), replace);
    }

    /// <summary>Goes to the page before this one, or to <paramref name="fallback"/> in its place.</summary>
    public async Task BackAsync(string fallback)
    {
        if (_trail.Previous is not null)
        {
            try
            {
                // The real history step, so the WebView's own back (mouse button, Alt+Left) stays in step.
                await _js.InvokeVoidAsync("history.back");
                return;
            }
            catch (JSException) { }
            catch (JSDisconnectedException) { return; }
        }
        Replace(fallback);
    }

    /// <summary>
    /// Leaves an editor for <paramref name="target"/>: a step back when that is where you came from, otherwise
    /// the editor's place in the history is given to the target.
    /// </summary>
    public Task LeaveAsync(string target)
    {
        if (_trail.Previous == NavigationTrail.Normalize(target)) return BackAsync(target);
        Replace(target);
        return Task.CompletedTask;
    }

    /// <summary>NavigateTo(replace: true) that the trail knows about.</summary>
    public void Replace(string url)
    {
        // The same address may not raise LocationChanged; then there is nothing to swap.
        _replacing = NavigationTrail.Normalize(url) != _trail.Current;
        _nav.NavigateTo(url, replace: true);
    }

    public void Dispose() => _nav.LocationChanged -= OnLocationChanged;
}
