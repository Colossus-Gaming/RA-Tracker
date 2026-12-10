using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RATracker.Models;
using RATracker.Overlays;
using RATracker.WPF.Services;

namespace RATracker.Tests.OverlayTests;

/// <summary>
/// When the browser-source host writes the stream-label files: what the tracker publishes, written the
/// way the WPF app writes it, and nothing while the labels are off.
/// </summary>
[TestFixture, NonParallelizable]
public class HubStreamLabelTests
{
    private OverlayHub _hub = null!;

    [SetUp]
    public void SetUp()
    {
        SettingsService.Instance.Settings.EnableStreamLabels = false;
        StreamLabelService.Instance.IsEnabled = false;
        if (Directory.Exists(StreamLabelService.BasePath))
        {
            Directory.Delete(StreamLabelService.BasePath, recursive: true);
        }
        _hub = new OverlayHub();
    }

    [TearDown]
    public void TearDown()
    {
        SettingsService.Instance.Settings.EnableStreamLabels = false;
        StreamLabelService.Instance.IsEnabled = false;
    }

    private static string Label(string path) => File.ReadAllText(Path.Combine(StreamLabelService.BasePath, path));

    private static UserGameProgress SingleSetGame()
    {
        UserGameProgress game = SampleData.Game();
        game.Achievements.RemoveAll(a => a.SetType != AchievementSetType.Core);
        game.AchievementSets.RemoveAll(s => s.SetType != AchievementSetType.Core);
        return game;
    }

    [Test]
    public void LabelsOff_ByDefault_NothingIsWritten()
    {
        _hub.PublishUser(SampleData.User());
        _hub.PublishGame(SampleData.Game());
        _hub.PublishUnlock(SampleData.Game().Achievements[0]);

        Assert.That(Directory.Exists(StreamLabelService.BasePath), Is.False);
    }

    [Test]
    public void SwitchingLabelsOn_WritesWhatIsAlreadyKnown_AtOnce()
    {
        _hub.PublishUser(SampleData.User());
        _hub.PublishGame(SampleData.Game());

        _hub.EnableLabels(true);

        Assert.Multiple(() =>
        {
            Assert.That(Label("user-info/points.txt"), Is.EqualTo("12345"));
            Assert.That(Label("user-info/rank.txt"), Is.EqualTo("678"));
            Assert.That(Label("game-info/title.txt"), Is.EqualTo("Sample Quest"));
            Assert.That(Label("focus/title.txt"), Is.EqualTo("Castle Crasher"), "the first locked achievement");
            Assert.That(Label("last-five/last-1-title.txt"), Is.EqualTo("Secret Exit"), "the newest unlock");
        });
    }

    [Test]
    public void TheGame_WritesItsInfo_ItsProgress_AndTheLatestUnlocksNewestFirst()
    {
        _hub.EnableLabels(true);
        _hub.PublishGame(SingleSetGame());

        Assert.Multiple(() =>
        {
            Assert.That(Label("game-info/title.txt"), Is.EqualTo("Sample Quest"));
            Assert.That(Label("game-info/console.txt"), Is.EqualTo("SNES/Super Famicom"));
            Assert.That(Label("game-info/current-set.txt"), Is.Empty, "a game with one set names none");
            Assert.That(Label("game-info/achievements.txt"), Is.EqualTo("3 / 6"));
            Assert.That(Label("game-info/points.txt"), Is.EqualTo("25 / 125"));
            Assert.That(Label("game-info/completed.txt"), Is.EqualTo("50.00 %"));
            Assert.That(Enumerable.Range(1, 4).Select(i => Label($"last-five/last-{i}-title.txt")),
                Is.EqualTo(new[] { "Secret Exit", "Coin Collector", "First Steps", "" }));
            Assert.That(Label("focus/set-name.txt"), Is.Empty);
        });
    }

