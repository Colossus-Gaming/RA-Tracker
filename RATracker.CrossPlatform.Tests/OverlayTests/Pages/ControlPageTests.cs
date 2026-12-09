using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using RATracker.Models;
using RATracker.Overlays;
using RATracker.WPF.Services;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>
/// index.html, the control page: status, account, focus picker, stream labels, the overlay URLs and the test
/// alerts. Saved credentials send the tracker to a closed local port, never to RetroAchievements.
/// </summary>
[TestFixture]
public class ControlPageTests : PageFixture
{
    private string? _raServer;
    private ICredentialProtector _protector = null!;

    public ControlPageTests() : base(1000, 1000) { }

    /// <summary>Keeps the key in plain Base64, and says whether it counts as encrypted.</summary>
    private sealed class TestProtector(bool encrypted) : ICredentialProtector
    {
        public bool IsEncrypted => encrypted;
        public string Description => "a test file";
        public string Protect(string plainText) => Convert.ToBase64String(Encoding.UTF8.GetBytes(plainText));
        public string Unprotect(string protectedText) => Encoding.UTF8.GetString(Convert.FromBase64String(protectedText));
    }

    [OneTimeSetUp]
    public void PointTheTrackerAtAClosedPort()
    {
        _raServer = Environment.GetEnvironmentVariable("RATRACKER_RA_SERVER");
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        Environment.SetEnvironmentVariable("RATRACKER_RA_SERVER", "http://127.0.0.1:" + port);
    }

    [OneTimeTearDown]
    public void RestoreTheRaServer() => Environment.SetEnvironmentVariable("RATRACKER_RA_SERVER", _raServer);

    [SetUp]
    public void UseATestProtector()
    {
        _protector = CredentialProtection.Current;
        CredentialProtection.Current = new TestProtector(encrypted: true);
    }

    [TearDown]
    public async Task ForgetTheAccountAndLabels()
    {
        SettingsService settings = SettingsService.Instance;
        settings.Settings.EnableStreamLabels = false;
        Hub.EnableLabels(false);
        CredentialProtection.Current = _protector;
        if (settings.Settings.Username != "" || settings.Settings.EncryptedApiKey != "")
        {
            settings.Settings.Username = "";
            settings.Settings.EncryptedApiKey = "";
            settings.SaveSettings();
            Hub.Status = "Saved credentials cleared";
            Host.App.Services.GetRequiredService<Tracker>().Restart();
            // Back to waiting for credentials before the closed port goes away.
            for (int i = 0; i < 200 && !Hub.Status.StartsWith("Enter your"); i++)
            {
                await Task.Delay(50);
            }
            Assert.That(Hub.Status, Does.StartWith("Enter your"), "the tracker went back to waiting for credentials");
        }
    }

    [Test]
    public async Task Control_ShowsTheStatus_AndPrefillsTheUsername()
    {
        Hub.Status = "Watching Sample Quest";
        Hub.PublishUser(SampleData.User());
        await PauseClockAsync();

        await OpenAsync("index.html");

        await Expect(Page.Locator("#status")).ToHaveTextAsync("Watching Sample Quest");
        await Expect(Page.Locator("#username")).ToHaveValueAsync("SamplePlayer");
        await ShotAsync();

        Hub.Status = "RetroAchievements error: timed out";
        await Context.Clock.RunForAsync(3000); // the page asks every 3 seconds

        await Expect(Page.Locator("#status")).ToHaveTextAsync("RetroAchievements error: timed out");
    }

    [Test]
    public async Task Control_SaysTheAppIsNotRunning_WhenStatusFails()
    {
        await Context.RouteAsync(Host.Page("status").ToString(), route => route.AbortAsync());

        await OpenAsync("index.html");

        await Expect(Page.Locator("#status")).ToHaveTextAsync("The app is not running.");
    }

    [Test]
    public async Task Control_Save_PostsJson_AndShowsSaved()
    {
        await OpenAsync("index.html");
        await Page.Locator("#username").FillAsync("TestUser");
        await Page.Locator("#apiKey").FillAsync("test-api-key");

        IRequest request = await Page.RunAndWaitForRequestAsync(() => Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync(), Host.Page("settings").ToString());

        Assert.That(request.Method, Is.EqualTo("POST"));
        Assert.That(await request.HeaderValueAsync("content-type"), Is.EqualTo("application/json"));
        Assert.That(request.PostDataJSON()?.ToString(), Is.EqualTo("{\"username\":\"TestUser\",\"apiKey\":\"test-api-key\"}"));
        await Expect(Page.Locator("#saved")).ToHaveTextAsync("Saved.");
        await Expect(Page.Locator("#apiKey")).ToHaveValueAsync(""); // the key doesn't stay on screen
        Assert.That(SettingsService.Instance.Settings.Username, Is.EqualTo("TestUser"));
        Assert.That(SettingsService.Instance.GetApiKey(), Is.EqualTo("test-api-key"));
        await ShotAsync();
    }

