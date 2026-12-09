using Microsoft.Playwright;
using RATracker.Models;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>achievements.html: one set's badges as a grid, locked ones grey (_lock.png), earned ones first.</summary>
[TestFixture]
public class AchievementListPageTests : PageFixture
{
    private static readonly DateTime Earned = new DateTime(2026, 12, 1, 18, 30, 0, DateTimeKind.Utc);

    public AchievementListPageTests() : base(640, 488) { }

    // The badge files in the order a viewer reads them (rows top to bottom, left to right), once nothing moves.
    private Task<string[]> BadgesAsync() => Page.EvaluateAsync<string[]>(@"async () => {
        await Promise.all(document.getAnimations().map(a => a.finished));
        return [...document.querySelectorAll('#grid .badge')]
            .map(img => ({ file: img.getAttribute('src').split('/').pop(), box: img.getBoundingClientRect() }))
            .sort((a, b) => a.box.top - b.box.top || a.box.left - b.box.left)
            .map(b => b.file);
    }");

    private async Task ExpectBadgesAsync(string expected)
    {
        await Expect(Page.Locator("#grid .badge")).ToHaveCountAsync(expected.Split(',').Length);
        Assert.That(string.Join(",", await BadgesAsync()), Is.EqualTo(expected));
    }

    // A core set of `count` achievements, the first `earned` of them earned.
    private static UserGameProgress CoreGame(int count, int earned)
    {
        UserGameProgress game = SampleData.Game();
        game.Achievements.Clear();
        for (int i = 1; i <= count; i++)
        {
            game.Achievements.Add(new Achievement
            {
                Id = 1000 + i, Title = "Achievement " + i, Points = 5, DisplayOrder = i,
                BadgeUri = $"{SampleData.Media}/Badge/{1000 + i}.png", DateEarned = i <= earned ? Earned : null,
            });
        }
        return game;
    }

    [Test]
    public async Task List_ShowsTheCoreSet_LockedBadgesGrey()
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("achievements.html");