    [Test]
    public void AGameWithSeveralSets_NamesTheSet_AndCountsTheCoreSet()
    {
        _hub.EnableLabels(true);
        _hub.PublishGame(SampleData.Game());

        Assert.Multiple(() =>
        {
            Assert.That(Label("game-info/current-set.txt"), Is.EqualTo("Sample Quest"), "the core set, as the WPF app shows by default");
            Assert.That(Label("game-info/achievements.txt"), Is.EqualTo("3 / 6"), "the bonus set isn't counted in the core's progress");
            Assert.That(Label("focus/set-name.txt"), Is.EqualTo("Sample Quest"));
        });

        Assert.That(_hub.SetFocus(202), Is.True);
        Assert.That(Label("focus/title.txt"), Is.EqualTo("No Damage"));
        Assert.That(Label("focus/set-name.txt"), Is.EqualTo("Bonus"));
    }

    [Test]
    public void FocusChanges_AreWritten_AndAFinishedGameEmptiesTheFocus()
    {
        _hub.EnableLabels(true);
        UserGameProgress game = SingleSetGame();
        _hub.PublishGame(game);

        Assert.That(_hub.SetFocus(105), Is.True);
        Assert.That(Label("focus/title.txt"), Is.EqualTo("Star Road"));
        Assert.That(Label("focus/points.txt"), Is.EqualTo("25"));

        game.Achievements.ForEach(a => a.DateEarned ??= DateTime.UtcNow);
        _hub.PublishGame(game);

        Assert.That(_hub.Focus, Is.Null);
        Assert.That(Label("focus/title.txt"), Is.Empty);
        Assert.That(Label("focus/data.json"), Is.EqualTo("{}"));
    }

    [Test]
    public void AnUnlock_WritesTheAlertLabels_WithItsSet()
    {
        _hub.EnableLabels(true);
        UserGameProgress game = SampleData.Game();
        _hub.PublishGame(game);

        _hub.PublishUnlock(game.Achievements.Single(a => a.Id == 202));

        Assert.Multiple(() =>
        {
            Assert.That(Label("alerts/title.txt"), Is.EqualTo("No Damage"));
            Assert.That(Label("alerts/points.txt"), Is.EqualTo("25"));
            Assert.That(Label("alerts/set-name.txt"), Is.EqualTo("Bonus"));
        });
    }

    [Test]
    public void AMastery_WritesMastered_WithTheGamesPoints()
    {
        _hub.EnableLabels(true);
        UserGameProgress game = SingleSetGame();
        _hub.PublishGame(game);

        _hub.PublishMastery(RATracker.WPF.Services.AchievementTrackingService.CreateGameInfoFromProgress(game), 6, 125);

        Assert.That(Label("alerts/title.txt"), Is.EqualTo("Sample Quest"));
        Assert.That(Label("alerts/description.txt"), Is.EqualTo("MASTERED!"));
        Assert.That(Label("alerts/points.txt"), Is.EqualTo("125"));
    }

    [Test]
    public void TestAlerts_NeverTouchTheAlertLabels()
    {
        _hub.EnableLabels(true);
        UserGameProgress game = SingleSetGame();
        _hub.PublishGame(game);
        _hub.PublishUnlock(game.Achievements[0]);

        _hub.PublishTestUnlock();
        _hub.PublishTestMastery();

        Assert.That(Label("alerts/title.txt"), Is.EqualTo("First Steps"), "still the real unlock");
        Assert.That(Label("alerts/description.txt"), Is.EqualTo("Finish the first level"));
    }

