using RATracker.Models;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>
/// The pages in a German browser: numbers, percent and dates follow the browser's language, the same way
/// throughout a page. The words stay English, as in the WPF app.
/// </summary>
[TestFixture]
public class GermanPageTests : PageFixture
{
    // The browser's clock, as in RecentUnlocksPageTests.
    private static readonly DateTime Now = new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc);

    public GermanPageTests() : base(1400, 500, "de-DE") { }

    private async Task ExpectNoPlaceholderAsync() =>
        Assert.That(await TextAsync(Page), Does.Not.Match(Placeholder));

    [Test]
    public async Task Progress_GroupsThousands_AndWritesThePercentTheGermanWay()
    {
        UserGameProgress game = SampleData.Game();
        game.TotalAchievements = 1200;
        game.EarnedAchievements = 750;
        game.TotalPoints = 30000;
        game.EarnedPoints = 18750;
        Hub.PublishGame(game);

        await OpenAsync("progress.html");

        await Expect(Page.Locator(".row .value")).ToHaveTextAsync(new[] { "750 / 1.200", "18.750 / 30.000", "70 / 320", "0,00", "62,5 %" });
        await Expect(Page.Locator("#fill")).ToHaveCSSAsync("width", "200px"); // 62.5 % of the 320 px bar
        await ExpectNoPlaceholderAsync();
        await ShotAsync();
    }

    [Test]
    public async Task User_GroupsThousands_AndWritesTheRatioTheGermanWay()
    {
        UserSummary user = SampleData.User();
        user.Rank = 1234567;
        Hub.PublishUser(user);

        await OpenAsync("user.html");

        await Expect(Page.Locator("#box .row .value")).ToHaveTextAsync(new[] { "#1.234.567", "12.345", "23.456", "1,90" });
        await ExpectNoPlaceholderAsync();
        await ShotAsync();
    }

    [Test]
    public async Task Recent_WritesAnOldDateTheGermanWay_AndStillReadsTimesWithoutAZoneAsUtc()
    {
        // As RetroAchievements sends them: UTC, without a zone. The browser is in Tokyo (UTC+9).
        UserGameProgress game = SampleData.Game();
        foreach ((int id, TimeSpan ago) in new[] { (101, TimeSpan.FromDays(10)), (102, TimeSpan.FromDays(2)), (103, TimeSpan.FromMinutes(5)) })
        {
            game.Achievements.Single(a => a.Id == id).DateEarned = DateTime.SpecifyKind(Now - ago, DateTimeKind.Unspecified);
        }
        game.Achievements.Single(a => a.Id == 201).DateEarned = null;
        Hub.PublishGame(game);
        await Context.Clock.SetFixedTimeAsync(Now);

        await OpenAsync("recent.html");

        await Expect(Page.Locator(".row .title")).ToHaveTextAsync(new[] { "Secret Exit", "Coin Collector", "First Steps" });
        // 21 Nov 20:00 UTC is 22 Nov in Tokyo.
        await Expect(Page.Locator(".row .time")).ToHaveTextAsync(new[] { "5m ago", "2d ago", "22. Nov. 2026" });
        await Expect(Page.Locator(".row .points")).ToHaveTextAsync(new[] { "10", "10", "5" });
        await ExpectNoPlaceholderAsync();
        await ShotAsync();
    }

    [Test]
    public async Task Focus_ShowsThePoints()
    {
        Hub.PublishGame(SampleData.Game());
        Assert.That(Hub.SetFocus(106), Is.True);

        await OpenAsync("focus.html");

        await Expect(Page.Locator("#name")).ToHaveTextAsync("The End");
        await Expect(Page.Locator("#points")).ToHaveTextAsync("50");
        await ExpectNoPlaceholderAsync();
        await ShotAsync();
    }
}

/// <summary>recent.html in a Japanese browser: an old unlock's date in the Japanese way.</summary>
[TestFixture]
public class JapanesePageTests : PageFixture
{
    public JapanesePageTests() : base(450, 500, "ja-JP") { }

    [Test]
    public async Task Recent_WritesAnOldDateTheJapaneseWay_AndStillReadsTimesWithoutAZoneAsUtc()
    {
        DateTime now = new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc);
        UserGameProgress game = SampleData.Game();
        game.Achievements.Single(a => a.Id == 104).DateEarned = DateTime.SpecifyKind(now.AddDays(-10).AddHours(-1), DateTimeKind.Unspecified);
        Hub.PublishGame(game);
        await Context.Clock.SetFixedTimeAsync(now);

        await OpenAsync("recent.html");

        await Expect(Page.Locator(".row .title")).ToHaveTextAsync(new[] { "Secret Exit", "Coin Collector", "Speedy", "First Steps", "Castle Crasher" });
        // 21 Nov 19:00 UTC is 22 Nov 04:00 in Tokyo.
        await Expect(Page.Locator(".row .time").Last).ToHaveTextAsync("2026年11月22日");
        Assert.That(await TextAsync(Page), Does.Not.Match(Placeholder));
        await ShotAsync();
    }
}