        await ExpectBadgesAsync("101.png,102.png,103.png,104_lock.png,105_lock.png,106_lock.png");
        await Expect(Page.Locator("#grid .tile.earned .badge")).ToHaveCountAsync(3);
        await Expect(Page.Locator("#grid .tile.earned .badge").First).ToHaveCSSAsync("border-top-color", "rgb(255, 215, 0)");
        await Expect(Page.Locator("#grid .tile:not(.earned) .badge").First).ToHaveCSSAsync("border-top-color", "rgb(39, 39, 39)");
        await ShotAsync();
    }

    [TestCase("", "102.png,103.png,104.png,101_lock.png,105_lock.png,106_lock.png")]
    [TestCase("?order=unlocked", "102.png,103.png,104.png,101_lock.png,105_lock.png,106_lock.png")]
    [TestCase("?order=display", "101_lock.png,102.png,103.png,104.png,105_lock.png,106_lock.png")]
    public async Task List_PutsEarnedBadgesFirst_UnlessOrderIsDisplay(string query, string expected)
    {
        UserGameProgress game = SampleData.Game();
        game.Achievements.Single(a => a.Id == 101).DateEarned = null;
        game.Achievements.Single(a => a.Id == 104).DateEarned = Earned;
        Hub.PublishGame(game);

        await OpenAsync("achievements.html" + query);

        await ExpectBadgesAsync(expected);
        await ShotAsync();
    }

    [TestCase("", "101.png,102.png,103.png,104_lock.png,105_lock.png,106_lock.png")]
    [TestCase("?set=core", "101.png,102.png,103.png,104_lock.png,105_lock.png,106_lock.png")]
    [TestCase("?set=bonus", "201.png,202_lock.png")]
    [TestCase("?set=Hard%20Mode", "201.png,202_lock.png")]
    [TestCase("?set=hard%20mode", "201.png,202_lock.png")]
    [TestCase("?set=Missing", "101.png,102.png,103.png,104_lock.png,105_lock.png,106_lock.png")]
    public async Task List_Set_PicksASetByNameOrType(string query, string expected)
    {
        UserGameProgress game = SampleData.Game();
        foreach (Achievement a in game.Achievements.Where(a => a.SetType == AchievementSetType.Bonus))
        {
            a.SetName = "Hard Mode"; // a name that isn't its type, so each is tested
        }
        game.AchievementSets[1].SetName = "Hard Mode";
        Hub.PublishGame(game);

        await OpenAsync("achievements.html" + query);

        await ExpectBadgesAsync(expected);
        await ShotAsync();
    }

    // As the WPF overlay followed the dashboard's set picker. A set in the URL fixes the source to that set.
    [Test]
    public async Task List_FollowsTheAppsSetPicker_UnlessTheUrlNamesASet()
    {
        UserGameProgress game = SampleData.Game();
        foreach (Achievement a in game.Achievements.Where(a => a.SetType == AchievementSetType.Bonus))
        {
            a.SetName = "Hard Mode";
        }
        Hub.PublishGame(game);
        IPage core = await NewPageAsync();
        await OpenAsync("achievements.html");
        await OpenAsync("achievements.html?set=core", core);
        await ExpectBadgesAsync("101.png,102.png,103.png,104_lock.png,105_lock.png,106_lock.png");

        PushSettings(set: "Hard Mode"); // picked in the app

        await ExpectBadgesAsync("201.png,202_lock.png");
        await ShotAsync("bonus");
        await core.WaitForFunctionAsync("() => pushed.set === 'Hard Mode'");
        await Expect(core.Locator("#grid .badge")).ToHaveCountAsync(6);

        PushSettings(); // the core set again
        await ExpectBadgesAsync("101.png,102.png,103.png,104_lock.png,105_lock.png,106_lock.png");
    }

    [Test]
    public async Task List_Order_FollowsTheAppsUnlockedFirst_UnlessTheUrlSetsIt()
    {
        UserGameProgress game = SampleData.Game();
        game.Achievements.Single(a => a.Id == 101).DateEarned = null;
        game.Achievements.Single(a => a.Id == 104).DateEarned = Earned;
        Hub.PublishGame(game);
        IPage unlockedFirst = await NewPageAsync();
        await OpenAsync("achievements.html");
        await OpenAsync("achievements.html?order=unlocked", unlockedFirst);
        await ExpectBadgesAsync("102.png,103.png,104.png,101_lock.png,105_lock.png,106_lock.png");

        PushSettings(s => s.AchievementListOverlay.UnlockedFirst = false);

        await ExpectBadgesAsync("101_lock.png,102.png,103.png,104.png,105_lock.png,106_lock.png");
        await unlockedFirst.WaitForFunctionAsync("() => pushed.unlockedFirst === false");
        Assert.That(await unlockedFirst.EvaluateAsync<string>("() => [...document.querySelectorAll('#grid .tile')].sort((a, b) => a.style.order - b.style.order)"
            + ".map(t => t.querySelector('img').getAttribute('src').split('/').pop()).join()"),
            Is.EqualTo("102.png,103.png,104.png,101_lock.png,105_lock.png,106_lock.png"));
    }

    [TestCase("", 64, 4)]
    [TestCase("?size=48", 48, 4)]
    [TestCase("?spacing=0", 64, 0)]
    [TestCase("?size=32&spacing=10", 32, 10)]
    public async Task List_SizeAndSpacing_SetTheBadgesAndTheGapsBetweenThem(string query, int size, int spacing)
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("achievements.html" + query);

        await ExpectBadgesAsync("101.png,102.png,103.png,104_lock.png,105_lock.png,106_lock.png");
        await Expect(Page.Locator("#grid .badge").First).ToHaveCSSAsync("width", size + "px");
        await Expect(Page.Locator("#grid .badge").First).ToHaveCSSAsync("height", size + "px");
        LocatorBoundingBoxResult? first = await Page.Locator("#grid .badge").Nth(0).BoundingBoxAsync();
        LocatorBoundingBoxResult? second = await Page.Locator("#grid .badge").Nth(1).BoundingBoxAsync();
        Assert.That(second!.X - first!.X, Is.EqualTo(size + 4 + 2 * spacing), "badge to badge: the picture, its 2 px border, the spacing either side");
        await ShotAsync();
    }

    [Test]
    public async Task List_DefaultSize_FitsEightBySixBadges()
    {
        Hub.PublishGame(CoreGame(48, 20));

        await OpenAsync("achievements.html");

        await Expect(Page.Locator("#grid .badge")).ToHaveCountAsync(48);
        double[] tops = await Page.EvaluateAsync<double[]>("() => [...document.querySelectorAll('#grid .badge')].map(b => b.getBoundingClientRect().top)");
        Assert.That(tops.GroupBy(t => t).Select(g => g.Count()), Is.EqualTo(Enumerable.Repeat(8, 6)), "badges per row");
        Assert.That(await Page.Locator("#grid").EvaluateAsync<bool>("g => g.scrollHeight <= g.clientHeight"), Is.True, "no scrolling");
        await ShotAsync();
    }

    [Test]
    public async Task List_Scroll_PagesThroughALongList_ThenStartsOver()
    {
        await Page.SetViewportSizeAsync(640, 240); // two rows of eight
        Hub.PublishGame(CoreGame(48, 20)); // six rows
        await PauseClockAsync();
        await OpenAsync("achievements.html?scroll=5");
        await Expect(Page.Locator("#grid .badge")).ToHaveCountAsync(48);
        await Expect(Page.Locator("#grid")).ToHaveJSPropertyAsync("scrollTop", 0);

        await Context.Clock.RunForAsync(5000);
        await Expect(Page.Locator("#grid")).ToHaveJSPropertyAsync("scrollTop", 152); // two rows of 76 px
        Assert.That(await Page.Locator("#grid").EvaluateAsync<int>(
            @"g => { const top = g.getBoundingClientRect().top;
                     return [...g.querySelectorAll('.badge')].filter(b => { const r = b.getBoundingClientRect(); return r.top < top && r.bottom > top; }).length; }"),
            Is.Zero, "no badge of the previous page shows cut off at the top");
        await ShotAsync("page2");

        await Context.Clock.RunForAsync(5000);
        await Expect(Page.Locator("#grid")).ToHaveJSPropertyAsync("scrollTop", 248); // the end
        await ShotAsync("end");

        await Context.Clock.RunForAsync(5000);
        await Expect(Page.Locator("#grid")).ToHaveJSPropertyAsync("scrollTop", 0);
    }

    [Test]
    public async Task List_WithoutScroll_StaysStill()
    {
        await Page.SetViewportSizeAsync(640, 240);
        Hub.PublishGame(CoreGame(48, 20));
        await PauseClockAsync();
        await OpenAsync("achievements.html");
        await Expect(Page.Locator("#grid .badge")).ToHaveCountAsync(48);

        await Context.Clock.RunForAsync(60_000);

        Assert.That(await Page.Locator("#grid").EvaluateAsync<double>("g => g.scrollTop"), Is.Zero);
        Assert.That(await Page.Locator("#grid").EvaluateAsync<bool>("g => g.scrollHeight > g.clientHeight"), Is.True, "precondition: the list is longer than the box");
    }

    [Test]
    public async Task List_UnlockWhileShowing_ColoursTheBadge_AndMovesItToTheEarnedOnes()
    {
        Hub.PublishGame(SampleData.Game());
        await OpenAsync("achievements.html");
        await ExpectBadgesAsync("101.png,102.png,103.png,104_lock.png,105_lock.png,106_lock.png");

        Achievement end = SampleData.Game().Achievements.Single(a => a.Id == 106);
        end.DateEarned = Earned.AddHours(1);
        Hub.PublishUnlock(end);

        await Expect(Page.Locator("#grid .badge[src$='/106.png']")).ToHaveCountAsync(1);
        await Expect(Page.Locator("#grid .tile.earned")).ToHaveCountAsync(4);
        await Expect(Page.Locator("#grid .tile:has(.badge[src$='/106.png'])")).ToHaveCSSAsync("order", "3");
        await ExpectBadgesAsync("101.png,102.png,103.png,106.png,104_lock.png,105_lock.png");
        await ShotAsync();
    }

    [Test]
    public async Task List_TestUnlock_FlipsTheFocusedBadge_UntilTheNextPoll()
    {
        Hub.PublishGame(SampleData.Game());
        Hub.SetFocus(105);
        await OpenAsync("achievements.html");
        await ExpectBadgesAsync("101.png,102.png,103.png,104_lock.png,105_lock.png,106_lock.png");

        Hub.PublishTestUnlock(); // as the WPF app's Test button: preview the focused badge's flip

        await Expect(Page.Locator("#grid .tile.earned")).ToHaveCountAsync(4);
        await Expect(Page.Locator("#grid .tile:has(.badge[src$='/105.png'])")).ToHaveCSSAsync("order", "3");
        await ExpectBadgesAsync("101.png,102.png,103.png,105.png,104_lock.png,106_lock.png");

        Hub.PublishGame(SampleData.Game()); // the next poll: still locked

        await Expect(Page.Locator("#grid .tile.earned")).ToHaveCountAsync(3);
        await Expect(Page.Locator("#grid .tile:has(.badge[src$='/105_lock.png'])")).ToHaveCSSAsync("order", "4");
        await ExpectBadgesAsync("101.png,102.png,103.png,104_lock.png,105_lock.png,106_lock.png");
    }

    [Test]
    public async Task List_BadgeThatFailsToLoad_LeavesItsPlaceEmpty()
    {
        await Context.RouteAsync(SampleData.Media + "/Badge/104_lock.png", route => route.FulfillAsync(new() { Status = 404 }));
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("achievements.html");

        ILocator broken = Page.Locator("#grid .badge[src$='/104_lock.png']");
        await Expect(broken).ToHaveJSPropertyAsync("complete", true);
        await ExpectBadgesAsync("101.png,102.png,103.png,104_lock.png,105_lock.png,106_lock.png");
        await ShotAsync();
        Assert.That(await IsBlankAsync(broken), Is.True, "no broken-image icon on stream");
    }

    [Test]
    public async Task List_IsHidden_ForAGameWithoutAchievements()
    {
        Hub.PublishGame(CoreGame(0, 0));

        await OpenAsync("achievements.html");

        await Expect(Page.Locator("#panel")).ToBeHiddenAsync();
    }

    [Test]
    public async Task Reload_ShowsTheLatestListAgain()
    {
        Hub.PublishGame(SampleData.Game());
        await OpenAsync("achievements.html");
        UserGameProgress later = SampleData.Game();
        later.Achievements.Single(a => a.Id == 104).DateEarned = Earned.AddHours(1);
        Hub.PublishGame(later);
        await Expect(Page.Locator("#grid .tile.earned")).ToHaveCountAsync(4);

        await ReloadAsync();

        await ExpectBadgesAsync("101.png,102.png,103.png,104.png,105_lock.png,106_lock.png");
    }
}
