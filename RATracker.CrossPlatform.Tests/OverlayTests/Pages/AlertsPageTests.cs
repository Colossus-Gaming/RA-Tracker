using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RATracker.Models;
using RATracker.WPF.Services;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>alerts.html: an unlock or mastery card slides in for <c>seconds</c>, one alert at a time.</summary>
[TestFixture]
public class AlertsPageTests : PageFixture
{
    public AlertsPageTests() : base(800, 200) { }

    private ILocator Cards => Page.Locator("#stage .card");

    private static Achievement Achievement(int id) => SampleData.Game().Achievements.Single(a => a.Id == id);

    private void PublishMastery()
    {
        UserGameProgress game = SampleData.Game();
        Hub.PublishMastery(AchievementTrackingService.CreateGameInfoFromProgress(game), game.TotalAchievements, game.TotalPoints);
    }

    private async Task ExpectCardAsync(string heading, string title, string line, string? image)
    {
        await Expect(Cards).ToHaveCountAsync(1);
        await Expect(Cards).ToHaveClassAsync(new Regex(@"\bin\b"));
        await Expect(Cards.Locator(".heading")).ToHaveTextAsync(heading);
        await Expect(Cards.Locator(".title")).ToHaveTextAsync(title);
        await Expect(Cards.Locator(".line")).ToHaveTextAsync(line);
        if (image != null)
        {
            await Expect(Cards.Locator("img")).ToHaveAttributeAsync("src", image);
        }
    }

    [TestCase(null, 7)]
    [TestCase("3", 3)]
    public async Task Unlock_ShowsTitleDescriptionPointsAndBadge_ForTheSeconds(string? seconds, int shownFor)
    {
        await PauseClockAsync();
        await OpenAsync("alerts.html" + (seconds == null ? "" : "?seconds=" + seconds));
        Achievement castle = Achievement(104);

        Hub.PublishUnlock(castle);

        await ExpectCardAsync("Achievement unlocked", "Castle Crasher", "Beat the first castle (25 pts)", castle.BadgeUri);
        await Expect(Cards.Locator("img")).ToHaveJSPropertyAsync("naturalWidth", 8);
        await Expect(Cards).ToHaveCSSAsync("transform", "none"); // slid in
        await ShotAsync();

        await Context.Clock.RunForAsync(shownFor * 1000 - 1);
        await Expect(Cards).ToHaveClassAsync(new Regex(@"\bin\b"));
        await Context.Clock.RunForAsync(1);
        await Expect(Cards).Not.ToHaveClassAsync(new Regex(@"\bin\b"));
        await Context.Clock.RunForAsync(600);
        await Expect(Cards).ToHaveCountAsync(0);
    }

    [Test]
    public async Task BonusUnlock_NamesItsSet()
    {
        await OpenAsync("alerts.html");

        Hub.PublishUnlock(Achievement(202));

        await ExpectCardAsync("Achievement unlocked · Bonus", "No Damage", "Beat a castle without getting hit (25 pts)", SampleData.Media + "/Badge/202.png");
    }

    [Test]
    public async Task Mastery_ShowsTheGame_WithAGoldBorder()
    {
        await OpenAsync("alerts.html");

        PublishMastery();

        await ExpectCardAsync("Mastered", "Sample Quest", "SNES/Super Famicom · 8 achievements · 160 pts", SampleData.Media + "/Images/004242.png");
        await Expect(Cards).ToHaveCSSAsync("border-top-color", "rgb(232, 185, 35)");
        await Expect(Cards).ToHaveCSSAsync("transform", "none");
        await ShotAsync();
    }

    [Test]
    public async Task AlertsArrivingTogether_ShowOneAfterAnother()
    {
        await PauseClockAsync();
        await OpenAsync("alerts.html");

        Hub.PublishUnlock(Achievement(104));
        Hub.PublishUnlock(Achievement(202));
        PublishMastery();

        await ExpectCardAsync("Achievement unlocked", "Castle Crasher", "Beat the first castle (25 pts)", null);
        await Context.Clock.RunForAsync(7600);
        await ExpectCardAsync("Achievement unlocked · Bonus", "No Damage", "Beat a castle without getting hit (25 pts)", null);
        await Context.Clock.RunForAsync(7600);
        await ExpectCardAsync("Mastered", "Sample Quest", "SNES/Super Famicom · 8 achievements · 160 pts", null);
        await Context.Clock.RunForAsync(7600);
        await Expect(Cards).ToHaveCountAsync(0);
    }

    [Test]
    public async Task Unlock_BadgeThatFailsToLoad_LeavesItsPlaceEmpty()
    {
        await Context.RouteAsync(SampleData.Media + "/Badge/104.png", route => route.FulfillAsync(new() { Status = 404 }));
        await OpenAsync("alerts.html");

        Hub.PublishUnlock(Achievement(104));

        await ExpectCardAsync("Achievement unlocked", "Castle Crasher", "Beat the first castle (25 pts)", SampleData.Media + "/Badge/104.png");
        await Expect(Cards).ToHaveCSSAsync("transform", "none");
        await Expect(Cards.Locator("img")).ToHaveJSPropertyAsync("complete", true);
        await ShotAsync();
        Assert.That(await IsBlankAsync(Cards.Locator("img")), Is.True, "no broken-image icon on stream");
    }

    [Test]
    public async Task Reload_ShowsNoOldAlert_AndTheNextOneArrives()
    {
        await OpenAsync("alerts.html");
        Hub.PublishUnlock(Achievement(104));
        await Expect(Cards).ToHaveCountAsync(1);

        await ReloadAsync();
        await Expect(Cards).ToHaveCountAsync(0);

        Hub.PublishUnlock(Achievement(105));
        await ExpectCardAsync("Achievement unlocked", "Star Road", "Reach the Star Road (25 pts)", null);
    }

    [Test]
    public async Task Unlock_ShowsMarkupInItsTextAsText()
    {
        await OpenAsync("alerts.html");

        Hub.PublishUnlock(new Achievement { Id = 999, Title = Evil, Description = Evil, Points = 5, BadgeUri = SampleData.Media + "/Badge/999.png" });

        await ExpectCardAsync("Achievement unlocked", Evil, Evil + " (5 pts)", null);
        await Expect(Page.Locator("img[src=x]")).ToHaveCountAsync(0);
        await ShotAsync();
    }
}
