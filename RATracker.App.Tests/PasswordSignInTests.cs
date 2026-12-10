using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using RATracker.App;
using RATracker.Core.Localization;
using RATracker.WPF.Http;

namespace RATracker.Tests.Desktop;

/// <summary>
/// The password sign-in's steps (the WPF LoginWindow's), on a fake browser window: what it loads, which script it runs
/// where, when it shows the window. The scripts themselves run in Chromium on the fake website
/// (RATracker.CrossPlatform.Tests' RaSignInScriptTests).
/// </summary>
[TestFixture, NonParallelizable]
public class PasswordSignInTests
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

    private PasswordSignIn NewSignIn(TimeSpan? showAfter = null) =>
        new(_browser, Site, _status.Add) { ShowAfter = showAfter ?? TimeSpan.FromMinutes(1) };

    private static string Text(string key) => LocalizationService.Get(key);

    private static async Task<string?> Finish(Task<string?> signIn)
    {
        await Ui.Until(() => signIn.IsCompleted, "the sign-in over");
        return await signIn;
    }

    [AvaloniaTest]
    public async Task ItFillsTheForm_SignsIn_ReadsTheKey_AndClosesTheWindow_NeverShowingIt()
    {
        PasswordSignIn signIn = NewSignIn();

        string? key = await Finish(signIn.RunAsync("Someone", "pa\"ss"));

        Assert.That(key, Is.EqualTo(FakeBrowser.Key));
        Assert.That(_browser.Loaded, Is.EqualTo(new[] { "/login", "/", "/settings" }));
        Assert.That(_browser.Scripts, Is.EqualTo(new[] { RaSignIn.FillLogin("Someone", "pa\"ss"), RaSignIn.ReadApiKey }));
        Assert.That(_status, Is.EqualTo(new[] { Text("Status_SigningIn"), Text("Status_ReadingKey") }));
        Assert.That((_browser.Shown, _browser.IsClosed, signIn.Cancelled), Is.EqualTo((false, true, false)));
    }

    [AvaloniaTest]
    public async Task AWrongPassword_ShowsTheWindow_ForTheUserToSignInByHand()
    {
        _browser.AfterSubmit = "/login";
        Task<string?> running = NewSignIn(showAfter: TimeSpan.FromMilliseconds(100)).RunAsync("Someone", "wrong");

        await Ui.Until(() => _browser.Shown, "the window shown");
        Assert.That(_status.Last(), Is.EqualTo(Text("Status_SignInFailed")));
        Assert.That(_browser.Scripts, Has.Count.EqualTo(1), "the form sent once, not again");
        await Task.Delay(300);
        Assert.That(_status.Last(), Is.EqualTo(Text("Status_SignInFailed")), "not replaced when the wait for the key is up");

        _browser.Load("/"); // the user, signed in

        Assert.That(await Finish(running), Is.EqualTo(FakeBrowser.Key));
        Assert.That(_browser.Loaded.TakeLast(2), Is.EqualTo(new[] { "/", "/settings" }));
        Assert.That(_browser.IsClosed, Is.True);
    }

    [AvaloniaTest]
    public async Task NoKeyOnTheSettingsPage_GivesNoKey_ButIsNoCancel()
    {
        _browser.KeyOnPage = "";
        PasswordSignIn signIn = NewSignIn();

        Assert.That(await Finish(signIn.RunAsync("Someone", "pw")), Is.Null);
        Assert.That((signIn.Cancelled, _browser.IsClosed), Is.EqualTo((false, true)));
    }

    [AvaloniaTest]
    public async Task AFormItDoesNotKnow_ShowsTheWindow_AndClosingItCancels()
    {
        _browser.FillResult = "fields-not-found";
        PasswordSignIn signIn = NewSignIn();
        Task<string?> running = signIn.RunAsync("Someone", "pw");

        await Ui.Until(() => _browser.Shown, "the window shown");
        Assert.That(_status.Last(), Is.EqualTo(Text("Status_SignInWindow")));

        _browser.UserCloses();

        Assert.That(await Finish(running), Is.Null);
        Assert.That(signIn.Cancelled, Is.True);
    }

    [AvaloniaTest]
    public async Task NoKeyInTime_ShowsTheWindow()
    {
        _browser.Responds = false; // a slow site, or a check before the form
        Task<string?> running = NewSignIn(showAfter: TimeSpan.FromMilliseconds(200)).RunAsync("Someone", "pw");

        Ui.Flush();
        Assert.That(_browser.Shown, Is.False, "hidden at first");
        await Ui.Until(() => _browser.Shown, "the window shown after the wait");
        Assert.That(_status.Last(), Is.EqualTo(Text("Status_SignInWindow")));

        _browser.UserCloses();
        Assert.That(await Finish(running), Is.Null);
    }

    [AvaloniaTest]
    public async Task ASessionThatDidNotTake_ShowsTheWindow()
    {
        _browser.SettingsNeedSignIn = true; // the settings page sends the browser back to /login
        Task<string?> running = NewSignIn().RunAsync("Someone", "pw");

        await Ui.Until(() => _browser.Shown, "the window shown");
        Assert.That(_browser.Loaded, Is.EqualTo(new[] { "/login", "/", "/login" }));
        Assert.That(_browser.Scripts, Has.Count.EqualTo(1), "the form not sent again");

        _browser.SettingsNeedSignIn = false;
        _browser.Load("/"); // the user signs in by hand

        Assert.That(await Finish(running), Is.EqualTo(FakeBrowser.Key));
    }

    [AvaloniaTest]
    public async Task PagesOfOtherSites_AreIgnored()
    {
        _browser.Responds = false;
        Task<string?> running = NewSignIn().RunAsync("Someone", "pw");

        _browser.LoadAddress(new Uri("about:blank"));
        _browser.LoadAddress(new Uri("https://elsewhere.test/"));
        Ui.Flush();
        Assert.That(_browser.Scripts, Is.Empty);

        _browser.Responds = true;
        _browser.Load("/login");
        Assert.That(await Finish(running), Is.EqualTo(FakeBrowser.Key));
    }
}

