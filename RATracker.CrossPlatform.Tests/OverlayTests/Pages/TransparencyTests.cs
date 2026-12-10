using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>Every overlay page leaves its background clear, so OBS shows the scene behind what it draws.</summary>
[TestFixture]
public class TransparencyTests : PageFixture
{
    public TransparencyTests() : base(800, 500) { }

    // The page and what it draws once it has the sample game, player and focus (and an unlock, for alerts).
    [TestCase("alerts.html", "#stage .card")]
    [TestCase("progress.html", "#game")]
    [TestCase("focus.html", "#focus.in")]
    [TestCase("achievements.html", "#panel")]
    [TestCase("recent.html", "#panel .row")]
    [TestCase("user.html", "#box")]
    [TestCase("media.html", "#panel.in")]
    [TestCase("gameinfo.html", "#box")]
    public async Task OverlayPage_IsTransparent_AroundWhatItDraws(string page, string drawn)
    {
        Hub.PublishGame(SampleData.Game());
        Hub.PublishUser(SampleData.User());
        Hub.SetFocus(104);

        await OpenAsync(page);
        Hub.PublishUnlock(SampleData.Game().Achievements.Single(a => a.Id == 104));

        await Expect(Page.Locator(drawn).First).ToBeVisibleAsync();
        foreach (string element in new[] { "html", "body" })
        {
            Assert.That(await StyleAsync(Page, element, "backgroundColor"), Is.EqualTo("rgba(0, 0, 0, 0)"), element);
            Assert.That(await StyleAsync(Page, element, "backgroundImage"), Is.EqualTo("none"), element);
        }
        await ShotAsync();
    }
}
