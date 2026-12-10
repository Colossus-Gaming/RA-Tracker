using System.Text.Json;
using System.Threading.Channels;
using RATracker.Models;
using RATracker.Overlays;
using RATracker.Tests.Support;
using RATracker.WPF.Models;
using RATracker.WPF.Services;

namespace RATracker.Tests.OverlayTests;

/// <summary>
/// The hub's "settings" event, which carries the app's overlay settings to the pages, and the hub's state when the
/// tracker and the app change it at once.
/// </summary>
[TestFixture, NonParallelizable]
public class HubSettingsTests
{
    private static AppSettings Saved => SettingsService.Instance.Settings;

    [TearDown]
    public void PutBackTheSavedSettings()
    {
        Saved.UserInfoOverlay = new();
        Saved.FocusOverlay = new();
        (Saved.RecentUnlocksAutoDetectTimezone, Saved.RecentUnlocksTimezoneId) = (true, "");
        SettingsService.Instance.SaveSettings();
    }

    [Test]
    public async Task TheStandaloneHost_PublishesTheSavedSettings_AtStart()
    {
        Saved.UserInfoOverlay.LabelSize = 30;
        Saved.UserInfoOverlay.Ratio = false;
        Saved.FocusOverlay.TitleSize = 40;
        SettingsService.Instance.SaveSettings();

        await using LiveHost host = await LiveHost.StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);

