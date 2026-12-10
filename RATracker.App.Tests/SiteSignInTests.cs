using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using RATracker.App;
using RATracker.Core.Localization;
using RATracker.WPF.Http;

namespace RATracker.Tests.Desktop;

/// <summary>
/// The sign-in's steps on a fake browser window, with the user's part played by the test: what it loads, where it
/// reads the key, when it closes. The script itself runs in Chromium on the fake website
/// (RATracker.CrossPlatform.Tests' RaSignInScriptTests).
/// </summary>
[TestFixture, NonParallelizable]
public class SiteSignInTests
{
    private const string Site = "https://ra.test";
    private FakeBrowser _browser = null!;
    private List<string> _status = null!;

    [SetUp]
    public void SetUp()
    {
        _browser = new FakeBrowser(Site);
        _status = new List<string>();
    }

    private SiteSignIn NewSignIn() => new(_browser, Site, _status.Add);

    private static string Text(string key) => LocalizationService.Get(key);

    private static readonly RaAccount Account = new(FakeBrowser.User, FakeBrowser.Key);

    private static async Task<RaAccount?> Finish(Task<RaAccount?> signIn)
    {
        await Ui.Until(() => signIn.IsCompleted, "the sign-in over");
        return await signIn;
    }

    private async Task<Task<RaAccount?>> Begin(SiteSignIn signIn)
    {
        Task<RaAccount?> running = signIn.RunAsync();
        await Ui.Until(() => _browser.Loaded.Count > 0, "the first page loaded");
        return running;
    }

    [AvaloniaTest]
    public async Task ItShowsTheSignInPage_ThenReadsTheKey_OnceTheUserIsIn_AndClosesTheWindow()
    {
        SiteSignIn signIn = NewSignIn();
        Task<RaAccount?> running = await Begin(signIn);

        Assert.That((_browser.Shown, _browser.Loaded), Is.EqualTo((true, new List<string> { "/login" })));
        Assert.That(_browser.Scripts, Is.Empty, "nothing typed for the user");
        Assert.That(_status, Is.EqualTo(new[] { Text("Status_SignInWindow") }));

        _browser.Load("/"); // the user signs in; the site goes to its front page

        Assert.That(await Finish(running), Is.EqualTo(Account));
        Assert.That(_browser.Loaded, Is.EqualTo(new[] { "/login", "/", "/settings?tab=applications" }));
        Assert.That(_browser.Scripts, Is.EqualTo(new[] { RaSignIn.ReadApiKey, RaSignIn.ReadUsername }));
        Assert.That(_status, Is.EqualTo(new[] { Text("Status_SignInWindow"), Text("Status_ReadingKey") }));
        Assert.That((_browser.IsClosed, signIn.Cancelled), Is.EqualTo((true, false)));
    }

    [AvaloniaTest]
    public async Task APageOpenedBeforeSigningIn_EndsBackOnTheForm_AndItWaitsThere()
    {
        _browser.SettingsNeedSignIn = true; // not signed in: the settings page sends the browser to /login
        Task<RaAccount?> running = await Begin(NewSignIn());

        _browser.Load("/register"); // the user looks around first
        await Ui.Until(() => _browser.Loaded.Count == 3, "back on the form");
        Assert.That(_browser.Loaded, Is.EqualTo(new[] { "/login", "/register", "/login" }));
        Assert.That(_browser.Scripts, Is.Empty);
        Assert.That(_status, Is.EqualTo(new[] { Text("Status_SignInWindow"), Text("Status_ReadingKey"), Text("Status_SignInWindow") }));

        _browser.SettingsNeedSignIn = false;
        _browser.Load("/"); // then signs in

        Assert.That(await Finish(running), Is.EqualTo(Account));
        Assert.That(_browser.Loaded.TakeLast(2), Is.EqualTo(new[] { "/", "/settings?tab=applications" }));
    }

    [AvaloniaTest]
    public async Task NoKeyOnTheSettingsPage_GivesNoKey_ButIsNoCancel()
    {
        _browser.KeyOnPage = "";
        SiteSignIn signIn = NewSignIn();
        Task<RaAccount?> running = await Begin(signIn);

        _browser.Load("/");

        Assert.That(await Finish(running), Is.Null);
        Assert.That((signIn.Cancelled, _browser.IsClosed), Is.EqualTo((false, true)));
    }

