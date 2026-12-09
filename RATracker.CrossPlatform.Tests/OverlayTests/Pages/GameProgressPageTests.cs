using RATracker.Models;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>progress.html: the game's icon, title, console, counts, percent and bar.</summary>
[TestFixture]
public class GameProgressPageTests : PageFixture
{
    public GameProgressPageTests() : base(600, 120) { }

    // The sample game with these achievements earned too.
    private static UserGameProgress GameWithAlsoEarned(params int[] ids)
    {
        UserGameProgress game = SampleData.Game();
        foreach (Achievement a in game.Achievements.Where(a => ids.Contains(a.Id)))
        {
            a.DateEarned = new DateTime(2026, 12, 1, 19, 30, 0, DateTimeKind.Utc);
        }
        game.EarnedPoints = game.Achievements.Where(a => a.DateEarned != null).Sum(a => a.Points);
        return game;
    }

    [Test]
    public async Task Progress_ShowsTheNumbersPercentAndBar()
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("progress.html");

        await Expect(Page.Locator("#title")).ToHaveTextAsync("Sample Quest");
        await Expect(Page.Locator("#console")).ToHaveTextAsync("SNES/Super Famicom");
        await Expect(Page.Locator("#points")).ToHaveTextAsync("4 / 8 achievements · 35 / 160 pts · 50%");
        await Expect(Page.Locator("#icon")).ToHaveAttributeAsync("src", SampleData.Media + "/Images/004242.png");
        await Expect(Page.Locator("#icon")).ToHaveJSPropertyAsync("naturalWidth", 8);
        await Expect(Page.Locator("#fill")).ToHaveCSSAsync("width", "160px"); // half of the 320 px bar
        await ShotAsync();
    }

    [Test]
    public async Task Progress_FollowsTheNextGameEvent()
    {
        Hub.PublishGame(SampleData.Game());
        await OpenAsync("progress.html");
        await Expect(Page.Locator("#points")).ToHaveTextAsync("4 / 8 achievements · 35 / 160 pts · 50%");

        Hub.PublishGame(GameWithAlsoEarned(104));

        await Expect(Page.Locator("#points")).ToHaveTextAsync("5 / 8 achievements · 60 / 160 pts · 62.5%");
        await Expect(Page.Locator("#fill")).ToHaveCSSAsync("width", "200px");
    }

    [Test]
    public async Task Progress_IconThatFailsToLoad_LeavesItsPlaceEmpty()
    {
        await Context.RouteAsync(SampleData.Media + "/Images/004242.png", route => route.FulfillAsync(new() { Status = 404 }));
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("progress.html");

        await Expect(Page.Locator("#title")).ToHaveTextAsync("Sample Quest");
        await Expect(Page.Locator("#icon")).ToHaveJSPropertyAsync("complete", true);
        await ShotAsync();
        Assert.That(await IsBlankAsync(Page.Locator("#icon")), Is.True, "no broken-image icon on stream");
    }

    [Test]
    public async Task Progress_ShowsMarkupInTheGameAsText()
    {
        UserGameProgress game = SampleData.Game();
        game.GameTitle = Evil;
        game.ConsoleName = Evil;
        Hub.PublishGame(game);

        await OpenAsync("progress.html");

        await Expect(Page.Locator("#title")).ToHaveTextAsync(Evil);
        await Expect(Page.Locator("#console")).ToHaveTextAsync(Evil);
        await Expect(Page.Locator("img[src=x]")).ToHaveCountAsync(0);
        await ShotAsync();
    }

    [Test]
    public async Task Reload_ShowsTheLatestProgressAgain()
    {
        Hub.PublishGame(SampleData.Game());
        await OpenAsync("progress.html");
        Hub.PublishGame(GameWithAlsoEarned(104, 105));
        await Expect(Page.Locator("#points")).ToHaveTextAsync("6 / 8 achievements · 85 / 160 pts · 75%");

        await ReloadAsync();

        await Expect(Page.Locator("#title")).ToHaveTextAsync("Sample Quest");
        await Expect(Page.Locator("#points")).ToHaveTextAsync("6 / 8 achievements · 85 / 160 pts · 75%");
        await Expect(Page.Locator("#fill")).ToHaveCSSAsync("width", "240px");
    }
}