/// <summary>
/// A browser window on a pretend website, the way the real one reports it: pages load after the call that asks for
/// them, on the UI thread. /login's form signs in (to <see cref="AfterSubmit"/>), and /settings has <see cref="KeyOnPage"/>.
/// </summary>
internal sealed class FakeBrowser(string site) : IBrowserWindow
{
    public const string Key = "the-api-key";

    public event Action<Uri>? PageLoaded;
    public event EventHandler? Closed;

    /// <summary>The pages loaded, by path.</summary>
    public List<string> Loaded { get; } = new();

    public List<string> Scripts { get; } = new();
    public bool Shown { get; private set; }
    public bool IsClosed { get; private set; }

    /// <summary>False: nothing ever loads.</summary>
    public bool Responds { get; set; } = true;

    /// <summary>What the form-filling script answers.</summary>
    public string FillResult { get; set; } = "submitted";

    /// <summary>Where the form, sent, lands: the home page, or /login for a wrong password.</summary>
    public string AfterSubmit { get; set; } = "/";

    /// <summary>/settings sends the browser to /login (not signed in).</summary>
    public bool SettingsNeedSignIn { get; set; }

    public string KeyOnPage { get; set; } = Key;

    public void Navigate(Uri address)
    {
        if (Responds)
        {
            Load(address.AbsolutePath == "/settings" && SettingsNeedSignIn ? "/login" : address.AbsolutePath);
        }
    }

    public Task<string?> RunAsync(string script)
    {
        Scripts.Add(script);
        if (script == RaSignIn.ReadApiKey)
        {
            return Task.FromResult<string?>(KeyOnPage);
        }
        if (FillResult == "submitted")
        {
            Load(AfterSubmit);
        }
        return Task.FromResult<string?>(FillResult);
    }

    /// <summary>A page of the site loads (also the user's doing, in the shown window).</summary>
    public void Load(string path) => LoadAddress(new Uri(new Uri(site), path));

    public void LoadAddress(Uri address) => Dispatcher.UIThread.Post(() =>
    {
        if (address.Scheme.StartsWith("http", StringComparison.Ordinal))
        {
            Loaded.Add(address.AbsolutePath);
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
