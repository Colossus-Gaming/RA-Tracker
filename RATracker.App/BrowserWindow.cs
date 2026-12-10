using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;

namespace RATracker.App;

/// <summary>
/// A window with a web page in it, for the password sign-in and the guide: the app's one seam around the native web
/// view, so the tests drive the sign-in and the guide with a fake.
/// </summary>
public interface IBrowserWindow
{
    /// <summary>A page finished loading: its address.</summary>
    event Action<Uri>? PageLoaded;

    /// <summary>The window closed: the user closed it, or <see cref="Close"/>.</summary>
    event EventHandler? Closed;

    /// <summary>Loads a page. A window not shown yet opens minimized and out of the taskbar, until <see cref="Show"/>.</summary>
    void Navigate(Uri address);

    /// <summary>Runs a script in the page and returns its result as text (null for none).</summary>
    Task<string?> RunAsync(string script);

    /// <summary>Shows the window, in front.</summary>
    void Show();

    void Close();
}

/// <summary>
/// The real <see cref="IBrowserWindow"/>: the system's web view (WebView2, WKWebView, WebKitGTK or WPE WebKit) under the
/// page's address, private where the web view can be (no cookies or other site data kept).
/// </summary>
public sealed class BrowserWindow : Window, IBrowserWindow
{
    private readonly NativeWebView _web = new();
    private readonly SelectableTextBlock _address = new() { Foreground = new SolidColorBrush(Color.Parse("#888888")), VerticalAlignment = VerticalAlignment.Center };
    private bool _opened;

    public BrowserWindow(string title)
    {
        Title = title;
        (Width, Height) = (1000, 760);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brushes.White; // what a page without a background of its own is on, in any browser
        _web.EnvironmentRequested += (_, e) => KeepNothing(e);
        _web.NavigationCompleted += (_, e) =>
        {
            Uri page = e.Request ?? _web.Source;
            _address.Text = page.ToString(); // so the user sees which site asks for their password
            PageLoaded?.Invoke(page);
        };
        // The address above the page.
        Border bar = new() { Background = new SolidColorBrush(Color.Parse("#252526")), Padding = new(12, 6), Child = _address };
        DockPanel.SetDock(bar, Dock.Top);
        Content = new DockPanel { Children = { bar, _web } };
    }

    /// <summary>
    /// Whether this computer has a web view the app can use. Not on a Linux without WebKitGTK or WPE WebKit, for one: the
    /// app then offers neither the password sign-in nor the guide window, only the API key box and the browser.
    /// </summary>
    public static bool IsAvailable { get; } = Adapters().Any(type => WebViewAdapterInfo.GetAdapterInfo(type).IsInstalled);

    private static WebViewAdapterType[] Adapters() =>
        OperatingSystem.IsWindows() ? [WebViewAdapterType.WebView2, WebViewAdapterType.WebView1]
        : OperatingSystem.IsMacOS() ? [WebViewAdapterType.WkWebView]
        : OperatingSystem.IsLinux() ? [WebViewAdapterType.WpeWebKit, WebViewAdapterType.WebKitGtk]
        : [];

    public event Action<Uri>? PageLoaded;

    public void Navigate(Uri address)
    {
        if (!_opened)
        {
            // The web view only starts in a window that is open: hidden, as the WPF LoginWindow started.
            (WindowState, ShowInTaskbar) = (WindowState.Minimized, false);
            Open();
        }
        _web.Navigate(address);
    }

    // WebView2 gives the result as JSON (a string in quotes); WebKit gives the text.
    public async Task<string?> RunAsync(string script)
    {
        string? result = await _web.InvokeScript(script);
        return result is ['"', .., '"'] ? JsonSerializer.Deserialize<string>(result) : result;
    }

    void IBrowserWindow.Show()
    {
        (WindowState, ShowInTaskbar) = (WindowState.Normal, true);
        Open();
        Activate();
    }

    private void Open()
    {
        if (!_opened)
        {
            _opened = true;
            Show();
        }
    }

    // Private browsing: the sign-in keeps only the Web API key. WPE WebKit has no such switch.
    private static void KeepNothing(WebViewEnvironmentRequestedEventArgs e)
    {
        switch (e)
        {
            case WindowsWebView2EnvironmentRequestedEventArgs webView2:
                webView2.IsInPrivateModeEnabled = true;
                // Not beside the program (WebView2's default), which an installed app may not write to.
                webView2.UserDataFolder = Path.Combine(Path.GetTempPath(), "RATracker-WebView2");
                break;
            case AppleWKWebViewEnvironmentRequestedEventArgs webKit:
                webKit.NonPersistentDataStore = true;
                break;
            case GtkWebViewEnvironmentRequestedEventArgs gtk:
                gtk.EphemeralDataManager = true;
                break;
        }
    }
}