        JsonElement settings = await events.Next("settings");
        Assert.Multiple(() =>
        {
            Assert.That(settings.GetProperty("user").GetProperty("labelSize").GetDouble(), Is.EqualTo(30));
            Assert.That(settings.GetProperty("user").GetProperty("ratio").GetBoolean(), Is.False);
            Assert.That(settings.GetProperty("focus").GetProperty("titleSize").GetDouble(), Is.EqualTo(40));
            Assert.That(settings.GetProperty("achievements").GetProperty("set").ValueKind, Is.EqualTo(JsonValueKind.Null), "the core set");
            Assert.That(settings.GetProperty("recent").GetProperty("timeZone").ValueKind, Is.EqualTo(JsonValueKind.Null), "automatic");
        });
    }

    [Test]
    public void TheSettings_AreReplayed_ToAPageThatConnectsLater_WithEveryPagesPart()
    {
        OverlayHub hub = new();
        AppSettings settings = new();
        settings.GameInfoOverlay.Genre = false;
        settings.AchievementListOverlay.Size = 48;
        hub.PublishSettings(settings, "Bonus");

        JsonElement replayed = Replayed(hub, "settings");

        Assert.That(replayed.EnumerateObject().Select(p => p.Name),
            Is.EqualTo(new[] { "focus", "user", "gameinfo", "progress", "recent", "achievements", "media", "alerts" }));
        Assert.That(replayed.GetProperty("gameinfo").GetProperty("genre").GetBoolean(), Is.False);
        Assert.That(replayed.GetProperty("achievements").GetProperty("size").GetDouble(), Is.EqualTo(48));
        Assert.That(replayed.GetProperty("achievements").GetProperty("set").GetString(), Is.EqualTo("Bonus"), "the app's set picker");
        Assert.That(replayed.GetProperty("focus").EnumerateObject().Select(p => p.Name), Is.EquivalentTo(new[]
        {
            "badge", "title", "line", "points", "description", "titleSize", "pointsSize", "descriptionSize",
            "badgeSize", "badgeRadius", "radius", "margin", "spacing", "lineHeight", "lineMargin",
        }), "the page's own names for its options");
    }

    [Test]
    public void TheAlertsPart_HasThePagesOwnNames_AndAVideoUrlInsteadOfAPath()
    {
        OverlayHub hub = new();
        AppSettings settings = new();
        settings.AlertsOverlay.Badge = "Top";
        settings.AlertsOverlay.Unlocks = false;
        settings.AlertsOverlay.MasteryVideo.Path = "/nowhere/mastered.webm";
        settings.AlertsOverlay.MasteryVideo.Enabled = true;
        hub.PublishSettings(settings);

        JsonElement alerts = Replayed(hub, "settings").GetProperty("alerts");

        Assert.That(alerts.EnumerateObject().Select(p => p.Name), Is.EquivalentTo(new[]
        {
            "unlocks", "masteries", "left", "top", "width", "height", "padding", "radius", "badge", "badgeSize", "badgeRadius", "spacing",
            "achievementVideo", "masteryVideo",
        }));
        Assert.That((alerts.GetProperty("badge").GetString(), alerts.GetProperty("unlocks").GetBoolean()), Is.EqualTo(("Top", false)));
        JsonElement video = alerts.GetProperty("masteryVideo");
        Assert.That(video.EnumerateObject().Select(p => p.Name), Is.EquivalentTo(new[]
        {
            "enabled", "x", "y", "scale", "inTime", "outTime", "inSpeed", "outSpeed", "inDirection", "outDirection", "volume", "src",
        }), "no path");
        Assert.That(video.GetProperty("src").ValueKind, Is.EqualTo(JsonValueKind.Null), "the file doesn't exist");
    }

    // A Windows id is saved on Windows; the browser's Intl wants an IANA one. macOS and Linux save IANA ids.
    [TestCase("Tokyo Standard Time", "Asia/Tokyo")]
    [TestCase("Hawaiian Standard Time", "Pacific/Honolulu")]
    [TestCase("Asia/Tokyo", "Asia/Tokyo")]
    [TestCase("", null)]
    public void AChosenTimeZone_ReachesThePageAsAnIanaZone(string saved, string? sent)
    {
        OverlayHub hub = new();
        AppSettings settings = new() { RecentUnlocksAutoDetectTimezone = false, RecentUnlocksTimezoneId = saved };
        hub.PublishSettings(settings);

        JsonElement recent = Replayed(hub, "settings").GetProperty("recent");

        Assert.That(recent.GetProperty("timeZone").ValueKind == JsonValueKind.Null ? null : recent.GetProperty("timeZone").GetString(), Is.EqualTo(sent));
        Assert.That(recent.GetProperty("badgeSize").GetDouble(), Is.EqualTo(64));
    }

    [Test]
    public void AutomaticTimeZone_SendsNone_WhateverZoneIsSaved()
    {
        OverlayHub hub = new();
        hub.PublishSettings(new AppSettings { RecentUnlocksAutoDetectTimezone = true, RecentUnlocksTimezoneId = "Tokyo Standard Time" });

        JsonElement recent = Replayed(hub, "settings").GetProperty("recent");

        Assert.That(recent.GetProperty("timeZone").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    /// <summary>
    /// The tracker publishes the game while the app (or the control page) sets the focus. Each round runs one of each
    /// at the same moment: the focus must still be a locked achievement of the game, and what a page gets replayed
    /// must be that focus.
    /// </summary>
    [Test]
    public async Task AGameAndAFocusAtOnce_LeaveTheFocusOnALockedAchievementOfTheGame()
    {
        // One game, in two states: either achievement 1 or achievement 2 still locked.
        UserGameProgress oneLocked = TwoAchievements(lockedId: 1), twoLocked = TwoAchievements(lockedId: 2);
        OverlayHub hub = new();
        hub.PublishGame(oneLocked);
        using Barrier start = new(2);
        const int rounds = 5000;

        for (int round = 0; round < rounds; round++)
        {
            // Switch the game, and focus the achievement that was locked before the switch, as a click on a list
            // drawn from the old game would.
            (UserGameProgress before, UserGameProgress after) = round % 2 == 0 ? (oneLocked, twoLocked) : (twoLocked, oneLocked);
            int clicked = before.Achievements.Single(a => a.DateEarned == null).Id;
            Task tracker = Task.Run(() => { start.SignalAndWait(); hub.PublishGame(after); });
            Task app = Task.Run(() => { start.SignalAndWait(); hub.SetFocus(clicked); });
            await Task.WhenAll(tracker, app);

            Achievement? focus = hub.Focus;
            int? replayed = Replayed(hub, "focus") is { ValueKind: JsonValueKind.Object } card ? card.GetProperty("id").GetInt32() : null;
            if (focus == null || hub.Game!.Achievements.Single(a => a.Id == focus.Id).DateEarned != null || replayed != focus.Id)
            {
                Assert.Fail($"Round {round}: focus {focus?.Id} (replayed {replayed}) in a game where only {after.Achievements.Single(a => a.DateEarned == null).Id} is locked");
            }
        }
    }

    /// <summary>
    /// The app's list and the browser control page set the focus at the same moment: the focus and what a page that
    /// connects gets replayed must be the same achievement.
    /// </summary>
    [Test]
    public async Task TwoFocusChangesAtOnce_LeaveTheFocusAndItsReplayAlike()
    {
        OverlayHub hub = new();
        hub.PublishGame(TwoAchievements(lockedId: 0)); // both locked
        using Barrier start = new(2);

        for (int round = 0; round < 5000; round++)
        {
            Task app = Task.Run(() => { start.SignalAndWait(); hub.SetFocus(1); });
            Task controlPage = Task.Run(() => { start.SignalAndWait(); hub.SetFocus(2); });
            await Task.WhenAll(app, controlPage);

            int replayed = Replayed(hub, "focus").GetProperty("id").GetInt32();
            if (replayed != hub.Focus!.Id)
            {
                Assert.Fail($"Round {round}: the focus is {hub.Focus.Id}, but a page gets {replayed}");
            }
        }
    }

    // lockedId 0: both locked.
    private static UserGameProgress TwoAchievements(int lockedId)
    {
        UserGameProgress game = new() { GameId = 1, GameTitle = "Two" };
        foreach (int id in new[] { 1, 2 })
        {
            game.Achievements.Add(new Achievement { Id = id, Title = "A" + id, Points = 5, DateEarned = lockedId == 0 || id == lockedId ? null : DateTime.UtcNow });
        }
        return game;
    }

    // What a page that connects now gets of this type: the hub's replay. It disconnects again at once.
    private static JsonElement Replayed(OverlayHub hub, string type)
    {
        using CancellationTokenSource disconnect = new();
        try
        {
            ChannelReader<string> events = hub.Subscribe(disconnect.Token);
            while (events.TryRead(out string? message))
            {
                if (message.StartsWith($"event: {type}\n", StringComparison.Ordinal))
                {
                    return JsonDocument.Parse(message[(message.IndexOf("data: ", StringComparison.Ordinal) + "data: ".Length)..]).RootElement.Clone();
                }
            }
            throw new InvalidOperationException($"No {type} replayed");
        }
        finally
        {
            disconnect.Cancel();
        }
    }
}