    [AvaloniaTest]
    public async Task NoUsernameOnThePage_StillGivesTheKey()
    {
        _browser.UsernameOnPage = "";
        Task<RaAccount?> running = await Begin(NewSignIn());

        _browser.Load("/");

        Assert.That(await Finish(running), Is.EqualTo(new RaAccount("", FakeBrowser.Key)));
    }

    [AvaloniaTest]
    public async Task AScriptThatFails_GivesNoKey_InsteadOfWaiting()
    {
        _browser.ScriptFails = true;
        SiteSignIn signIn = NewSignIn();
        Task<RaAccount?> running = await Begin(signIn);

        _browser.Load("/");

        Assert.That(await Finish(running), Is.Null);
        Assert.That((signIn.Cancelled, _browser.IsClosed), Is.EqualTo((false, true)));
    }

    [AvaloniaTest]
    public async Task ClosingTheWindow_Cancels()
    {
        SiteSignIn signIn = NewSignIn();
        Task<RaAccount?> running = await Begin(signIn);

        _browser.UserCloses();

        Assert.That(await Finish(running), Is.Null);
        Assert.That(signIn.Cancelled, Is.True);
    }

    [AvaloniaTest]
    public async Task PagesOfOtherSites_AreIgnored()
    {
        _browser.Responds = false;
        Task<RaAccount?> running = NewSignIn().RunAsync();

        _browser.LoadAddress(new Uri("about:blank"));
        _browser.LoadAddress(new Uri("https://elsewhere.test/"));
        Ui.Flush();
        Assert.That(_browser.Scripts, Is.Empty);
        Assert.That(_status, Is.EqualTo(new[] { Text("Status_SignInWindow") }), "not taken for signed in");

        _browser.Responds = true;
        _browser.Load("/");
        Assert.That(await Finish(running), Is.EqualTo(Account));
    }
}

/// <summary>
/// A browser window on a pretend website, the way the real one reports it: pages load after the call that asks for
/// them, on the UI thread. /settings has <see cref="KeyOnPage"/> and <see cref="UsernameOnPage"/>, or sends the browser to
/// /login.
/// </summary>
internal sealed class FakeBrowser(string site) : IBrowserWindow
{
    public const string Key = "the-api-key";
    public const string User = "SiteUser";

    public event Action<Uri>? PageLoaded;
    public event EventHandler? Closed;

    /// <summary>The pages loaded, by path and query.</summary>
    public List<string> Loaded { get; } = new();

    public List<string> Scripts { get; } = new();
    public bool Shown { get; private set; }
    public bool IsClosed { get; private set; }

    /// <summary>False: nothing ever loads.</summary>
    public bool Responds { get; set; } = true;

    /// <summary>/settings sends the browser to /login (not signed in).</summary>
    public bool SettingsNeedSignIn { get; set; }

    public string KeyOnPage { get; set; } = Key;

    public string UsernameOnPage { get; set; } = User;

    /// <summary>Running a script throws, as WebView2 does when the page goes away meanwhile.</summary>
    public bool ScriptFails { get; set; }

    public void Navigate(Uri address)
    {
        if (Responds)
        {
            Load(address.AbsolutePath == "/settings" && SettingsNeedSignIn ? "/login" : address.PathAndQuery);
        }
    }

    public Task<string?> RunAsync(string script)
    {
        Scripts.Add(script);
        return ScriptFails
            ? Task.FromException<string?>(new InvalidOperationException("the page went away"))
            : Task.FromResult<string?>(script == RaSignIn.ReadApiKey ? KeyOnPage : script == RaSignIn.ReadUsername ? UsernameOnPage : null);
    }

    /// <summary>A page of the site loads (also the user's doing, in the shown window).</summary>
    public void Load(string path) => LoadAddress(new Uri(new Uri(site), path));

    public void LoadAddress(Uri address) => Dispatcher.UIThread.Post(() =>
    {
        if (address.Scheme.StartsWith("http", StringComparison.Ordinal))
        {
            Loaded.Add(address.PathAndQuery);
        }
        PageLoaded?.Invoke(address);
    });

    public void Show() => Shown = true;

    public void Close()
    {
        IsClosed = true;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public void UserCloses() => Close();
}
