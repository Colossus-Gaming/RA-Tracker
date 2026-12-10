using RATracker.Core.Localization;
using RATracker.WPF.Http;

namespace RATracker.App;

/// <summary>
/// The password sign-in, the WPF LoginWindow's flow, for a user without their Web API key at hand. In a hidden browser
/// window it signs in on the RetroAchievements website with the username and password, opens the settings page and
/// reads the key there. Only the key is kept: no cookies, and the caller drops the password. The window shows itself when
/// the sign-in needs the user (a wrong password, a form it doesn't know, or no key after 15 seconds: a check the site
/// asks for, say), so they can sign in by hand; closing it cancels.
/// </summary>
/// <remarks>
/// Signed in means that a page other than /login loaded: after the form was sent, or after the user signed in by hand.
/// The WPF app looked for a cookie named *session* instead, but it only looked once /login was left, and the site sets
/// a session cookie for every visitor anyway, so that check added nothing; and the web views' cookie APIs differ.
/// </remarks>
public sealed class PasswordSignIn
{
    private readonly IBrowserWindow _browser;
    private readonly Uri _site;
    private readonly Action<string> _status;

    /// <param name="browser">A new browser window; the sign-in closes it when done.</param>
    /// <param name="site">The website: <see cref="RaServer.Site"/>.</param>
    /// <param name="status">Says what the sign-in is doing, for the status line.</param>
    public PasswordSignIn(IBrowserWindow browser, string site, Action<string> status)
    {
        _browser = browser;
        _site = new Uri(site.TrimEnd('/') + "/");
        _status = status;
    }

    /// <summary>How long the window stays hidden while no key arrives: the WPF app's 15 seconds.</summary>
    public TimeSpan ShowAfter { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Whether the user closed the window.</summary>
    public bool Cancelled { get; private set; }

    /// <summary>The Web API key; null when the user closed the window or the settings page had no key.</summary>
    public async Task<string?> RunAsync(string username, string password)
    {
        TaskCompletionSource<string?> done = new();
        bool sent = false, signedIn = false, shown = false;

        void Show(string why)
        {
            _status(why);
            if (!shown)
            {
                shown = true;
                _browser.Show();
            }
        }

        async void OnLoaded(Uri page)
        {
            if (done.Task.IsCompleted || page.GetLeftPart(UriPartial.Authority) != _site.GetLeftPart(UriPartial.Authority))
            {
                return; // about:blank, or another site
            }
            bool atLogin = page.AbsolutePath.TrimEnd('/') == "/login";
            try
            {
                if (signedIn)
                {
                    if (atLogin)
                    {
                        // The settings page sent us back: not signed in after all.
                        signedIn = false;
                        Show(LocalizationService.Get("Status_SignInWindow"));
                    }
                    else if (page.AbsolutePath.TrimEnd('/') == "/settings")
                    {
                        string? key = await _browser.RunAsync(RaSignIn.ReadApiKey);
                        done.TrySetResult(string.IsNullOrWhiteSpace(key) ? null : key.Trim());
                    }
                }
                else if (!atLogin)
                {
                    signedIn = true;
                    _status(LocalizationService.Get("Status_ReadingKey"));
                    _browser.Navigate(new Uri(_site, "settings"));
                }
                else if (sent)
                {
                    Show(LocalizationService.Get("Status_SignInFailed")); // back at /login: a wrong password
                }
                else
                {
                    sent = true;
                    if (await _browser.RunAsync(RaSignIn.FillLogin(username, password)) != "submitted")
                    {
                        Show(LocalizationService.Get("Status_SignInWindow"));
                    }
                }
            }
            catch (Exception)
            {
                // A script that failed: the page went on meanwhile, or isn't the one we know. The user takes over.
                Show(LocalizationService.Get("Status_SignInWindow"));
            }
        }

        void OnClosed(object? sender, EventArgs e)
        {
            Cancelled = true;
            done.TrySetResult(null);
        }

        async void ShowLater()
        {
            await Task.Delay(ShowAfter);
            if (!done.Task.IsCompleted && !shown) // not over what showed it already (a wrong password)
            {
                Show(LocalizationService.Get("Status_SignInWindow"));
            }
        }

        _browser.PageLoaded += OnLoaded;
        _browser.Closed += OnClosed;
        try
        {
            _status(LocalizationService.Get("Status_SigningIn"));
            _browser.Navigate(new Uri(_site, "login"));
            ShowLater();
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
