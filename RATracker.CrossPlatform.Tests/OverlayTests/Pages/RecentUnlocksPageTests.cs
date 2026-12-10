using Microsoft.Playwright;
using RATracker.Models;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>recent.html: the latest unlocks, newest first, with how long ago, in the colours the URL sets.</summary>
[TestFixture]
public class RecentUnlocksPageTests : PageFixture
{
    // The browser's clock. The sample unlocks are 45 to 90 minutes before it.
    private static readonly DateTime Now = new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc);

    public RecentUnlocksPageTests() : base(450, 500) { }

    private async Task OpenAtNowAsync(string pathAndQuery)
    {
        await Context.Clock.SetFixedTimeAsync(Now);
        await OpenAsync(pathAndQuery);
    }

    // The sample game with these achievements earned at these times.
    private static UserGameProgress GameEarnedAt(params (int Id, DateTime? Earned)[] unlocks)
    {
        UserGameProgress game = SampleData.Game();
        foreach ((int id, DateTime? earned) in unlocks)
        {
            game.Achievements.Single(a => a.Id == id).DateEarned = earned;
        }
        return game;
    }

    [Test]
    public async Task Recent_ListsTheNewestFirst_WithBadgeTimeAndPoints()
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAtNowAsync("recent.html");

        await Expect(Page.Locator(".row .title")).ToHaveTextAsync(new[] { "Secret Exit", "Coin Collector", "Speedy", "First Steps" });
        await Expect(Page.Locator(".row .time")).ToHaveTextAsync(new[] { "45m ago", "1h ago", "1h ago", "1h ago" });
        await Expect(Page.Locator(".row .points")).ToHaveTextAsync(new[] { "10", "10", "10", "5" });
        await Expect(Page.Locator(".row .badge").First).ToHaveAttributeAsync("src", SampleData.Media + "/Badge/103.png");
        await Expect(Page.Locator(".row .badge").First).ToHaveJSPropertyAsync("naturalWidth", 8);
        Assert.That(await Page.Locator(".row").Nth(2).EvaluateAsync<string>("r => getComputedStyle(r).borderBottomStyle"), Is.EqualTo("solid"), "a line between rows");
        Assert.That(await Page.Locator(".row").Last.EvaluateAsync<string>("r => getComputedStyle(r).borderBottomStyle"), Is.EqualTo("none"), "no line under the last row");
        await ShotAsync();
    }

    [TestCase("", 5)]
    [TestCase("?count=2", 2)]
    [TestCase("?count=10", 7)]
    public async Task Recent_Count_LimitsTheList(string query, int rows)
    {
        // Seven unlocks.
        Hub.PublishGame(GameEarnedAt((104, Now.AddMinutes(-3)), (105, Now.AddMinutes(-2)), (202, Now.AddMinutes(-1))));

        await OpenAtNowAsync("recent.html" + query);

        string[] newestFirst = { "No Damage", "Star Road", "Castle Crasher", "Secret Exit", "Coin Collector", "Speedy", "First Steps" };
        await Expect(Page.Locator(".row .title")).ToHaveTextAsync(newestFirst.Take(rows).ToArray());
        await ShotAsync();
    }

    [Test]
    public async Task Recent_TimeText_ReadsTimesWithoutAZoneAsUtc()
    {
        // As RetroAchievements sends them: UTC, without a zone. The browser is in Tokyo (UTC+9).
        DateTime Ago(TimeSpan span) => DateTime.SpecifyKind(Now - span, DateTimeKind.Unspecified);
        Hub.PublishGame(GameEarnedAt(
            (101, Ago(TimeSpan.FromDays(10))),
            (102, Ago(TimeSpan.FromDays(2))),
            (103, Ago(TimeSpan.FromHours(3))),
            (104, Ago(TimeSpan.FromMinutes(5))),
            (105, Ago(TimeSpan.FromSeconds(30))),
            (201, null)));

        await OpenAtNowAsync("recent.html");

        await Expect(Page.Locator(".row .title")).ToHaveTextAsync(new[] { "Star Road", "Castle Crasher", "Secret Exit", "Coin Collector", "First Steps" });
        // Older than a week: the viewer's date (21 Nov 20:00 UTC is 22 Nov in Tokyo).
        await Expect(Page.Locator(".row .time")).ToHaveTextAsync(new[] { "Just now", "5m ago", "3h ago", "2d ago", "Nov 22, 2026" });
        await ShotAsync();
    }

    // The app's Recent Unlocks time zone: automatic (the browser's, here Tokyo), or a chosen one. Windows saves its
    // own ids, which the host turns into the browser's; macOS and Linux save IANA ids.
    [Test]
    public async Task Recent_AChosenTimeZone_ChangesTheDateOfAnOldUnlock()
    {
        // 1 Nov 23:30 UTC: 2 Nov in Tokyo and in Auckland (UTC+13), still 1 Nov in Honolulu (UTC-10).
        Hub.PublishGame(GameEarnedAt((104, new DateTime(2026, 11, 1, 23, 30, 0, DateTimeKind.Utc))));
        await OpenAtNowAsync("recent.html");
        ILocator date = Page.Locator(".row .time").Last;
        await Expect(date).ToHaveTextAsync("Nov 2, 2026");

        PushSettings(s => (s.RecentUnlocksAutoDetectTimezone, s.RecentUnlocksTimezoneId) = (false, "Hawaiian Standard Time"));
        await Expect(date).ToHaveTextAsync("Nov 1, 2026");
        await Expect(Page.Locator(".row .time").First).ToHaveTextAsync("45m ago"); // a recent one says how long ago, in any zone
        await ShotAsync("Honolulu");

        PushSettings(s => (s.RecentUnlocksAutoDetectTimezone, s.RecentUnlocksTimezoneId) = (false, "Pacific/Auckland"));
        await Expect(date).ToHaveTextAsync("Nov 2, 2026");

        PushSettings(s => (s.RecentUnlocksAutoDetectTimezone, s.RecentUnlocksTimezoneId) = (true, "Hawaiian Standard Time"));
        await Expect(Page.Locator(".row .time").Last).ToHaveTextAsync("Nov 2, 2026"); // automatic again: the saved zone is ignored
    }

    [TestCase("Pacific/Honolulu", "Nov 1, 2026")]
    [TestCase("Not/AZone", "Nov 2, 2026")] // one the browser doesn't know: its own
    public async Task Recent_TimeZoneInTheUrl_BeatsTheApps(string zone, string shown)
    {
        Hub.PublishGame(GameEarnedAt((104, new DateTime(2026, 11, 1, 23, 30, 0, DateTimeKind.Utc))));
        PushSettings(s => (s.RecentUnlocksAutoDetectTimezone, s.RecentUnlocksTimezoneId) = (false, "Pacific/Auckland"));

        await OpenAtNowAsync("recent.html?timeZone=" + Uri.EscapeDataString(zone));

        await Page.WaitForFunctionAsync("() => Object.keys(pushed).length > 0");
        await Expect(Page.Locator(".row .time").Last).ToHaveTextAsync(shown);
    }

    [Test]
    public async Task Recent_LiveUnlock_GoesOnTop_AndATestUnlockLeavesWithTheNextGameEvent()
    {
        Hub.PublishGame(SampleData.Game());
        await OpenAtNowAsync("recent.html");
        await Expect(Page.Locator(".row .title").First).ToHaveTextAsync("Secret Exit");

        Hub.SetFocus(104);
        Hub.PublishTestUnlock(); // the focused achievement, still locked

        await Expect(Page.Locator(".row .title")).ToHaveTextAsync(new[] { "Castle Crasher", "Secret Exit", "Coin Collector", "Speedy", "First Steps" });
        await Expect(Page.Locator(".row .time").First).ToHaveTextAsync("Just now");
        await ShotAsync("test unlock");

        Hub.PublishGame(SampleData.Game()); // the next poll

        await Expect(Page.Locator(".row .title")).ToHaveTextAsync(new[] { "Secret Exit", "Coin Collector", "Speedy", "First Steps" });

        Achievement star = SampleData.Game().Achievements.Single(a => a.Id == 105);
        star.DateEarned = Now.AddMinutes(-2);
        Hub.PublishUnlock(star);

        await Expect(Page.Locator(".row .title")).ToHaveTextAsync(new[] { "Star Road", "Secret Exit", "Coin Collector", "Speedy", "First Steps" });
        await Expect(Page.Locator(".row .time").First).ToHaveTextAsync("2m ago");
    }

    [TestCase("", "rgb(255, 255, 255)", "rgb(255, 215, 0)", "rgba(50, 50, 50, 0.784)", "3px")]
    [TestCase("?color=ff0000&accent=00ff00&bg=0000ff80", "rgb(255, 0, 0)", "rgb(0, 255, 0)", "rgba(0, 0, 255, 0.5)", "3px")]
    [TestCase("?color=f00&accent=0f0&bg=00f", "rgb(255, 0, 0)", "rgb(0, 255, 0)", "rgb(0, 0, 255)", "3px")]
    [TestCase("?color=red&accent=gold&bg=transparent&border=0", "rgb(255, 0, 0)", "rgb(255, 215, 0)", "rgba(0, 0, 0, 0)", "0px")]
    public async Task Recent_Colours_FollowTheUrl(string query, string color, string accent, string background, string border)
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAtNowAsync("recent.html" + query);

        await Expect(Page.Locator(".row")).ToHaveCountAsync(4);
        await Expect(Page.Locator(".row .title").First).ToHaveCSSAsync("color", color);
        await Expect(Page.Locator(".row .time").First).ToHaveCSSAsync("color", color);
        await Expect(Page.Locator(".row .points").First).ToHaveCSSAsync("color", color);
        await Expect(Page.Locator("#panel")).ToHaveCSSAsync("background-color", background);
        await Expect(Page.Locator("#panel")).ToHaveCSSAsync("border-top-width", border);
        if (border != "0px")
        {
            await Expect(Page.Locator("#panel")).ToHaveCSSAsync("border-top-color", accent);
        }
        await Expect(Page.Locator(".row").First).ToHaveCSSAsync("border-bottom-color", accent); // the separator
        Assert.That(await StyleAsync(Page, "body", "backgroundColor"), Is.EqualTo("rgba(0, 0, 0, 0)"), "bg paints the panel, not the page");
        await ShotAsync();
    }

    [TestCase("", 64, 16)]
    [TestCase("?scale=2", 128, 32)]
    [TestCase("?scale=0.5", 32, 8)]
    public async Task Recent_Scale_SizesBadgesAndText(string query, int badge, int title)
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAtNowAsync("recent.html" + query);

        await Expect(Page.Locator(".row")).ToHaveCountAsync(4);
        await Expect(Page.Locator(".row .badge").First).ToHaveCSSAsync("width", badge + "px");
        await Expect(Page.Locator(".row .badge").First).ToHaveCSSAsync("height", badge + "px");
        await Expect(Page.Locator(".row .title").First).ToHaveCSSAsync("font-size", title + "px");
        await ShotAsync();
    }

    [Test]
    public async Task Recent_BadgeThatFailsToLoad_LeavesItsPlaceEmpty()
    {
        await Context.RouteAsync(SampleData.Media + "/Badge/103.png", route => route.FulfillAsync(new() { Status = 404 }));
        Hub.PublishGame(SampleData.Game());

        await OpenAtNowAsync("recent.html");

        await Expect(Page.Locator(".row .title").First).ToHaveTextAsync("Secret Exit");
        await Expect(Page.Locator(".row .badge").First).ToHaveJSPropertyAsync("complete", true);
        await ShotAsync();
        Assert.That(await IsBlankAsync(Page.Locator(".row .badge").First), Is.True, "no broken-image icon on stream");
    }

    [Test]
    public async Task Recent_GameWithNothingUnlocked_ShowsNoPanel()
    {
        Hub.PublishGame(SampleData.Game());
        await OpenAtNowAsync("recent.html");
        await Expect(Page.Locator(".row")).ToHaveCountAsync(4);

        Hub.PublishGame(GameEarnedAt((101, null), (102, null), (103, null), (201, null))); // a new game, nothing yet

        await Expect(Page.Locator(".row")).ToHaveCountAsync(0);
        await Expect(Page.Locator("#panel")).ToBeHiddenAsync();
    }

    [Test]
    public async Task Recent_ShowsMarkupAsText()
    {
        UserGameProgress game = SampleData.Game();
        game.Achievements.Single(a => a.Id == 103).Title = Evil;
        Hub.PublishGame(game);

        await OpenAtNowAsync("recent.html");

        await Expect(Page.Locator(".row .title").First).ToHaveTextAsync(Evil);
        await Expect(Page.Locator("img[src=x]")).ToHaveCountAsync(0);
        await ShotAsync();
    }

    [Test]
    public async Task Reload_ShowsTheLatestUnlocksAgain()
    {
        Hub.PublishGame(SampleData.Game());
        await OpenAtNowAsync("recent.html");
        Hub.PublishGame(GameEarnedAt((104, Now.AddMinutes(-10))));
        await Expect(Page.Locator(".row .title").First).ToHaveTextAsync("Castle Crasher");

        await ReloadAsync();

        await Expect(Page.Locator(".row .title")).ToHaveTextAsync(new[] { "Castle Crasher", "Secret Exit", "Coin Collector", "Speedy", "First Steps" });
        await Expect(Page.Locator(".row .time").First).ToHaveTextAsync("10m ago");
    }
}
