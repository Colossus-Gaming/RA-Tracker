using Microsoft.Playwright;
using RATracker.Models;
using RATracker.WPF.Models;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>gameinfo.html: the game's badge, title, console, developer, publisher, genre and release, each one hideable.</summary>
[TestFixture]
public class GameInfoPageTests : PageFixture
{
    public GameInfoPageTests() : base(500, 320) { }

    // Each part, and how to hide it in the app's settings.
    private static readonly (string Part, Action<GameInfoOverlaySettings> Hide)[] Parts =
    {
        ("badge", s => s.Badge = false),
        ("title", s => s.Title = false),
        ("console", s => s.Console = false),
        ("developer", s => s.Developer = false),
        ("publisher", s => s.Publisher = false),
        ("genre", s => s.Genre = false),
        ("released", s => s.Released = false),
    };

    private static IEnumerable<string> PartNames() => Parts.Select(p => p.Part);

    private async Task ExpectShownAsync(params string[] hidden)
    {
        foreach ((string part, _) in Parts)
        {
            ILocator el = Page.Locator("#" + part);
            await (hidden.Contains(part) ? Expect(el).ToBeHiddenAsync() : Expect(el).ToBeVisibleAsync());
        }
    }

    [Test]
    public async Task GameInfo_ShowsEveryField()
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("gameinfo.html");

        await Expect(Page.Locator("#rows .label")).ToHaveTextAsync(new[] { "Title:", "Console:", "Developer:", "Publisher:", "Genre:", "Released:" });
        await Expect(Page.Locator("#rows .value")).ToHaveTextAsync(new[]
        {
            "Sample Quest", "SNES/Super Famicom", "Sample Developer", "Sample Publisher", "Platformer", "1991-11-21",
        });
        await Expect(Page.Locator("#badge")).ToHaveAttributeAsync("src", SampleData.Media + "/Images/004242.png");
        await Expect(Page.Locator("#badge")).ToHaveJSPropertyAsync("naturalWidth", 8);
        await ExpectShownAsync();
        LocatorBoundingBoxResult? box = await Page.Locator("#box").BoundingBoxAsync();
        Assert.That(new[] { box!.X, box.Y, box.Width, box.Height }, Is.EqualTo(new double[] { 5, 5, 490, 310 }), "the box fills the source");
        await ShotAsync();
    }

    [TestCaseSource(nameof(PartNames))]
    public async Task GameInfo_HidesAField_FromTheAppsSettings_AndShowsItAgain(string part)
    {
        Hub.PublishGame(SampleData.Game());
        await OpenAsync("gameinfo.html");
        await ExpectShownAsync();

        PushSettings(s => Parts.Single(p => p.Part == part).Hide(s.GameInfoOverlay));

        await ExpectShownAsync(part);
        await ShotAsync();

        PushSettings();
        await ExpectShownAsync();
    }

    [TestCaseSource(nameof(PartNames))]
    public async Task GameInfo_HidesAField_FromTheUrl(string part)
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAsync($"gameinfo.html?{part}=0");

        await ExpectShownAsync(part);
    }

    [Test]
    public async Task GameInfo_LeavesOutAFieldTheGameHasNoValueFor()
    {
        UserGameProgress game = SampleData.Game();
        game.Developer = "";
        game.Genre = "";
        Hub.PublishGame(game);

        await OpenAsync("gameinfo.html");

        await ExpectShownAsync("developer", "genre");
        Assert.That(await TextAsync(Page), Does.Not.Match(Placeholder));
        await ShotAsync();
    }

    // As the WPF overlay (GameInfoViewModel.FormatTitle).
    [Test]
    public async Task GameInfo_PutsATrailingTheFirst()
    {
        UserGameProgress game = SampleData.Game();
        game.GameTitle = "Legend of Zelda, The - A Link to the Past";
        Hub.PublishGame(game);

        await OpenAsync("gameinfo.html");

        await Expect(Page.Locator("#title .value")).ToHaveTextAsync("The Legend of Zelda - A Link to the Past");
    }

    [TestCase("", 96, 16, 18, 22)]
    [TestCase("?badgeSize=48&labelSize=10&valueSize=36&titleSize=40", 48, 10, 36, 40)]
    public async Task GameInfo_Sizes_FollowTheUrl(string query, int badge, int label, int value, int title)
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("gameinfo.html" + query);

        await Expect(Page.Locator("#badge")).ToHaveCSSAsync("width", badge + "px");
        await Expect(Page.Locator("#console .label")).ToHaveCSSAsync("font-size", label + "px");
        await Expect(Page.Locator("#console .value")).ToHaveCSSAsync("font-size", value + "px");
        await Expect(Page.Locator("#title .value")).ToHaveCSSAsync("font-size", title + "px");
        await ShotAsync();
    }

    [Test]
    public async Task GameInfo_ShowsMarkupAsText()
    {
        UserGameProgress game = SampleData.Game();
        game.GameTitle = Evil;
        game.Developer = Evil;
        Hub.PublishGame(game);

        await OpenAsync("gameinfo.html");

        await Expect(Page.Locator("#title .value")).ToHaveTextAsync(Evil);
        await Expect(Page.Locator("#developer .value")).ToHaveTextAsync(Evil);
        await Expect(Page.Locator("img[src=x]")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task Reload_ShowsTheLatestGameAgain()
    {
        Hub.PublishGame(SampleData.Game());
        await OpenAsync("gameinfo.html");
        UserGameProgress next = SampleData.Game();
        next.GameTitle = "Sample Quest II";
        next.Released = "1993";
        Hub.PublishGame(next);
        await Expect(Page.Locator("#title .value")).ToHaveTextAsync("Sample Quest II");

        await ReloadAsync();

        await Expect(Page.Locator("#title .value")).ToHaveTextAsync("Sample Quest II");
        await Expect(Page.Locator("#released .value")).ToHaveTextAsync("1993");
    }
}
