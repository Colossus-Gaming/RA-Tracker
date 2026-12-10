using Microsoft.Playwright;
using RATracker.Tests.Support;
using RATracker.WPF.Http;

namespace RATracker.Tests.SignInTests;

/// <summary>
/// The desktop app's sign-in script (<see cref="RaSignIn"/>) in headless Chromium, on the fake website: the app runs
/// it in the system's web view (WebView2, WebKit), which no CI runner has. Any request off the fake fails.
/// </summary>
[TestFixture]
public sealed class RaSignInScriptTests
{
    private IPlaywright _playwright = null!;
    private IBrowser _browser = null!;
    private IBrowserContext _context = null!;
    private IPage _page = null!;
    private FakeRa _ra = null!;
    private readonly List<string> _offSite = new();

    [OneTimeSetUp]
    public async Task StartBrowser()
    {
        _playwright = await Playwright.CreateAsync();
        _browser = await Chromium.LaunchAsync(_playwright);
    }

    [OneTimeTearDown]
    public async Task StopBrowser()
    {
        await _browser.DisposeAsync();
        _playwright.Dispose();
    }

    [SetUp]
    public async Task OpenPage()
    {
        _ra = new FakeRa();
        _offSite.Clear();
        _context = await _browser.NewContextAsync();
        await _context.RouteAsync(url => !url.StartsWith(_ra.Url, StringComparison.Ordinal), route =>
        {
            _offSite.Add(route.Request.Url);
            return route.AbortAsync();
        });
        _page = await _context.NewPageAsync();
    }

    [TearDown]
    public async Task ClosePage()
    {
        await _context.CloseAsync();
        _ra.Dispose();
        Assert.That(_offSite, Is.Empty, "requests off the fake");
        Assert.That(_ra.Unrecognised, Is.Empty);
    }

    private Task<string> Run(string script) => _page.EvaluateAsync<string>(script);

    // Signs in on /login as a person does, typing into the form; the page the browser lands on.
    private async Task<string> SignIn(string username, string password)
    {
        await _page.GotoAsync(_ra.Url + "/login");
        await _page.FillAsync("input[name=\"username\"]", username);
        await _page.FillAsync("input[name=\"password\"]", password);
        return await NextPage(() => _page.ClickAsync("button[type=\"submit\"]"));
    }

    // The path of the page the browser goes to next, once loaded: a new document, without the old one's mark. (Not
    // Playwright's RunAndWaitForNavigation, which is obsolete; FrameNavigated then WaitForLoadState missed a load.)
    private async Task<string> NextPage(Func<Task> action)
    {
        await _page.EvaluateAsync("() => { window.__before = true; }");
        await action();
        await _page.WaitForFunctionAsync("() => !window.__before && document.readyState === 'complete'");
        return new Uri(_page.Url).AbsolutePath;
    }

    [Test]
    public async Task SigningIn_ThenTheSettingsPage_GivesTheKey()
    {
        Assert.That(await SignIn(FakeRa.UserName, _ra.Password), Is.EqualTo("/"));

        await _page.GotoAsync(_ra.Url + "/settings?tab=applications"); // as the app opens it

        Assert.That(new Uri(_page.Url).AbsolutePath, Is.EqualTo("/settings"));
        Assert.That(await Run(RaSignIn.ReadApiKey), Is.EqualTo(FakeRa.ApiKey));
        Assert.That(await Run(RaSignIn.ReadUsername), Is.EqualTo(FakeRa.UserName));
    }

    [Test]
    public async Task NotSignedIn_TheSettingsPage_SendsTheBrowserToTheForm()
    {
        await _page.GotoAsync(_ra.Url + "/settings");

        Assert.That(new Uri(_page.Url).AbsolutePath, Is.EqualTo("/login"));
        Assert.That(await Run(RaSignIn.ReadApiKey), Is.Empty);
        Assert.That(await Run(RaSignIn.ReadUsername), Is.Empty);
    }

    // Inertia 3 (the site now) puts the page JSON in a script element, escaped as its buildSSRBody does; older versions
    // put it in #app's data-page attribute, where the WPF app read it.
    [TestCase("""<script data-page="app" type="application/json">{"props":{"userSettings":{"apiKey":"abcdefghijkl"}},"url":"\/settings"}</script><div id="app"></div>""")]
    [TestCase("""<script data-page="app" type="application/json">{"props":{"userSettings":{"apiKey":"abcdefghijkl","motto":"\u003cb\u003e"}}}</script><div id="app" data-server-rendered="true"><p>Settings</p></div>""")]
    [TestCase("""<div id="app" data-page='{"props":{"userSettings":{"apiKey":"abcdefghijkl"}}}'></div>""")]
    public async Task TheKey_IsReadWhereInertiaPutsIt(string html)
    {
        await _page.SetContentAsync(html);

        Assert.That(await Run(RaSignIn.ReadApiKey), Is.EqualTo("abcdefghijkl"));
    }

    [TestCase("""<script data-page="app" type="application/json">{"props":{"userSettings":{"apiKey":"short"}}}</script><div id="app"></div>""")]
    [TestCase("""<script data-page="app" type="application/json">{"props":{"userSettings":{"apiKey":null}}}</script><div id="app"></div>""")]
    [TestCase("""<script data-page="app" type="application/json">not json</script><div id="app"></div>""")]
    [TestCase("""<script data-page="app">{"props":{"userSettings":{"apiKey":"abcdefghijkl"}}}</script>""")] // not the JSON one
    [TestCase("""<div id="app" data-page='{"props":{"userSettings":{"apiKey":null}}}'></div>""")]
    [TestCase("""<p>Settings</p>""")]
    public async Task NoKey_ReadsAsNothing(string html)
    {
        await _page.SetContentAsync(html);

        Assert.That(await Run(RaSignIn.ReadApiKey), Is.Empty);
    }

    // The username, not the display name: what the API takes.
    [TestCase("""<script data-page="app" type="application/json">{"props":{"auth":{"user":{"displayName":"Shown","username":"someone"}}}}</script><div id="app"></div>""", "someone")]
    [TestCase("""<div id="app" data-page='{"props":{"auth":{"user":{"displayName":"Shown","username":"someone"}}}}'></div>""", "someone")]
    [TestCase("""<script data-page="app" type="application/json">{"props":{"auth":null}}</script><div id="app"></div>""", "")]
    [TestCase("""<script data-page="app" type="application/json">{"props":{"auth":{"user":{"displayName":"Shown"}}}}</script><div id="app"></div>""", "")]
    [TestCase("""<p>Settings</p>""", "")]
    public async Task TheUsername_IsReadFromTheSharedProps(string html, string username)
    {
        await _page.SetContentAsync(html);

        Assert.That(await Run(RaSignIn.ReadUsername), Is.EqualTo(username));
    }

    [Test]
    public async Task ASettingsPageWithoutTheKey_ReadsAsNothing()
    {
        _ra.KeyOnSettingsPage = false;
        await SignIn(FakeRa.UserName, _ra.Password);

        await _page.GotoAsync(_ra.Url + "/settings");

        Assert.That(await Run(RaSignIn.ReadApiKey), Is.Empty);
    }
}
