using System.Text.Json;
using System.Text.Json.Nodes;
using RATracker.WPF.Models;
using RATracker.WPF.Services;

namespace RATracker.Tests.ServiceTests;

/// <summary>
/// The overlay pages' settings in settings.json: each page's own section, the focus page in the Focus* keys the WPF
/// app reads, and a settings.json from before the sections existed.
/// </summary>
[TestFixture]
public class OverlaySettingsTests
{
    private string _folder = null!;

    private string SettingsJson => Path.Combine(_folder, "settings.json");

    [SetUp]
    public void SetUp() => _folder = Directory.CreateDirectory(Path.Combine(TestEnvironment.DataDirectory, "settings-" + Guid.NewGuid().ToString("N")[..8])).FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, recursive: true);

    [Test]
    public void EveryPagesSettings_RoundTripThroughSettingsJson()
    {
        SettingsService saving = new(_folder);
        AppSettings settings = saving.Settings;
        settings.FocusOverlay.TitleSize = 30;
        settings.FocusOverlay.Line = false;
        settings.FocusOverlay.BadgeRadius = 50;
        settings.UserInfoOverlay.Ratio = false;
        settings.UserInfoOverlay.ValueSize = 40;
        settings.GameInfoOverlay.Genre = false;
        settings.GameInfoOverlay.BadgeSize = 192;
        settings.GameProgressOverlay.TruePoints = false;
        settings.GameProgressOverlay.LabelSize = 10;
        settings.RecentUnlocksOverlay.DateSize = 24;
        settings.RecentUnlocksAutoDetectTimezone = false;
        settings.RecentUnlocksTimezoneId = "Tokyo Standard Time";
        settings.AchievementListOverlay.UnlockedFirst = false;
        settings.AchievementListOverlay.Spacing = 0;
        settings.RelatedMediaOverlay.ImageRadius = 30;
        saving.SaveSettings();

        AppSettings loaded = new SettingsService(_folder).Settings;

        Assert.That(JsonSerializer.Serialize(loaded), Is.EqualTo(JsonSerializer.Serialize(settings)), "everything, read back");
        Assert.That((loaded.FocusOverlay.TitleSize, loaded.FocusOverlay.Line, loaded.FocusOverlay.BadgeRadius), Is.EqualTo((30.0, false, 50.0)));

        // The file: a section per page, and the focus page where the WPF app keeps it.
        JsonObject file = JsonNode.Parse(File.ReadAllText(SettingsJson))!.AsObject();
        Assert.Multiple(() =>
        {
            Assert.That((double)file["focusTitleFontSize"]!, Is.EqualTo(30));
            Assert.That((bool)file["focusShowLine"]!, Is.False);
            Assert.That(file.ContainsKey("focusOverlay"), Is.False, "the focus page has no section of its own");
            Assert.That((bool)file["userInfoOverlay"]!["ratio"]!, Is.False);
            Assert.That((double)file["gameInfoOverlay"]!["badgeSize"]!, Is.EqualTo(192));
            Assert.That((bool)file["gameProgressOverlay"]!["truePoints"]!, Is.False);
            Assert.That((double)file["recentUnlocksOverlay"]!["dateSize"]!, Is.EqualTo(24));
            Assert.That((string)file["recentUnlocksTimezoneId"]!, Is.EqualTo("Tokyo Standard Time"));
            Assert.That((bool)file["achievementListOverlay"]!["unlockedFirst"]!, Is.False);
            Assert.That((double)file["relatedMediaOverlay"]!["imageRadius"]!, Is.EqualTo(30));
        });
    }

    [Test]
    public void AnOldSettingsJson_WithoutThePageSections_LoadsWithTheDefaults()
    {
        // As a release before the overlay settings saved it: the focus layout and time zone, nothing else.
        File.WriteAllText(SettingsJson, """
            {
              "username": "Someone",
              "enableStreamLabels": true,
              "focusTitleFontSize": 30,
              "focusShowDescription": false,
              "focusWindowWidth": 700,
              "recentUnlocksAutoDetectTimezone": false,
              "recentUnlocksTimezoneId": "Tokyo Standard Time",
              "version": 1
            }
            """);

        AppSettings loaded = new SettingsService(_folder).Settings;

        Assert.Multiple(() =>
        {
            Assert.That((loaded.Username, loaded.EnableStreamLabels), Is.EqualTo(("Someone", true)));
            Assert.That((loaded.FocusOverlay.TitleSize, loaded.FocusOverlay.Description), Is.EqualTo((30.0, false)), "the focus keys it had");
            Assert.That((loaded.RecentUnlocksAutoDetectTimezone, loaded.RecentUnlocksTimezoneId), Is.EqualTo((false, "Tokyo Standard Time")));
            AssertDefaults(loaded.FocusOverlay, new FocusOverlaySettings { TitleSize = 30, Description = false });
            AssertDefaults(loaded.UserInfoOverlay, new UserInfoOverlaySettings());
            AssertDefaults(loaded.GameInfoOverlay, new GameInfoOverlaySettings());
            AssertDefaults(loaded.GameProgressOverlay, new GameProgressOverlaySettings());
            AssertDefaults(loaded.RecentUnlocksOverlay, new RecentUnlocksOverlaySettings());
            AssertDefaults(loaded.AchievementListOverlay, new AchievementListOverlaySettings());
            AssertDefaults(loaded.RelatedMediaOverlay, new RelatedMediaOverlaySettings());
        });
    }

    [Test]
    public void TheDefaults_AreTheWpfApps()
    {
        AppSettings defaults = new();
        Assert.Multiple(() =>
        {
            Assert.That(new[] { defaults.FocusBadgeSize, defaults.FocusBadgeCornerRadius, defaults.FocusContainerCornerRadius, defaults.FocusContainerMargin,
                defaults.FocusContentSpacing, defaults.FocusTitleFontSize, defaults.FocusPointsFontSize, defaults.FocusDescriptionFontSize,
                defaults.FocusLineHeight, defaults.FocusLineMargin }, Is.EqualTo(new double[] { 140, 5, 8, 5, 15, 26, 36, 16, 4, 8 }));
            Assert.That(defaults.FocusShowBadge && defaults.FocusShowTitle && defaults.FocusShowLine && defaults.FocusShowPoints && defaults.FocusShowDescription);
            Assert.That((defaults.UserInfoOverlay.LabelSize, defaults.UserInfoOverlay.ValueSize), Is.EqualTo((18.0, 24.0)));
            Assert.That((defaults.GameInfoOverlay.BadgeSize, defaults.GameInfoOverlay.LabelSize, defaults.GameInfoOverlay.ValueSize, defaults.GameInfoOverlay.TitleSize),
                Is.EqualTo((96.0, 16.0, 18.0, 22.0)));
            Assert.That((defaults.GameProgressOverlay.LabelSize, defaults.GameProgressOverlay.ValueSize), Is.EqualTo((18.0, 24.0)));
            RecentUnlocksOverlaySettings recent = defaults.RecentUnlocksOverlay;
            Assert.That((recent.BadgeSize, recent.Spacing, recent.TitleSize, recent.DateSize, recent.PointsSize), Is.EqualTo((64.0, 10.0, 16.0, 12.0, 18.0)));
            Assert.That((defaults.RecentUnlocksAutoDetectTimezone, defaults.RecentUnlocksTimezoneId), Is.EqualTo((true, "")));
            Assert.That((defaults.AchievementListOverlay.Size, defaults.AchievementListOverlay.Spacing, defaults.AchievementListOverlay.UnlockedFirst),
                Is.EqualTo((64.0, 4.0, true)));
            Assert.That((defaults.RelatedMediaOverlay.Radius, defaults.RelatedMediaOverlay.ImageRadius), Is.EqualTo((8.0, 5.0)));
            Assert.That((defaults.AlertAchievementLeft, defaults.AlertAchievementTop, defaults.AlertNotificationWidth, defaults.AlertNotificationHeight,
                defaults.AlertContainerPadding, defaults.AlertContainerCornerRadius, defaults.AlertBadgeSize, defaults.AlertBadgeCornerRadius,
                defaults.AlertContentSpacing, defaults.AlertBadgePlacement), Is.EqualTo((20.0, 20.0, 500.0, 0.0, 15.0, 10.0, 96.0, 5.0, 15.0, "Left")));
            Assert.That((defaults.EnableAchievementAlerts, defaults.EnableMasteryAlerts), Is.EqualTo((true, true)));
            foreach (AlertVideoSettings video in new[] { defaults.AlertsOverlay.AchievementVideo, defaults.AlertsOverlay.MasteryVideo })
            {
                Assert.That((video.Enabled, video.Path, video.X, video.Y, video.Scale, video.InTime, video.OutTime, video.InSpeed, video.OutSpeed),
                    Is.EqualTo((false, "", 0.0, 0.0, 1.0, 0, 5200, 0, 700)));
                Assert.That((video.InDirection, video.OutDirection, video.Volume), Is.EqualTo(("Static", "Up", 0)), "muted, as in the WPF app");
            }
        });
    }

    // Every alert key the WPF app saves, none at its default, as a WPF user's settings.json has them.
    private const string WpfAlertKeys = """
        {
          "alertsWindowWidth": 900,
          "alertsWindowHeight": 400,
          "alertAchievementLeft": -12.5,
          "alertAchievementTop": 140,
          "alertNotificationWidth": 0,
          "alertNotificationHeight": 220,
          "alertContainerPadding": 8,
          "alertContainerCornerRadius": 0,
          "alertBadgePlacement": "Top",
          "alertBadgeSize": 128,
          "alertBadgeCornerRadius": 64,
          "alertContentSpacing": 4,
          "customAchievementEnabled": true,
          "customAchievementVideoPath": "C:\\Videos\\unlock.webm",
          "customAchievementX": -300,
          "customAchievementY": -150.5,
          "customAchievementScale": 1.75,
          "customAchievementInTime": 1200,
          "customAchievementOutTime": 4800,
          "customAchievementInSpeed": 250,
          "customAchievementOutSpeed": 900,
          "customMasteryEnabled": true,
          "customMasteryVideoPath": "/home/someone/mastered.webm",
          "customMasteryX": 10,
          "customMasteryY": 20,
          "customMasteryScale": 0.5,
          "customMasteryInTime": 100,
          "customMasteryOutTime": 9000,
          "customMasteryInSpeed": 0,
          "customMasteryOutSpeed": 1500,
          "customAchievementInDirection": "STATIC",
          "customAchievementOutDirection": "Down",
          "customMasteryInDirection": "Left",
          "customMasteryOutDirection": "RIGHT",
          "version": 1
        }
        """;

    [Test]
    public void AWpfSettingsJson_WithEveryAlertKey_LoadsUnchanged_AndSavesTheSameKeys()
    {
        File.WriteAllText(SettingsJson, WpfAlertKeys);

        SettingsService service = new(_folder);
        AlertsOverlaySettings alerts = service.Settings.AlertsOverlay;
        AlertVideoSettings unlock = alerts.AchievementVideo, mastery = alerts.MasteryVideo;
        Assert.Multiple(() =>
        {
            Assert.That((alerts.Left, alerts.Top, alerts.Width, alerts.Height), Is.EqualTo((-12.5, 140.0, 0.0, 220.0)));
            Assert.That((alerts.Padding, alerts.Radius, alerts.Badge, alerts.BadgeSize, alerts.BadgeRadius, alerts.Spacing),
                Is.EqualTo((8.0, 0.0, "Top", 128.0, 64.0, 4.0)));
            Assert.That((alerts.Unlocks, alerts.Masteries), Is.EqualTo((true, true)), "the WPF app saved no switches: on");
            Assert.That((unlock.Enabled, unlock.Path, unlock.X, unlock.Y, unlock.Scale), Is.EqualTo((true, @"C:\Videos\unlock.webm", -300.0, -150.5, 1.75)));
            Assert.That((unlock.InTime, unlock.OutTime, unlock.InSpeed, unlock.OutSpeed, unlock.InDirection, unlock.OutDirection),
                Is.EqualTo((1200, 4800, 250, 900, "STATIC", "Down")), "an old upper-case direction is kept as it is");
            Assert.That((mastery.Enabled, mastery.Path, mastery.X, mastery.Y, mastery.Scale), Is.EqualTo((true, "/home/someone/mastered.webm", 10.0, 20.0, 0.5)));
            Assert.That((mastery.InTime, mastery.OutTime, mastery.InSpeed, mastery.OutSpeed, mastery.InDirection, mastery.OutDirection),
                Is.EqualTo((100, 9000, 0, 1500, "Left", "RIGHT")));
            Assert.That((service.Settings.AlertsWindowWidth, service.Settings.AlertsWindowHeight), Is.EqualTo((900.0, 400.0)), "the WPF window keeps its size");
        });

        service.SaveSettings();

        JsonObject before = JsonNode.Parse(WpfAlertKeys)!.AsObject();
        JsonObject after = JsonNode.Parse(File.ReadAllText(SettingsJson))!.AsObject();
        foreach ((string key, JsonNode? value) in before)
        {
            Assert.That(after[key]?.ToJsonString(), Is.EqualTo(value?.ToJsonString()), key);
        }
        Assert.That(after.ContainsKey("alertsOverlay"), Is.False, "the alerts page has no section of its own");
        Assert.That(((bool)after["enableAchievementAlerts"]!, (bool)after["enableMasteryAlerts"]!), Is.EqualTo((true, true)), "the new switches");
        Assert.That(((int)after["customAchievementVolume"]!, (int)after["customMasteryVolume"]!), Is.EqualTo((0, 0)), "the new volumes: muted");
        Assert.That(JsonSerializer.Serialize(new SettingsService(_folder).Settings), Is.EqualTo(JsonSerializer.Serialize(service.Settings)), "read back alike");
    }

    [Test]
    public void TheAlertSwitches_AreSaved()
    {
        SettingsService saving = new(_folder);
        (saving.Settings.AlertsOverlay.Unlocks, saving.Settings.AlertsOverlay.Masteries) = (false, true);
        saving.SaveSettings();

        AlertsOverlaySettings loaded = new SettingsService(_folder).Settings.AlertsOverlay;

        Assert.That((loaded.Unlocks, loaded.Masteries), Is.EqualTo((false, true)));
    }

    private static void AssertDefaults<T>(T actual, T expected) =>
        Assert.That(JsonSerializer.Serialize(actual), Is.EqualTo(JsonSerializer.Serialize(expected)), typeof(T).Name);
}
