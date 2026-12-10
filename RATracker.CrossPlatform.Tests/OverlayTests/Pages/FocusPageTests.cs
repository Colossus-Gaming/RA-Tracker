using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RATracker.Models;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>focus.html: the focused achievement as a banner, sized to the source, with parts left out by <c>hide</c>.</summary>
[TestFixture]
public class FocusPageTests : PageFixture
{
    private static readonly Regex In = new(@"\bin\b");
    private static readonly string[] Parts = { "badge", "title", "line", "points", "description" };

    public FocusPageTests() : base(1400, 350) { }

    private ILocator Banner => Page.Locator("#focus");

    // The sample game, focused on one of its locked achievements.
    private void PublishFocus(int id)
    {
        Hub.PublishGame(SampleData.Game());
        Assert.That(Hub.SetFocus(id), Is.True);
    }

    private async Task ExpectFocusAsync(string title, string points, string description, string badge)
    {
        await Expect(Page.Locator("#name")).ToHaveTextAsync(title);
        await Expect(Page.Locator("#points")).ToHaveTextAsync(points);
        await Expect(Page.Locator("#description")).ToHaveTextAsync(description);
        await Expect(Page.Locator("#badge")).ToHaveAttributeAsync("src", badge);
        await Expect(Banner).ToHaveClassAsync(In);
        await Expect(Banner).ToHaveCSSAsync("opacity", "1");
    }

    [Test]
    public async Task Focus_ShowsTheFocusedAchievement()
    {
        PublishFocus(104);

        await OpenAsync("focus.html");

        await ExpectFocusAsync("Castle Crasher", "25", "Beat the first castle", SampleData.Media + "/Badge/104.png");
        await Expect(Page.Locator("#set")).ToBeHiddenAsync(); // a core achievement has no set tag
        await Expect(Page.Locator("#badge")).ToHaveJSPropertyAsync("naturalWidth", 8);
        await ShotAsync();
    }

    [Test]
    public async Task Focus_ShowsTheSetName_OfABonusAchievement()
    {
        PublishFocus(202);

        await OpenAsync("focus.html");

        await ExpectFocusAsync("No Damage", "25", "Beat a castle without getting hit", SampleData.Media + "/Badge/202.png");
        await Expect(Page.Locator("#set")).ToBeVisibleAsync();
        await Expect(Page.Locator("#set")).ToHaveTextAsync("Bonus");
        await ShotAsync();
    }

    [Test]
    public async Task Focus_FollowsSetFocusAndRefocus()
    {
        PublishFocus(104);
        await OpenAsync("focus.html");
        await ExpectFocusAsync("Castle Crasher", "25", "Beat the first castle", SampleData.Media + "/Badge/104.png");

        Hub.SetFocus(105);
        await ExpectFocusAsync("Star Road", "25", "Reach the Star Road", SampleData.Media + "/Badge/105.png");

        Hub.Refocus(SampleData.Game().Achievements.Single(a => a.Id == 106));
        await ExpectFocusAsync("The End", "50", "Finish the game", SampleData.Media + "/Badge/106.png");
    }

    [Test]
    public async Task Focus_FinishedGame_HidesTheBanner_UntilAGameHasSomethingLocked()
    {
        PublishFocus(104);
        await OpenAsync("focus.html");
        await ExpectFocusAsync("Castle Crasher", "25", "Beat the first castle", SampleData.Media + "/Badge/104.png");

        Hub.Refocus(null); // the last one was unlocked

        await Expect(Banner).Not.ToHaveClassAsync(In);
        await Expect(Banner).ToHaveCSSAsync("opacity", "0");
        await ShotAsync("finished");

        await ReloadAsync();
        await Expect(Page.Locator("#name")).ToHaveTextAsync(""); // the replayed null focus shows nothing
        await Expect(Banner).ToHaveCSSAsync("opacity", "0");

        Hub.PublishGame(SampleData.Game()); // a new game starts at its first locked achievement
        await ExpectFocusAsync("Castle Crasher", "25", "Beat the first castle", SampleData.Media + "/Badge/104.png");
    }

