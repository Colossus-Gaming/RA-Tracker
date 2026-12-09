using Microsoft.Playwright;
using RATracker.Models;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>progress.html: the game's icon, title, console and bar, then the WPF overlay's rows.</summary>
[TestFixture]
public class GameProgressPageTests : PageFixture
{
    private static readonly string[] Rows = { "achievements", "points", "truePoints", "ratio", "completed" };

    public GameProgressPageTests() : base(600, 280) { }

    private async Task ExpectRowsAsync(params string[] values)
    {
        await Expect(Page.Locator(".row .label")).ToHaveTextAsync(new[] { "Achievements:", "Points:", "True Points:", "Ratio:", "Completed:" });
        await Expect(Page.Locator(".row .value")).ToHaveTextAsync(values);
    }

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
        // True points are twice the points in the sample.
        await ExpectRowsAsync("4 / 8", "35 / 160", "70 / 320", "2.00", "50%");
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
        await ExpectRowsAsync("4 / 8", "35 / 160", "70 / 320", "2.00", "50%");

        Hub.PublishGame(GameWithAlsoEarned(104));

        await ExpectRowsAsync("5 / 8", "60 / 160", "120 / 320", "2.00", "62.5%");
        await Expect(Page.Locator("#fill")).ToHaveCSSAsync("width", "200px");
    }

    [Test]
    public async Task Progress_RatioBeforeAnyPoints_IsZero()
    {
        UserGameProgress game = SampleData.Game();
        game.Achievements.ForEach(a => a.DateEarned = null);
        game.EarnedPoints = 0;
        game.EarnedAchievements = 0;
        Hub.PublishGame(game);

        await OpenAsync("progress.html");

        await ExpectRowsAsync("0 / 8", "0 / 160", "0 / 320", "0.00", "0%");
    }

    [TestCase("achievements")]
    [TestCase("points")]
    [TestCase("truePoints")]
    [TestCase("ratio")]
    [TestCase("completed")]
    public async Task Progress_RowSwitch_HidesThatRow(string row)
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("progress.html?" + row + "=0");

        await Expect(Page.Locator("#title")).ToHaveTextAsync("Sample Quest");
        foreach (string other in Rows)
        {
            await (other == row ? Expect(Page.Locator("#" + other)).ToBeHiddenAsync() : Expect(Page.Locator("#" + other)).ToBeVisibleAsync());
        }
        await ShotAsync();
    }

    [TestCase("", 18, 24)]
    [TestCase("?labelSize=10&valueSize=48", 10, 48)]
    public async Task Progress_FontSizes_FollowTheUrl(string query, int label, int value)
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("progress.html" + query);

        foreach (string row in Rows)
        {
            await Expect(Page.Locator("#" + row + " .label")).ToHaveCSSAsync("font-size", label + "px");
            await Expect(Page.Locator("#" + row + " .value")).ToHaveCSSAsync("font-size", value + "px");
        }
        await ShotAsync();
    }

    // Everything fits the suggested 600 x 280 source at the default fonts, even with four- and five-digit numbers.
    [Test]
    public async Task Progress_FitsTheSuggestedSource()
    {
        UserGameProgress game = SampleData.Game();
        (game.TotalAchievements, game.EarnedAchievements, game.TotalPoints, game.EarnedPoints) = (1200, 750, 30000, 18750);
        Hub.PublishGame(game);

        await OpenAsync("progress.html");

        await Expect(Page.Locator("#completed")).ToBeVisibleAsync();
        LocatorBoundingBoxResult? last = await Page.Locator("#completed").BoundingBoxAsync();
        LocatorBoundingBoxResult? widest = await Page.Locator("#points").BoundingBoxAsync();
        Assert.That(last!.Y + last.Height, Is.LessThanOrEqualTo(280));
        Assert.That(widest!.X + widest.Width, Is.LessThanOrEqualTo(600));
        await ShotAsync();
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
        await ExpectRowsAsync("6 / 8", "85 / 160", "170 / 320", "2.00", "75%");

        await ReloadAsync();

        await Expect(Page.Locator("#title")).ToHaveTextAsync("Sample Quest");
        await ExpectRowsAsync("6 / 8", "85 / 160", "170 / 320", "2.00", "75%");
        await Expect(Page.Locator("#fill")).ToHaveCSSAsync("width", "240px");
    }
}