    [Test]
    public void TestUnlock_PreviewsTheFocus_ThenTheNewestUnlock_ThenASample()
    {
        Assert.That(JsonSerializer.Serialize(_hub.PublishTestUnlock()), Does.Contain("\"title\":\"Test Achievement\""), "no game yet");

        UserGameProgress game = SingleSetGame();
        _hub.PublishGame(game);
        Assert.That(JsonSerializer.Serialize(_hub.PublishTestUnlock()), Does.Contain("\"title\":\"Castle Crasher\""), "the focus");

        game.Achievements.ForEach(a => a.DateEarned ??= new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Utc));
        game.Achievements.Single(a => a.Id == 106).DateEarned = new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc);
        _hub.PublishGame(game);
        Assert.That(JsonSerializer.Serialize(_hub.PublishTestUnlock()), Does.Contain("\"title\":\"The End\""), "nothing locked: the newest unlock");
    }

    [Test]
    public void AnotherGame_ClearsTheLastGamesLabels_BeforeWritingItsOwn()
    {
        _hub.EnableLabels(true);
        UserGameProgress first = SingleSetGame();
        _hub.PublishGame(first);
        _hub.PublishUnlock(first.Achievements[0]);

        UserGameProgress second = new() { GameId = 99, GameTitle = "Other Game", ConsoleName = "NES" };
        second.Achievements.Add(new Achievement { Id = 900, Title = "Only One", Points = 5, DisplayOrder = 1 });
        _hub.PublishGame(second);

        Assert.Multiple(() =>
        {
            Assert.That(Label("game-info/title.txt"), Is.EqualTo("Other Game"));
            Assert.That(Label("alerts/title.txt"), Is.Empty, "the last game's alert is gone");
            Assert.That(Label("last-five/last-1-title.txt"), Is.Empty, "nothing unlocked in this game yet");
            Assert.That(Label("focus/title.txt"), Is.EqualTo("Only One"));
        });
    }

    [Test]
    public void TheSameGameAgain_KeepsTheAlertLabel()
    {
        _hub.EnableLabels(true);
        UserGameProgress game = SingleSetGame();
        _hub.PublishGame(game);
        _hub.PublishUnlock(game.Achievements[0]);

        _hub.PublishGame(game); // the next poll

        Assert.That(Label("alerts/title.txt"), Is.EqualTo("First Steps"));
    }

    [Test]
    public void SwitchingLabelsOff_StopsWriting()
    {
        _hub.EnableLabels(true);
        _hub.PublishUser(SampleData.User());
        _hub.EnableLabels(false);

        _hub.PublishUser(new UserSummary { UserName = "SamplePlayer", TotalPoints = 99999 });

        Assert.That(Label("user-info/points.txt"), Is.EqualTo("12345"));
    }

    [Test]
    public async Task TheControlPageSwitch_IsSaved_AndANewStartRemembersIt()
    {
        await using (LiveHost host = await LiveHost.StartAsync())
        {
            using HttpClient http = new() { BaseAddress = host.Address };
            host.Hub.PublishUser(SampleData.User());

            Assert.That((await http.PostAsJsonAsync("labels", new { enabled = true })).StatusCode, Is.EqualTo(HttpStatusCode.OK));

            Assert.That(SettingsService.Instance.Settings.EnableStreamLabels, Is.True);
            Assert.That(Label("user-info/points.txt"), Is.EqualTo("12345"), "written as soon as they're switched on");
            using JsonDocument status = JsonDocument.Parse(await http.GetStringAsync("status"));
            Assert.That(status.RootElement.GetProperty("labels").GetProperty("enabled").GetBoolean(), Is.True);
            Assert.That(File.ReadAllText(Path.Combine(SettingsService.DataDirectory, "settings.json")), Does.Contain("\"EnableStreamLabels\": true").IgnoreCase);
        }

        StreamLabelService.Instance.IsEnabled = false;
        await using (LiveHost again = await LiveHost.StartAsync())
        {
            Assert.That(StreamLabelService.Instance.IsEnabled, Is.True, "the saved setting switches them on at start");
        }
    }

    [Test]
    public async Task TheSwitch_TakesOnlyJson_FromTheAppsOwnPages()
    {
        await using LiveHost host = await LiveHost.StartAsync();
        using HttpClient http = new() { BaseAddress = host.Address };

        HttpResponseMessage form = await http.PostAsync("labels", new FormUrlEncodedContent(new Dictionary<string, string> { ["enabled"] = "true" }));
        Assert.That(form.StatusCode, Is.EqualTo(HttpStatusCode.UnsupportedMediaType));

        using HttpRequestMessage foreign = new(HttpMethod.Post, "labels") { Content = JsonContent.Create(new { enabled = true }) };
        foreign.Headers.Add("Origin", "https://evil.example");
        Assert.That((await http.SendAsync(foreign)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        Assert.That(SettingsService.Instance.Settings.EnableStreamLabels, Is.False);
    }
}
