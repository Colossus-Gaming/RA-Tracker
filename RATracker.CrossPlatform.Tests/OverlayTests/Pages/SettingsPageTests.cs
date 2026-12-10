using Microsoft.Playwright;
using RATracker.WPF.Models;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>
/// Every overlay page with the app's overlay settings: they apply live when the app pushes them, a URL parameter for
/// the same option wins, and a page that loads or reloads gets them again. ?preview shows sample data with the
/// settings applied; the live page never shows a sample. A new host per test, so each starts at the defaults.
/// </summary>
[TestFixture]
public class SettingsPageTests : PageFixture
{
    public SettingsPageTests() : base(800, 500, hostPerTest: true) { }

    /// <summary>
    /// One option of a page, at its OBS size: the style it gives <paramref name="Selector"/> by default, once
    /// <paramref name="Push"/> is pushed, and with <paramref name="Query"/> in the URL whatever is pushed.
    /// </summary>
    public sealed record Probe(string Page, int Width, int Height, string Selector, string Css, string Default,
        Action<AppSettings> Push, string Pushed, string Query, string FromQuery);

    private static readonly Probe[] Probes =
    {
        new("focus.html", 700, 175, "#name", "font-size", "26px", s => s.FocusOverlay.TitleSize = 40, "40px", "?titleSize=30", "30px"),
        new("focus.html", 700, 175, "#line", "display", "block", s => s.FocusOverlay.Line = false, "none", "?hide=description", "block"),
        new("focus.html", 700, 175, "#badge", "width", "140px", s => s.FocusOverlay.BadgeSize = 100, "100px", "?badgeSize=60", "60px"),
        new("user.html", 400, 200, "#rank .label", "font-size", "18px", s => s.UserInfoOverlay.LabelSize = 30, "30px", "?labelSize=12", "12px"),
        new("user.html", 400, 200, "#ratio", "display", "flex", s => s.UserInfoOverlay.Ratio = false, "none", "?ratio=1", "flex"),
        new("gameinfo.html", 500, 320, "#title .value", "font-size", "22px", s => s.GameInfoOverlay.TitleSize = 30, "30px", "?titleSize=14", "14px"),
        new("gameinfo.html", 500, 320, "#genre", "display", "flex", s => s.GameInfoOverlay.Genre = false, "none", "?genre=1", "flex"),
        new("gameinfo.html", 500, 320, "#badge", "width", "96px", s => s.GameInfoOverlay.BadgeSize = 150, "150px", "?badgeSize=48", "48px"),
        new("progress.html", 600, 280, "#points .value", "font-size", "24px", s => s.GameProgressOverlay.ValueSize = 40, "40px", "?valueSize=12", "12px"),
        new("progress.html", 600, 280, "#truePoints", "display", "flex", s => s.GameProgressOverlay.TruePoints = false, "none", "?truePoints=1", "flex"),
        new("recent.html", 450, 500, ".row .title", "font-size", "16px", s => s.RecentUnlocksOverlay.TitleSize = 24, "24px", "?titleSize=10", "10px"),
        new("recent.html", 450, 500, ".row .badge", "width", "64px", s => s.RecentUnlocksOverlay.BadgeSize = 100, "100px", "?badgeSize=32", "32px"),
        new("recent.html", 450, 500, ".row", "margin-bottom", "10px", s => s.RecentUnlocksOverlay.Spacing = 20, "20px", "?spacing=2", "2px"),
        new("achievements.html", 640, 488, "#grid .badge", "width", "64px", s => s.AchievementListOverlay.Size = 48, "48px", "?size=32", "32px"),
        new("achievements.html", 640, 488, "#grid .tile", "margin-top", "4px", s => s.AchievementListOverlay.Spacing = 10, "10px", "?spacing=0", "0px"),
        new("media.html", 640, 480, "#panel", "border-top-left-radius", "8px", s => s.RelatedMediaOverlay.Radius = 20, "20px", "?radius=0", "0px"),
        new("media.html", 640, 480, "#art", "border-top-left-radius", "5px", s => s.RelatedMediaOverlay.ImageRadius = 30, "30px", "?imageRadius=0", "0px"),
    };

    private static IEnumerable<TestCaseData> Options() =>
        Probes.Select(p => new TestCaseData(p).SetArgDisplayNames(p.Page, p.Selector, p.Css));

