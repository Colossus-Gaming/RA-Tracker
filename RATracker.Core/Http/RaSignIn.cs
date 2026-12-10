namespace RATracker.WPF.Http;

/// <summary>
/// The script both desktop apps' sign-ins (the new app's and the WPF LoginWindow's) run in a web view on the
/// RetroAchievements website, once the user has signed in there: it reads the Web API key off the settings page. It
/// lives here, not in an app, so the tests run it in a real browser against the fake website.
/// </summary>
public static class RaSignIn
{
    /// <summary>
    /// Reads the Web API key from /settings, an Inertia page whose props carry it at <c>props.userSettings.apiKey</c>.
    /// Inertia 3 (the site since 2026) puts the page JSON in <c>&lt;script data-page="app" type="application/json"&gt;</c>;
    /// older versions put it in the <c>data-page</c> attribute of <c>#app</c>, where the WPF app read it. The script
    /// returns "" when there's no key, or nothing longer than 10 characters.
    /// </summary>
    public const string ReadApiKey = """
        (function () {
            function parse(json) {
                try { return json ? JSON.parse(json) : null; } catch (e) { return null; }
            }
            function keyOf(page) {
                var key = page && page.props && page.props.userSettings && page.props.userSettings.apiKey;
                return typeof key === 'string' && key.length > 10 ? key : '';
            }
            var script = document.querySelector('script[data-page][type="application/json"]');
            var app = document.getElementById('app');
            return keyOf(parse(script && script.textContent)) || keyOf(parse(app && app.getAttribute('data-page')));
        })()
        """;
}
