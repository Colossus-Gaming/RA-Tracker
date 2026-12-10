using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RATracker.Models;
using RATracker.WPF.Models;
using RATracker.WPF.Services;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>
/// alerts.html: an unlock or mastery card comes in for <c>seconds</c>, one alert at a time, shaped by the app's Alerts
/// settings (a URL parameter wins), in a subset's colours for a subset. Custom videos and the layout editor are in
/// AlertVideoPageTests.
/// </summary>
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

    // ---- The container: the app's settings, live; a URL parameter wins; replayed on load ---------------------

    /// <summary>
    /// One container setting: the style it gives <paramref name="Selector"/> by default (null: not checked), once
    /// <paramref name="Push"/> is pushed, and with <paramref name="Query"/> in the URL whatever is pushed.
    /// </summary>
    public sealed record Look(string Selector, string Css, string? Default, Action<AlertsOverlaySettings> Push, string Pushed, string Query, string FromQuery);

    private static readonly Look[] Looks =
    {
        new(".card", "width", "500px", a => a.Width = 640, "640px", "width=300", "300px"),
        new(".card", "height", null, a => a.Height = 150, "150px", "height=120", "120px"),
        new(".card", "padding-left", "15px", a => a.Padding = 30, "30px", "padding=5", "5px"),
        new(".card", "border-top-left-radius", "10px", a => a.Radius = 0, "0px", "radius=24", "24px"),
        new(".card > img", "width", "96px", a => a.BadgeSize = 64, "64px", "badgeSize=48", "48px"),
        new(".card > img", "border-top-left-radius", "5px", a => a.BadgeRadius = 20, "20px", "badgeRadius=0", "0px"),
        new(".card", "column-gap", "15px", a => a.Spacing = 30, "30px", "spacing=4", "4px"),
        new(".card", "left", "20px", a => a.Left = 100, "100px", "left=0", "0px"),
        new(".card", "top", "20px", a => a.Top = 50, "50px", "top=0", "0px"),
        new(".card", "flex-direction", "row", a => a.Badge = "Top", "column", "badge=right", "row-reverse"),
    };

    private static IEnumerable<TestCaseData> ContainerLooks() => Looks.Select(l => new TestCaseData(l).SetArgDisplayNames(l.Selector, l.Css));

    private Task ExpectLookAsync(Look look, string value) => Expect(Page.Locator(look.Selector).First).ToHaveCSSAsync(look.Css, value);

    // An alert that stays on screen while the test looks at it.
    private async Task ShowAnUnlockAsync()
    {
        Hub.PublishUnlock(Achievement(104));
        await Expect(Cards).ToHaveClassAsync(new Regex(@"\bin\b"));
    }

    [TestCaseSource(nameof(ContainerLooks))]
    public async Task ContainerSettings_ApplyLive(Look look)
    {
        await OpenAsync("alerts.html?seconds=600");
        await ShowAnUnlockAsync();
        if (look.Default != null) await ExpectLookAsync(look, look.Default);

        PushSettings(s => look.Push(s.AlertsOverlay));

        await ExpectLookAsync(look, look.Pushed);
        await ShotAsync();
        PushSettings(); // Reset, in the app
        if (look.Default != null) await ExpectLookAsync(look, look.Default);
    }

    [TestCaseSource(nameof(ContainerLooks))]
    public async Task ContainerSettings_AUrlParameterWins(Look look)
    {
        PushSettings(s => look.Push(s.AlertsOverlay));
        await OpenAsync("alerts.html?seconds=600&" + look.Query);
        await Page.WaitForFunctionAsync("() => Object.keys(pushed).length > 0");
        await ShowAnUnlockAsync();
        await ExpectLookAsync(look, look.FromQuery);

        await Page.EvaluateAsync("() => window.before = JSON.stringify(pushed)");
        PushSettings();
        await Page.WaitForFunctionAsync("() => JSON.stringify(pushed) !== window.before");
        await ExpectLookAsync(look, look.FromQuery);
    }

    [TestCaseSource(nameof(ContainerLooks))]
    public async Task ContainerSettings_AreReplayed_WhenThePageLoadsOrReloads(Look look)
    {
        PushSettings(s => look.Push(s.AlertsOverlay));

        await OpenAsync("alerts.html?seconds=600");
        await ShowAnUnlockAsync();
        await ExpectLookAsync(look, look.Pushed);

        await ReloadAsync();
        await ShowAnUnlockAsync();
        await ExpectLookAsync(look, look.Pushed);
    }

    [TestCase("Left")]
    [TestCase("Right")]
    [TestCase("Top")]
    [TestCase("Bottom")]
    [TestCase("Hidden")]
    public async Task TheBadge_SitsWhereTheSettingSays(string placement)
    {
        await Page.SetViewportSizeAsync(800, 400);
        PushSettings(s => s.AlertsOverlay.Badge = placement);
        await OpenAsync("alerts.html?seconds=600");
        await ShowAnUnlockAsync();

        ILocator badge = Cards.Locator("img"), text = Cards.Locator(".text");
        LocatorBoundingBoxResult t = (await text.BoundingBoxAsync())!, card = (await Cards.BoundingBoxAsync())!;
        if (placement == "Hidden")
        {
            await Expect(badge).ToBeHiddenAsync();
            Assert.That(t.X - card.X, Is.EqualTo(2 + 15).Within(0.5), "the text starts at the padding");
        }
        else
        {
            LocatorBoundingBoxResult b = (await badge.BoundingBoxAsync())!;
            bool where = placement switch
            {
                "Left" => b.X + b.Width + 15 <= t.X + 0.5,
                "Right" => t.X + t.Width + 15 <= b.X + 0.5,
                "Top" => b.Y + b.Height + 15 <= t.Y + 0.5,
                _ => t.Y + t.Height + 15 <= b.Y + 0.5,
            };
            Assert.That(where, Is.True, $"badge {b.X},{b.Y} {b.Width}x{b.Height}; text {t.X},{t.Y} {t.Width}x{t.Height}");
        }
        await ShotAsync();
    }

    // ---- The switches ------------------------------------------------------------------------------------------

    [TestCase("settings")]
    [TestCase("url")]
    public async Task ASwitchedOffKind_ShowsNothing(string how)
    {
        await PauseClockAsync();
        if (how == "settings") PushSettings(s => s.AlertsOverlay.Unlocks = false);
        await OpenAsync(how == "settings" ? "alerts.html" : "alerts.html?unlocks=0");

        // Were the unlock queued, it would come first.
        Hub.PublishUnlock(Achievement(104));
        PublishMastery();
        await ExpectCardAsync("Mastered", "Sample Quest", "SNES/Super Famicom · 8 achievements · 160 pts", null);
        await Context.Clock.RunForAsync(7600);
        await Expect(Cards).ToHaveCountAsync(0);

        if (how == "settings") PushSettings(s => s.AlertsOverlay.Masteries = false);
        else await OpenAsync("alerts.html?masteries=0");
        PublishMastery();
        Hub.PublishUnlock(Achievement(105));
        await ExpectCardAsync("Achievement unlocked", "Star Road", "Reach the Star Road (25 pts)", null);
        await Context.Clock.RunForAsync(7600);
        await Expect(Cards).ToHaveCountAsync(0);
    }

    // ---- Subsets: the set's colour on the border and a corner badge (AchievementSetVisuals.cs) -----------------

    [TestCase(AchievementSetType.Bonus, "rgb(155, 89, 214)")]
    [TestCase(AchievementSetType.Specialty, "rgb(46, 163, 255)")]
    [TestCase(AchievementSetType.Exclusive, "rgb(255, 87, 87)")]
    [TestCase(AchievementSetType.Challenge, "rgb(255, 179, 0)")]
    public async Task ASubsetUnlockAndMastery_WearTheSetsColour_AndItsBadge(AchievementSetType type, string colour)
    {
        await PauseClockAsync();
        await OpenAsync("alerts.html");
        UserGameProgress game = SampleData.Game(); // its subset, made this test's type
        AchievementSetProgress subset = game.AchievementSets.Single(set => set.SetId == 2);
        (subset.SetName, subset.SetType) = ("Odd Jobs", type);
        Hub.PublishGame(game);

        Hub.PublishUnlock(new Achievement { Id = 900, Title = "Side Quest", Description = "Do it", Points = 10, BadgeUri = SampleData.Media + "/Badge/900.png", SetName = "Odd Jobs", SetType = type });
        Hub.PublishTestSubsetMastery();

        await ExpectCardAsync("Achievement unlocked · Odd Jobs", "Side Quest", "Do it (10 pts)", null);
        await ExpectSubsetAsync(type, colour);
        await ShotAsync("unlock");
        await Context.Clock.RunForAsync(7600);
        await ExpectCardAsync("Mastered · Odd Jobs", "Sample Quest", "SNES/Super Famicom · 2 achievements · 35 pts", null);
        await ExpectSubsetAsync(type, colour);
        await ShotAsync("mastery");
    }

    private async Task ExpectSubsetAsync(AchievementSetType type, string colour)
    {
        await Expect(Cards).ToHaveCSSAsync("border-top-color", colour);
        await Expect(Cards.Locator(".set-badge")).ToHaveTextAsync(type.ToString().ToUpperInvariant());
        await Expect(Cards.Locator(".set-badge")).ToHaveCSSAsync("background-color", colour);
    }

    [TestCase(AchievementSetType.Core, "Base Set", "Achievement unlocked")]
    [TestCase(AchievementSetType.Unknown, "Mystery Set", "Achievement unlocked · Mystery Set")]
    public async Task CoreAndUnknownSets_KeepTheStandardLook(AchievementSetType type, string set, string heading)
    {
        await OpenAsync("alerts.html");

        Hub.PublishUnlock(new Achievement { Id = 901, Title = "Plain", Description = "Plain", Points = 5, SetName = set, SetType = type });

        await ExpectCardAsync(heading, "Plain", "Plain (5 pts)", null);
        await Expect(Cards).ToHaveCSSAsync("border-top-color", "rgb(91, 141, 239)");
        await Expect(Cards.Locator(".set-badge")).ToHaveCountAsync(0);
    }

    [Test]
    public async Task TheSubsetTestUnlock_IsABonusUnlock()
    {
        await OpenAsync("alerts.html");

        Hub.PublishTestSubsetUnlock();

        await ExpectCardAsync("Achievement unlocked · Bonus", "Bonus Challenge Complete!", "This is what a subset unlock looks like. (25 pts)", SampleData.Media + "/Badge/652178.png");
        await ExpectSubsetAsync(AchievementSetType.Bonus, "rgb(155, 89, 214)");
    }

    // ---- ?preview ----------------------------------------------------------------------------------------------

    [Test]
    public async Task Preview_PlaysSampleAlerts_WithTheSettings_AndTheLivePageNever()
    {
        await PauseClockAsync();
        IPage live = await NewPageAsync();
        await OpenAsync("alerts.html?preview");
        await OpenAsync("alerts.html", live);

        await ExpectCardAsync("Achievement unlocked", "Castle Crusher", "Defeat the first castle boss (25 pts)", null);
        Assert.That(await TextAsync(Page), Does.Not.Match(Placeholder));
        PushSettings(s => s.AlertsOverlay.Width = 600);
        await Expect(Cards).ToHaveCSSAsync("width", "600px");
        await ShotAsync("preview");
        await Context.Clock.RunForAsync(7600);
        await ExpectCardAsync("Mastered", "Sample Adventure", "SNES/Super Famicom · 8 achievements · 200 pts", null);
        await Context.Clock.RunForAsync(7600 + 1500);
        await ExpectCardAsync("Achievement unlocked", "Castle Crusher", "Defeat the first castle boss (25 pts)", null); // round again

        Assert.That(await IsClearAsync(live), Is.True, "the live page shows no sample");
        Assert.That(await live.Locator("#stage .card").CountAsync(), Is.Zero);
    }
}
