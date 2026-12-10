using System.Text.Json;

namespace RATracker.WPF.Http;

/// <summary>
/// The scripts the desktop app's password sign-in runs in its web view on the RetroAchievements website (the WPF
/// LoginWindow's): fill in and send the sign-in form, then read the Web API key off the settings page. They live here,
/// not in the app, so the tests run them in a real browser against the fake website.
/// </summary>
public static class RaSignIn
{
    /// <summary>
    /// Fills /login's username (<c>user</c>, <c>username</c> or <c>email</c>) and password fields and sends the form.
    /// The script returns "submitted", or "fields-not-found" / "no-submit-button" when the page isn't the form it knows.
    /// </summary>
    public static string FillLogin(string username, string password) =>
        // JSON is a JavaScript string literal: quotes, backslashes and "</script>" in a password stay text.
        $$"""
        (function (user, password) {
            var u = document.querySelector('input[name="user"]') || document.querySelector('input[name="username"]')
                || document.querySelector('input[name="email"]');
            var p = document.querySelector('input[type="password"]');
            if (!u || !p) return 'fields-not-found';
            // Through the prototype's setter, then an input event: a React form keeps its own copy of what was typed
            // and ignores a value set through the field itself.
            var set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
            set.call(u, user);
            u.dispatchEvent(new Event('input', { bubbles: true }));
            set.call(p, password);
            p.dispatchEvent(new Event('input', { bubbles: true }));
            var button = document.querySelector('button[type="submit"]') || document.querySelector('input[type="submit"]');
            if (button) { button.click(); return 'submitted'; }
            var form = u.closest('form');
            if (form) { form.requestSubmit(); return 'submitted'; }
            return 'no-submit-button';
        })({{JsonSerializer.Serialize(username)}}, {{JsonSerializer.Serialize(password)}})
        """;

    /// <summary>
    /// Reads the Web API key from /settings, an Inertia page: its props are JSON in <c>#app[data-page]</c>, at
    /// <c>props.userSettings.apiKey</c>; else <c>window.__page</c>; else any <c>[data-page]</c>. The script returns ""
    /// when there's none, or nothing longer than 10 characters.
    /// </summary>
    public const string ReadApiKey = """
        (function () {
            function parse(element) {
                try { return element ? JSON.parse(element.getAttribute('data-page')) : null; } catch (e) { return null; }
            }
            function keyOf(page) {
                var key = page && page.props && page.props.userSettings && page.props.userSettings.apiKey;
                return typeof key === 'string' && key.length > 10 ? key : '';
            }
            return keyOf(parse(document.getElementById('app'))) || keyOf(window.__page)
                || keyOf(parse(document.querySelector('[data-page]')));
        })()
        """;
}
