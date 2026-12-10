using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>
/// The pages as OBS loads them when the app has just started: no game, user or focus yet (a new host per test).
/// An overlay draws nothing until its first data, then shows it; the control page says what it waits for.
/// </summary>
[TestFixture]
public class BeforeDataPageTests : PageFixture
{
    private string? _raServer;

    public BeforeDataPageTests() : base(800, 500, hostPerTest: true) { }

    // Its tracker has no credentials and idles. Were any saved, it would ask a closed local port.
    [OneTimeSetUp]
    public void PointTheTrackerAtAClosedPort()
    {
        _raServer = Environment.GetEnvironmentVariable("RATRACKER_RA_SERVER");
        Environment.SetEnvironmentVariable("RATRACKER_RA_SERVER", "http://127.0.0.1:1");
    }

    [OneTimeTearDown]
    public void RestoreTheRaServer() => Environment.SetEnvironmentVariable("RATRACKER_RA_SERVER", _raServer);

    // The page and what it draws once it has the sample game, player and focus (and an unlock, for alerts).
    [TestCase("alerts.html", "#stage .card")]
    [TestCase("progress.html", "#game")]
    [TestCase("focus.html", "#focus.in")]
    [TestCase("achievements.html", "#panel")]
    [TestCase("recent.html", "#panel .row")]
    [TestCase("user.html", "#box")]
    [TestCase("media.html", "#panel.in")]
    [TestCase("gameinfo.html", "#box")]
    public async Task OverlayPage_DrawsNothingBeforeData_ThenShowsTheFirst(string page, string drawn)
    {
        await OpenAsync(page);

        await ShotAsync("before");
        Assert.That(await IsClearAsync(Page), Is.True, "nothing drawn, not even a broken picture");
        Assert.That(await TextAsync(Page), Does.Not.Match(Placeholder).And.Not.Contain("0 / 0"), "no placeholder waiting to show");
        Assert.That(await Page.EvaluateAsync<string[]>("() => [...document.images].map(i => i.getAttribute('src')).filter(s => s !== null)"),
            Is.Empty, "no picture asked for");

        Hub.PublishGame(SampleData.Game());
        Hub.PublishUser(SampleData.User());
        Hub.SetFocus(104);
        Hub.PublishUnlock(SampleData.Game().Achievements.Single(a => a.Id == 104));

        await Expect(Page.Locator(drawn).First).ToBeVisibleAsync();
        Assert.That(await TextAsync(Page), Does.Not.Match(Placeholder));
        Assert.That(await IsClearAsync(Page), Is.False, "it draws now");
        await ShotAsync();
    }

    [Test]
    public async Task Control_BeforeAnyGame_WaitsForOne_AndShowsTheStatus()
    {
        await OpenAsync("index.html");

        await Expect(Page.Locator("#status")).ToHaveTextAsync("Enter your RetroAchievements username and Web API key.");
        await Expect(Page.Locator("#focus")).ToBeDisabledAsync();
        await Expect(Page.Locator("#focus option")).ToHaveTextAsync(new[] { "Waiting for a game…" });
        await Expect(Page.Locator("#setFocus")).ToBeDisabledAsync();
        Assert.That(await TextAsync(Page), Does.Not.Match(Placeholder));
        await ShotAsync();
    }
}