    // The page, and what its sample shows in preview: a sample game "Sample Adventure", player and focus.
    private static readonly (string Page, string Selector, string Text)[] Samples =
    {
        ("focus.html", "#name", "Castle Crusher"),
        ("user.html", "#rank .value", "#1,234"),
        ("gameinfo.html", "#title .value", "Sample Adventure"),
        ("progress.html", "#title", "Sample Adventure"),
        ("recent.html", ".row .title", "Into the Woods"),
        ("achievements.html", "#grid .tile.earned", ""),
        ("media.html", "#panel.in", ""),
    };

    private static IEnumerable<TestCaseData> Pages() => Samples.Select(s => new TestCaseData(s.Page, s.Selector, s.Text).SetArgDisplayNames(s.Page));

    // The sample game, player and focus, as the tracker publishes them.
    private void PublishData()
    {
        Hub.PublishGame(SampleData.Game());
        Hub.PublishUser(SampleData.User());
        Hub.SetFocus(104);
    }

    private Task ExpectAsync(Probe p, string value) => Expect(Page.Locator(p.Selector).First).ToHaveCSSAsync(p.Css, value);

    [TestCaseSource(nameof(Options))]
    public async Task PushedSettings_ApplyLive_WithoutAReload(Probe p)
    {
        await Page.SetViewportSizeAsync(p.Width, p.Height);
        PublishData();
        await OpenAsync(p.Page);
        await ExpectAsync(p, p.Default);
        await Page.EvaluateAsync("() => window.stillTheSamePage = true");

        PushSettings(p.Push);

        await ExpectAsync(p, p.Pushed);
        Assert.That(await Page.EvaluateAsync<bool>("() => window.stillTheSamePage === true"), Is.True, "no reload");
        await ShotAsync();

        PushSettings(); // Reset, in the app
        await ExpectAsync(p, p.Default);
    }

    [TestCaseSource(nameof(Options))]
    public async Task AUrlParameter_BeatsThePushedSetting(Probe p)
    {
        await Page.SetViewportSizeAsync(p.Width, p.Height);
        PublishData();
        PushSettings(p.Push);

        await OpenAsync(p.Page + p.Query);
        await Page.WaitForFunctionAsync("() => Object.keys(pushed).length > 0"); // the replayed settings are in
        await ExpectAsync(p, p.FromQuery);

        // A live change (Reset, in the app): once the page has it, the URL still wins.
        await Page.EvaluateAsync("() => window.before = JSON.stringify(pushed)");
        PushSettings();
        await Page.WaitForFunctionAsync("() => JSON.stringify(pushed) !== window.before");
        await ExpectAsync(p, p.FromQuery);
        await ShotAsync();
    }

    [TestCaseSource(nameof(Options))]
    public async Task PushedSettings_AreReplayed_WhenThePageLoadsOrReloads(Probe p)
    {
        await Page.SetViewportSizeAsync(p.Width, p.Height);
        PublishData();
        PushSettings(p.Push);

        await OpenAsync(p.Page);
        await ExpectAsync(p, p.Pushed);

        await ReloadAsync();
        await ExpectAsync(p, p.Pushed);
    }

    [TestCaseSource(nameof(Pages))]
    public async Task Preview_ShowsSampleData_WithTheSettings_AndTheLivePageNever(string page, string selector, string text)
    {
        Probe probe = Probes.First(p => p.Page == page);
        await Page.SetViewportSizeAsync(probe.Width, probe.Height);
        IPage live = await NewPageAsync();
        await live.SetViewportSizeAsync(probe.Width, probe.Height);
        await OpenAsync(page + "?preview");
        await OpenAsync(page, live);

        // No game, player or focus yet: the preview has its sample, the live page nothing.
        await Expect(Page.Locator(selector).First).ToBeVisibleAsync();
        if (text != "") await Expect(Page.Locator(selector).First).ToHaveTextAsync(text);
        Assert.That(await TextAsync(Page), Does.Not.Match(Placeholder));
        await ShotAsync("preview");
        Assert.That(await IsClearAsync(live), Is.True, "the live page shows no sample");
        Assert.That(await TextAsync(live), Does.Not.Contain("Sample Adventure").And.Not.Contain("Castle Crusher").And.Not.Contain("Into the Woods"));

        // The app's settings apply to the preview, as the streamer changes them.
        PushSettings(probe.Push);
        await ExpectAsync(probe, probe.Pushed);

        // Real data goes to the live page only.
        PublishData();
        await Expect(live.Locator(selector).First).ToBeVisibleAsync();
        Assert.That(await TextAsync(live), Does.Not.Contain("Sample Adventure").And.Not.Contain("Castle Crusher").And.Not.Contain("Into the Woods"));
        if (text != "") await Expect(Page.Locator(selector).First).ToHaveTextAsync(text);
        await ShotAsync("live", live);
    }
}