    [TestCase("badge")]
    [TestCase("title")]
    [TestCase("line")]
    [TestCase("points")]
    [TestCase("description")]
    [TestCase("badge, description")]
    public async Task Focus_HidesTheParts_WhenAsked(string hide)
    {
        PublishFocus(202);

        await OpenAsync("focus.html?hide=" + Uri.EscapeDataString(hide));

        await Expect(Banner).ToHaveCSSAsync("opacity", "1");
        string[] hidden = hide.Split(',').Select(p => p.Trim()).ToArray();
        foreach (string part in Parts)
        {
            ILocator el = Page.Locator("#" + part);
            await (hidden.Contains(part) ? Expect(el).ToBeHiddenAsync() : Expect(el).ToBeVisibleAsync());
        }
        await ShotAsync();
    }

    [TestCase(1400, 350, "", 52, 72, 32)]
    [TestCase(700, 175, "", 26, 36, 16)]
    [TestCase(2800, 350, "", 52, 72, 32)]
    [TestCase(1400, 350, "?titleSize=30&pointsSize=40&descriptionSize=20", 60, 80, 40)]
    public async Task Focus_Sizes_FollowTheSourceAndTheUrl(int width, int height, string query, int title, int points, int description)
    {
        await Page.SetViewportSizeAsync(width, height);
        PublishFocus(104);

        await OpenAsync("focus.html" + query);

        // One unit is a px of the WPF 700 x 175 banner, scaled to fit the source.
        double unit = Math.Min(height / 175.0, width / 700.0);
        await Expect(Banner).ToHaveCSSAsync("opacity", "1");
        await Expect(Page.Locator("#name")).ToHaveCSSAsync("font-size", title + "px");
        await Expect(Page.Locator("#points")).ToHaveCSSAsync("font-size", points + "px");
        await Expect(Page.Locator("#description")).ToHaveCSSAsync("font-size", description + "px");
        await Expect(Banner).ToHaveCSSAsync("height", 165 * unit + "px");
        await Expect(Banner).ToHaveCSSAsync("width", width - 10 * unit + "px"); // a wider source stretches the banner
        await Expect(Page.Locator("#badge")).ToHaveCSSAsync("width", 140 * unit + "px");
        await ShotAsync();
    }

    [Test]
    public async Task Focus_BadgeThatFailsToLoad_LeavesItsPlaceEmpty()
    {
        await Context.RouteAsync(SampleData.Media + "/Badge/104.png", route => route.FulfillAsync(new() { Status = 404 }));
        PublishFocus(104);

        await OpenAsync("focus.html");

        await ExpectFocusAsync("Castle Crasher", "25", "Beat the first castle", SampleData.Media + "/Badge/104.png");
        await ShotAsync();
        Assert.That(await IsBlankAsync(Page.Locator("#badge")), Is.True, "no broken-image icon on stream");
    }

    [Test]
    public async Task Focus_ShowsMarkupAsText()
    {
        UserGameProgress game = SampleData.Game();
        Achievement bonus = game.Achievements.Single(a => a.Id == 202);
        bonus.Title = Evil;
        bonus.Description = Evil;
        bonus.SetName = Evil;
        Hub.PublishGame(game);
        Hub.SetFocus(202);

        await OpenAsync("focus.html");

        await Expect(Page.Locator("#name")).ToHaveTextAsync(Evil);
        await Expect(Page.Locator("#description")).ToHaveTextAsync(Evil);
        await Expect(Page.Locator("#set")).ToHaveTextAsync(Evil);
        await Expect(Banner).ToHaveCSSAsync("opacity", "1");
        await Expect(Page.Locator("img[src=x]")).ToHaveCountAsync(0);
        await ShotAsync();
    }

    [Test]
    public async Task Reload_ShowsTheLatestFocusAgain()
    {
        PublishFocus(104);
        await OpenAsync("focus.html");
        Hub.SetFocus(105);
        await ExpectFocusAsync("Star Road", "25", "Reach the Star Road", SampleData.Media + "/Badge/105.png");

        await ReloadAsync();

        await ExpectFocusAsync("Star Road", "25", "Reach the Star Road", SampleData.Media + "/Badge/105.png");
    }
}
