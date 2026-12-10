namespace RATracker.WPF.Http;

/// <summary>
/// The scripts the desktop apps' sign-ins run in a web view on the RetroAchievements website once the user has signed
/// in there: they read the Web API key (both apps) and the username (the new app) off the settings page. They live
/// here, not in an app, so the tests run them in a real browser against the fake website.
/// </summary>
public static class RaSignIn
{
    // The page's props: Inertia 3 (the site since 2026) puts the page JSON in
    // <script data-page="app" type="application/json">; older versions put it in #app's data-page attribute, where the
    // WPF app first read it. An empty object when neither parses.
    private const string Props = """
        (function () {
            function parse(json) {
                try { return json ? JSON.parse(json) : null; } catch (e) { return null; }
            }
            var script = document.querySelector('script[data-page][type="application/json"]');
            var app = document.getElementById('app');
            var page = parse(script && script.textContent) || parse(app && app.getAttribute('data-page'));
            return (page && page.props) || {};
        })()
        """;

    /// <summary>
    /// Reads the Web API key from /settings, whose props carry it at <c>userSettings.apiKey</c>. Returns "" when there's
    /// no key, or nothing longer than 10 characters.
    /// </summary>
    public const string ReadApiKey = """
        (function (props) {
            var key = props.userSettings && props.userSettings.apiKey;
            return typeof key === 'string' && key.length > 10 ? key : '';
        })(
        """ + Props + ")";

    /// <summary>
    /// Reads the signed-in account's username (what the API takes, not the display name) from any page of the site:
    /// every page shares it at <c>auth.user.username</c>. Returns "" when no one is signed in.
    /// </summary>
    public const string ReadUsername = """
        (function (props) {
            var name = props.auth && props.auth.user && props.auth.user.username;
            return typeof name === 'string' ? name : '';
        })(
        """ + Props + ")";
}
