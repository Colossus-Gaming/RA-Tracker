using Microsoft.Playwright;
using RATracker.Tests.Support;
using RATracker.WPF.Http;

namespace RATracker.Tests.SignInTests;

/// <summary>
/// The desktop app's password sign-in scripts (<see cref="RaSignIn"/>) in headless Chromium, on the fake website: the
/// app runs them in the system's web view (WebView2, WebKit), which no CI runner has. Any request off the fake fails.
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

    // Fills and sends /login; the page the browser lands on.
    private async Task<string> SignIn(string username, string password)
    {
        await _page.GotoAsync(_ra.Url + "/login");
        string result = "";
        string landed = await NextPage(async () => result = await Run(RaSignIn.FillLogin(username, password)));
        Assert.That(result, Is.EqualTo("submitted"));
        return landed;
    }

    // The path of the page the browser goes to next, once loaded (Playwright's RunAndWaitForNavigation is obsolete).
    private async Task<string> NextPage(Func<Task> action)
    {
        TaskCompletionSource<string> landed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnNavigated(object? sender, IFrame frame)
        {
            if (frame == _page.MainFrame) landed.TrySetResult(frame.Url);
        }
        _page.FrameNavigated += OnNavigated;
        try
        {
            await action();
            string url = await landed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await _page.WaitForLoadStateAsync();
            return new Uri(url).AbsolutePath;
        }
        finally
        {
            _page.FrameNavigated -= OnNavigated;
        }
    }

    [Test]
    public async Task SigningIn_ThenTheSettingsPage_GivesTheKey()
    {
        Assert.That(await SignIn(FakeRa.UserName, _ra.Password), Is.EqualTo("/"));

        await _page.GotoAsync(_ra.Url + "/settings");

        Assert.That(new Uri(_page.Url).AbsolutePath, Is.EqualTo("/settings"));
        Assert.That(await Run(RaSignIn.ReadApiKey), Is.EqualTo(FakeRa.ApiKey));
    }

    [Test]
    public async Task AWrongPassword_LandsBackOnTheForm_AndTheSettingsPageStaysShut()
    {
        Assert.That(await SignIn(FakeRa.UserName, "not-the-password"), Is.EqualTo("/login"));

        await _page.GotoAsync(_ra.Url + "/settings");
        Assert.That(new Uri(_page.Url).AbsolutePath, Is.EqualTo("/login"));
    }

    [Test]
    public async Task APassword_IsTypedAsItIs()
    {
        _ra.Password = "q\"u'o\\te </script> +&=% ünï ${x} `y`"; // no line break: a password field drops those

        Assert.That(await SignIn(FakeRa.UserName, _ra.Password), Is.EqualTo("/"));
    }

    // What makes the fake form a fair test: like React's, it ignores a value set the plain way.
    [Test]
    public async Task TheFakeForm_IgnoresValuesSetThePlainWay()
    {
        await _page.GotoAsync(_ra.Url + "/login");
        string landed = await NextPage(() => _page.EvaluateAsync($$"""
            () => {
                for (const [name, value] of [['username', '{{FakeRa.UserName}}'], ['password', '{{_ra.Password}}']]) {
                    const input = document.querySelector(`input[name="${name}"]`);
                    input.value = value;
                    input.dispatchEvent(new Event('input', { bubbles: true }));
                }
                document.querySelector('button[type="submit"]').click();
            }
            """));

        Assert.That(landed, Is.EqualTo("/login"));
    }

    [TestCase("user")]
    [TestCase("username")]
    [TestCase("email")]
    public async Task TheUsernameField_IsFoundByItsName(string name)
    {
        await _page.SetContentAsync($"""
            <form onsubmit="event.preventDefault(); document.title = this.elements[0].value + '|' + this.elements[1].value">
              <input name="{name}"><input name="secret" type="password"><input type="submit">
            </form>
            """);

        Assert.That(await Run(RaSignIn.FillLogin("Someone", "pw")), Is.EqualTo("submitted"));
        Assert.That(await _page.TitleAsync(), Is.EqualTo("Someone|pw"));
    }

    [Test]
    public async Task AFormWithoutAButton_IsSent()
    {
        await _page.SetContentAsync("""
            <form onsubmit="event.preventDefault(); document.title = 'sent'"><input name="user"><input type="password"></form>
            """);

        Assert.That(await Run(RaSignIn.FillLogin("Someone", "pw")), Is.EqualTo("submitted"));
        Assert.That(await _page.TitleAsync(), Is.EqualTo("sent"));
    }

    [TestCase("<form><input name=\"login\"><input type=\"password\"></form>", "fields-not-found")]
    [TestCase("<form><input name=\"user\"></form>", "fields-not-found")]
    [TestCase("<input name=\"user\"><input type=\"password\">", "no-submit-button")]
    public async Task AnotherPage_IsLeftAlone(string html, string result)
    {
        await _page.SetContentAsync(html);

        Assert.That(await Run(RaSignIn.FillLogin("Someone", "pw")), Is.EqualTo(result));
    }

    // Inertia puts a page's props in #app's data-page; older builds in window.__page; another root element is the last try.
    [TestCase("""<div id="app" data-page='{"props":{"userSettings":{"apiKey":"abcdefghijkl"}}}'></div>""")]
    [TestCase("""<div id="app"></div><script>window.__page = { props: { userSettings: { apiKey: 'abcdefghijkl' } } };</script>""")]
    [TestCase("""<main data-page='{"props":{"userSettings":{"apiKey":"abcdefghijkl"}}}'></main>""")]
    public async Task TheKey_IsReadWhereInertiaPutsIt(string html)
    {
        await _page.SetContentAsync(html);

        Assert.That(await Run(RaSignIn.ReadApiKey), Is.EqualTo("abcdefghijkl"));
    }

    [TestCase("""<div id="app" data-page='{"props":{"userSettings":{"apiKey":"short"}}}'></div>""")]
    [TestCase("""<div id="app" data-page='{"props":{"userSettings":{"apiKey":null}}}'></div>""")]
    [TestCase("""<div id="app" data-page='not json'></div>""")]
    [TestCase("""<p>Settings</p>""")]
    public async Task NoKey_ReadsAsNothing(string html)
    {
        await _page.SetContentAsync(html);

        Assert.That(await Run(RaSignIn.ReadApiKey), Is.Empty);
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
