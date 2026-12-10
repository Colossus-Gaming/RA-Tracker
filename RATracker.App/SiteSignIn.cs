using RATracker.Core.Localization;
using RATracker.WPF.Http;

namespace RATracker.App;

/// <summary>
/// The sign-in for a user without their Web API key at hand: a browser window on the RetroAchievements website's
/// sign-in page, where the user signs in themselves (a password manager and any check the site asks for work as on the
/// site). Once a page other than /login loads, it opens the settings page on its Applications tab (where the user sees
/// the key, should the window stay up), reads the key there and closes the window.
/// Only the key is kept: the window is private, and the password never reaches the app. Closing the window cancels.
/// </summary>
/// <remarks>
/// Signed in means that a page other than /login loaded. If that was a page the user opened before signing in, the
/// settings page sends the window back to /login, and the sign-in waits there again.
/// </remarks>
public sealed class SiteSignIn
{
    private readonly IBrowserWindow _browser;
    private readonly Uri _site;
    private readonly Action<string> _status;

    /// <param name="browser">A new browser window; the sign-in shows it, and closes it when done.</param>
    /// <param name="site">The website: <see cref="RaServer.Site"/>.</param>
    /// <param name="status">Says what the sign-in is doing, for the status line.</param>
    public SiteSignIn(IBrowserWindow browser, string site, Action<string> status)
    {
        _browser = browser;
        _site = new Uri(site.TrimEnd('/') + "/");
        _status = status;
    }

    /// <summary>Whether the user closed the window.</summary>
    public bool Cancelled { get; private set; }

    /// <summary>The Web API key; null when the user closed the window or the settings page had no key.</summary>
    public async Task<string?> RunAsync()
    {
        TaskCompletionSource<string?> done = new();
        bool signedIn = false;

        async void OnLoaded(Uri page)
        {
            if (done.Task.IsCompleted || page.GetLeftPart(UriPartial.Authority) != _site.GetLeftPart(UriPartial.Authority))
            {
                return; // about:blank, or another site
            }
            string path = page.AbsolutePath.TrimEnd('/');
            try
            {
                if (path == "/login")
                {
                    if (signedIn)
                    {
                        signedIn = false; // not after all: the settings page sent the window back here
                        _status(LocalizationService.Get("Status_SignInWindow"));
                    }
                }
                else if (!signedIn)
                {
                    signedIn = true;
                    _status(LocalizationService.Get("Status_ReadingKey"));
                    _browser.Navigate(new Uri(_site, "settings?tab=applications"));
                }
                else if (path == "/settings")
                {
                    string? key = await _browser.RunAsync(RaSignIn.ReadApiKey);
                    done.TrySetResult(string.IsNullOrWhiteSpace(key) ? null : key.Trim());
                }
            }
            catch (Exception)
            {
                done.TrySetResult(null); // the script failed (the window went on meanwhile): the user pastes the key
            }
        }

        void OnClosed(object? sender, EventArgs e)
        {
            Cancelled = true;
            done.TrySetResult(null);
        }

        _browser.PageLoaded += OnLoaded;
        _browser.Closed += OnClosed;
        try
        {
            _status(LocalizationService.Get("Status_SignInWindow"));
            _browser.Navigate(new Uri(_site, "login"));
            _browser.Show();
            return await done.Task;
        }
        finally
        {
            _browser.PageLoaded -= OnLoaded;
            _browser.Closed -= OnClosed;
            if (!Cancelled)
            {
                _browser.Close();
            }
        }
    }
}