    [Test]
    public async Task Control_Save_ShowsTheError()
    {
        await OpenAsync("index.html");
        await Page.Locator("#username").FillAsync("TestUser");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();

        await Expect(Page.Locator("#saved")).ToHaveTextAsync("Enter both your username and your Web API key.");
        Assert.That(SettingsService.Instance.Settings.Username, Is.Empty, "nothing saved");
        await ShotAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Control_KeyWarning_ShowsOnlyWhenTheKeyIsNotEncrypted(bool encrypted)
    {
        CredentialProtection.Current = new TestProtector(encrypted);
        Hub.Status = "Watching Sample Quest";

        await OpenAsync("index.html");

        await Expect(Page.Locator("#status")).ToHaveTextAsync("Watching Sample Quest"); // /status has answered
        if (encrypted)
        {
            await Expect(Page.Locator("#keyWarning")).ToBeHiddenAsync();
        }
        else
        {
            await Expect(Page.Locator("#keyWarning")).ToBeVisibleAsync();
            await Expect(Page.Locator("#keyWarning")).ToContainTextAsync("protected only by a file in your settings folder (a test file)");
        }
        await ShotAsync();
    }

    [Test]
    public async Task Control_FocusPicker_ListsTheLockedAchievementsWithTheirSets_AndSetsTheFocus()
    {
        Hub.PublishGame(SampleData.Game());
        Hub.SetFocus(104);
        IPage focus = await NewPageAsync();
        await OpenAsync("focus.html", focus);
        await Expect(focus.Locator("#name")).ToHaveTextAsync("Castle Crasher");

        await OpenAsync("index.html");

        ILocator picker = Page.Locator("select#focus");
        await Expect(picker.Locator("option")).ToHaveTextAsync(new[] { "Castle Crasher (25 pts)", "Star Road (25 pts)", "The End (50 pts)", "No Damage · Bonus (25 pts)" });
        await Expect(picker).ToHaveValueAsync("104");
        await ShotAsync();

        await picker.SelectOptionAsync("202");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Set focus" }).ClickAsync();

        await Expect(focus.Locator("#name")).ToHaveTextAsync("No Damage");
        await Expect(focus.Locator("#set")).ToHaveTextAsync("Bonus");
        Assert.That(Hub.Focus?.Id, Is.EqualTo(202));

        Hub.SetFocus(106); // moved on by an unlock
        await Expect(picker).ToHaveValueAsync("106");
    }

    [Test]
    public async Task Control_FocusPicker_IsOff_WhenEverythingIsUnlocked()
    {
        UserGameProgress game = SampleData.Game();
        game.Achievements.ForEach(a => a.DateEarned ??= new DateTime(2026, 12, 1, 19, 0, 0, DateTimeKind.Utc));
        Hub.PublishGame(game);

        await OpenAsync("index.html");

        await Expect(Page.Locator("select#focus")).ToBeDisabledAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Set focus" })).ToBeDisabledAsync();
    }

    [Test]
    public async Task Control_FocusPicker_ShowsMarkupAsText()
    {
        UserGameProgress game = SampleData.Game();
        game.Achievements.Single(a => a.Id == 104).Title = Evil;
        Hub.PublishGame(game);

        await OpenAsync("index.html");

        await Expect(Page.Locator("select#focus option").First).ToHaveTextAsync(Evil + " (25 pts)");
        await Expect(Page.Locator("img[src=x]")).ToHaveCountAsync(0);
    }

    [TestCase("unlock", "Achievement unlocked", "Castle Crasher")]
    [TestCase("mastery", "Mastered", "Sample Quest")]
    public async Task Control_TestButton_ShowsTheAlert(string kind, string heading, string title)
    {
        Hub.PublishGame(SampleData.Game());
        Hub.SetFocus(104);
        IPage alerts = await NewPageAsync();
        await OpenAsync("alerts.html", alerts);
        await OpenAsync("index.html");

        await Page.GetByRole(AriaRole.Button, new() { Name = "Test " + kind }).ClickAsync();

        await Expect(alerts.Locator("#stage .card .heading")).ToHaveTextAsync(heading);
        await Expect(alerts.Locator("#stage .card .title")).ToHaveTextAsync(title);
        await Expect(alerts.Locator("#stage .card")).ToHaveCSSAsync("transform", "none");
        await ShotAsync(page: alerts);
    }

    [Test]
    public async Task Control_StreamLabels_SwitchOnAndOff_AndShowTheFolder()
    {
        Hub.PublishGame(SampleData.Game());
        Hub.PublishUser(SampleData.User());
        await OpenAsync("index.html");
        ILocator box = Page.GetByLabel("Write stream-label files");
        await Expect(Page.Locator("#labelsFolder")).ToHaveTextAsync(StreamLabelService.BasePath);
        await Expect(box).Not.ToBeCheckedAsync();

        IRequest on = await Page.RunAndWaitForRequestFinishedAsync(() => box.CheckAsync(), new() { Predicate = r => r.Url.EndsWith("/labels") });

        Assert.That(await on.HeaderValueAsync("content-type"), Is.EqualTo("application/json"));
        Assert.That(on.PostDataJSON()?.ToString(), Is.EqualTo("{\"enabled\":true}"));
        Assert.That(SettingsService.Instance.Settings.EnableStreamLabels, Is.True);
        Assert.That(Directory.EnumerateFiles(StreamLabelService.BasePath, "*", SearchOption.AllDirectories), Is.Not.Empty, "the label files are written");
        await Expect(box).ToBeCheckedAsync();
        await ShotAsync();

        IRequest off = await Page.RunAndWaitForRequestFinishedAsync(() => box.UncheckAsync(), new() { Predicate = r => r.Url.EndsWith("/labels") });

        Assert.That(off.PostDataJSON()?.ToString(), Is.EqualTo("{\"enabled\":false}"));
        Assert.That(SettingsService.Instance.Settings.EnableStreamLabels, Is.False);
    }

    [Test]
    public async Task Control_OverlayUrls_UseThisAppsAddress()
    {
        await OpenAsync("index.html");

        string[] pages = { "alerts", "progress", "focus", "achievements", "recent", "user", "media", "gameinfo" };
        await Expect(Page.Locator("#overlays code[data-path]")).ToHaveTextAsync(pages.Select(p => Origin + "/" + p + ".html").ToArray());
        await ShotAsync();
    }
}
