using Larmcentralen.App.Services;
using Larmcentralen.Client.Core.Storage;
using Larmcentralen.Client.Core.Sync;
using Microsoft.AspNetCore.Components.WebView.Maui;

namespace Larmcentralen.App;

/// <summary>One window, one BlazorWebView. No XAML pages: every screen is a Razor component.</summary>
public class App : Application
{
    private readonly MauiThemeStore _themes;
    private readonly Pictures _pictures;

    public App(MauiThemeStore themes, Pictures pictures)
    {
        _themes = themes;
        _pictures = pictures;
        // Auto leaves this Unspecified so the window follows Windows; Ljust and Mörkt force it.
        UserAppTheme = MauiThemeStore.ToAppTheme(themes.Load());
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var webView = new BlazorWebView { HostPage = "wwwroot/index.html" };
        webView.WebResourceRequested += OnWebResourceRequested;
#if WINDOWS
        // The window lives as long as the app, so this handler needs no unsubscribe.
        webView.BlazorWebViewInitialized += (_, e) => _themes.Attach(e.WebView);
#endif
        webView.RootComponents.Add(new RootComponent
        {
            Selector = "#app",
            ComponentType = typeof(Larmcentralen.Client.UI.App)
        });

        return new Window(new ContentPage { Content = webView })
        {
            Title = "Larmcentralen",
            MinimumWidth = 720,
            MinimumHeight = 560
        };
    }

    /// <summary>
    /// The texts show pictures from "bilder/name", an address inside the app: they come from this device, also offline. One
    /// that isn't here gives an empty answer, which the page shows as missing (picture-viewer.ts).
    /// </summary>
    private void OnWebResourceRequested(object? sender, WebViewWebResourceRequestedEventArgs e)
    {
        if (PictureStore.NameInUrl(e.Uri.AbsolutePath.TrimStart('/')) is not { } name) return;
        e.Handled = true;
        e.SetResponse(200, "OK", new Dictionary<string, string>
        {
            ["Content-Type"] = PictureStore.ContentTypeOf(name),
            ["Cache-Control"] = "no-store"
        }, ReadAsync());

        async Task<Stream?> ReadAsync() => new MemoryStream(await _pictures.GetAsync(name) ?? []);
    }
}
