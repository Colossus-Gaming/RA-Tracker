using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RATracker.Tests.Support;
using RATracker.WPF.Models;
using RATracker.WPF.Services;

namespace RATracker.Tests.OverlayTests;

/// <summary>
/// The whole app on a real port, tracking the fake RetroAchievements over real HTTP, read as an overlay
/// page reads it: /events. The fake changes under it (unlocks, another game, a refused key).
/// </summary>
[TestFixture, NonParallelizable]
public partial class TrackingEndToEndTests
{
    private const string Media = FakeRa.Media;
    private FakeRa _ra = null!;
    private (string Username, string Key, string Refocus, bool Labels) _saved;

    private static AppSettings Settings => SettingsService.Instance.Settings;

    [SetUp]
    public void SetUp()
    {
        _ra = new FakeRa();
        Environment.SetEnvironmentVariable("RATRACKER_RA_SERVER", _ra.Url);
        Environment.SetEnvironmentVariable("RATRACKER_POLL_SECONDS", "1");
        _saved = (Settings.Username, Settings.EncryptedApiKey, Settings.RefocusBehavior, Settings.EnableStreamLabels);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (string variable in new[] { "RATRACKER_RA_SERVER", "RATRACKER_POLL_SECONDS", "RA_USERNAME", "RA_API_KEY" })
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
        (Settings.Username, Settings.EncryptedApiKey, Settings.RefocusBehavior, Settings.EnableStreamLabels) = _saved;
        SettingsService.Instance.SaveSettings();
        StreamLabelService.Instance.IsEnabled = false;
        try
        {
            Assert.That(_ra?.Unrecognised, Is.Empty, "requests the fake RetroAchievements doesn't know");
        }
        finally
        {
            _ra?.Dispose();
        }
    }

    // The app, with the fake's account in the environment (which wins over saved settings).
    private static Task<LiveHost> StartAsync()
    {
        Environment.SetEnvironmentVariable("RA_USERNAME", FakeRa.UserName);
        Environment.SetEnvironmentVariable("RA_API_KEY", FakeRa.ApiKey);
        return LiveHost.StartAsync();
    }

    [Test]
    public async Task FirstPoll_PublishesTheUser_TheGameInDisplayOrder_AndFocusesTheFirstLockedOne()
    {
        FakeGame smw = _ra.AddGame(228, "Super Mario World", 4, ("bonus", "Bonus Stars", 3));
        // RA's display order is not id order: achievements added later get slotted in.
        Order(smw.Core, 3, 1, 4, 2);
        Order(smw.Subsets[0], 2, 3, 1);
        List<FakeAchievement> core = smw.Core.Achievements.OrderBy(a => a.DisplayOrder).ToList();
        List<FakeAchievement> bonus = smw.Subsets[0].Achievements.OrderBy(a => a.DisplayOrder).ToList();
        DateTime earlier = FakeRa.Truncate(DateTime.UtcNow.AddDays(-2));
        _ra.Unlock(core[0], atUtc: earlier);
        _ra.Unlock(bonus[1], atUtc: earlier.AddHours(1));

        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);

        JsonElement user = await events.Next("user");
        Assert.Multiple(() =>
        {
            Assert.That(Str(user, "name"), Is.EqualTo(FakeRa.UserName));
            Assert.That(Int(user, "points"), Is.EqualTo(_ra.Points));
            Assert.That(Int(user, "truePoints"), Is.EqualTo(_ra.TruePoints));
            Assert.That(Int(user, "rank"), Is.EqualTo(_ra.Rank));
            Assert.That(Str(user, "motto"), Is.EqualTo(_ra.Motto));
            Assert.That(Str(user, "picture"), Is.EqualTo(Media + "/UserPic/" + FakeRa.UserName + ".png"));
        });

        JsonElement game = await events.Next("game");
        JsonElement[] cards = Cards(game).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(Int(game, "id"), Is.EqualTo(228));
            Assert.That(Str(game, "title"), Is.EqualTo("Super Mario World"));
            Assert.That(Str(game, "console"), Is.EqualTo(smw.ConsoleName));
            Assert.That(Str(game, "icon"), Is.EqualTo(Media + smw.ImageIcon));
            Assert.That(Str(game.GetProperty("images"), "title"), Is.EqualTo(Media + smw.ImageTitle));
            Assert.That(Str(game.GetProperty("images"), "ingame"), Is.EqualTo(Media + smw.ImageIngame));
            Assert.That(Str(game.GetProperty("images"), "boxArt"), Is.EqualTo(Media + smw.ImageBoxArt));
            Assert.That(Str(game, "developer"), Is.EqualTo(smw.Developer));
            Assert.That((Int(game, "earned"), Int(game, "total")), Is.EqualTo((1, 4)), "the game's progress is its core set's");
            Assert.That(game.GetProperty("percent").GetDouble(), Is.EqualTo(25));
            Assert.That(Int(game, "totalPoints"), Is.EqualTo(core.Sum(a => a.Points)));
            Assert.That(Int(game, "earnedPoints"), Is.EqualTo(core[0].Points));

            Assert.That(cards.Select(Id), Is.EqualTo(core.Concat(bonus).Select(a => a.Id)), "core then bonus, each in display order");
            Assert.That(cards.Select(c => Str(c, "set")), Is.EqualTo(new string?[] { null, null, null, null, "Bonus Stars", "Bonus Stars", "Bonus Stars" }));
            Assert.That(cards.Select(c => Str(c, "setType")), Is.EqualTo(new[] { "Core", "Core", "Core", "Core", "Bonus", "Bonus", "Bonus" }));
            Assert.That(cards.Where(c => Str(c, "earnedAt") != null).Select(Id), Is.EqualTo(new[] { core[0].Id, bonus[1].Id }));
            Assert.That(EarnedAt(cards[0]), Is.EqualTo(earlier));
            Assert.That(EarnedAt(cards[5]), Is.EqualTo(earlier.AddHours(1)));
            Assert.That(Str(cards[1], "title"), Is.EqualTo(core[1].Title));
            Assert.That(Str(cards[1], "description"), Is.EqualTo(core[1].Description));
            Assert.That(Int(cards[1], "points"), Is.EqualTo(core[1].Points));
            Assert.That(Int(cards[1], "trueRatio"), Is.EqualTo(core[1].TrueRatio));
            Assert.That(Str(cards[1], "badge"), Is.EqualTo($"{Media}/Badge/{core[1].Id:D5}.png"));
            Assert.That(Str(cards[4], "badge"), Is.EqualTo($"{Media}/Badge/{bonus[0].Id:D5}.png"));

            JsonElement[] sets = game.GetProperty("sets").EnumerateArray().ToArray();
            Assert.That(sets.Select(s => (Str(s, "name"), Str(s, "type"), Int(s, "earned"), Int(s, "total"))),
                Is.EqualTo(new[] { ("Core", "Core", 1, 4), ("Bonus Stars", "Bonus", 1, 3) }));
        });

        Assert.That(FocusId(await events.Next("focus")), Is.EqualTo(core[1].Id), "the first locked achievement");
    }

    [Test]
    public async Task AnUnlock_SendsItsCard_ThenTheNewScore_AndTheGameShowsItEarned()
    {
        FakeGame game = _ra.AddGame(1, "Core Game", 3);
        FakeAchievement target = game.Core.Achievements[1];
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        await events.Next("game");

        DateTime at = FakeRa.Truncate(DateTime.UtcNow.AddSeconds(-5));
        _ra.Change(() =>
        {
            _ra.Unlock(target, atUtc: at);
            _ra.Points += target.Points;
            _ra.Rank = 41;
        });

        JsonElement unlock = await events.Next("unlock");
        Assert.Multiple(() =>
        {
            Assert.That(Id(unlock), Is.EqualTo(target.Id));
            Assert.That(Str(unlock, "title"), Is.EqualTo(target.Title));
            Assert.That(Str(unlock, "description"), Is.EqualTo(target.Description));
            Assert.That(Int(unlock, "points"), Is.EqualTo(target.Points));
            Assert.That(Str(unlock, "badge"), Is.EqualTo($"{Media}/Badge/{target.Id:D5}.png"));
            Assert.That(Str(unlock, "set"), Is.Null);
            Assert.That(EarnedAt(unlock), Is.EqualTo(at), "RA's unlock time");
        });

        JsonElement user = await events.Next("user", u => Int(u, "rank") == 41, "the new rank");
        Assert.That(Int(user, "points"), Is.EqualTo(1000 + target.Points));

        JsonElement shown = await events.Next("game", g => Earned(g, target.Id), "it earned");
        Assert.That((Int(shown, "earned"), Int(shown, "earnedPoints")), Is.EqualTo((1, target.Points)));
        Assert.That(events.History.Count(e => e.Type == "unlock"), Is.EqualTo(1), "one alert");
    }

    [Test]
    public async Task SeveralUnlocksInOnePoll_SendOneUnlockEventEach_OldestFirst()
    {
        FakeGame game = _ra.AddGame(1, "Core Game", 5);
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        await events.Next("game");

        FakeAchievement a = game.Core.Achievements[3], b = game.Core.Achievements[0], c = game.Core.Achievements[2];
        DateTime now = FakeRa.Truncate(DateTime.UtcNow);
        _ra.Change(() =>
        {
            _ra.Unlock(a, atUtc: now.AddSeconds(-5));
            _ra.Unlock(b, atUtc: now.AddSeconds(-15));
            _ra.Unlock(c, atUtc: now.AddSeconds(-10));
        });

        await events.Next("game", g => new[] { a, b, c }.All(x => Earned(g, x.Id)), "all three earned");
        Assert.That(events.History.Where(e => e.Type == "unlock").Select(e => Id(e.Data)), Is.EqualTo(new[] { b.Id, c.Id, a.Id }));
    }

    // Five achievements in display order, the first earned before; the focus is put on the third, which
    // is then unlocked.
    [TestCase(null, 3, TestName = "Unlock_MovesTheFocus_ToTheNextLockedOne_ByDefault")]
    [TestCase("GO_TO_NEXT", 3, TestName = "Unlock_MovesTheFocus_ToTheNextLockedOne")]
    [TestCase("GO_TO_PREVIOUS", 1, TestName = "Unlock_MovesTheFocus_ToThePreviousLockedOne")]
    [TestCase("GO_TO_FIRST", 1, TestName = "Unlock_MovesTheFocus_ToTheFirstLockedOne")]
    [TestCase("GO_TO_LAST", 4, TestName = "Unlock_MovesTheFocus_ToTheLastLockedOne")]
    public async Task Unlock_MovesTheFocus_AsTheRefocusSettingSays(string? behavior, int expected)
    {
        List<FakeAchievement> list = _ra.AddGame(1, "Core Game", 5).Core.Achievements;
        _ra.Unlock(list[0], atUtc: DateTime.UtcNow.AddDays(-1));
        if (behavior != null)
        {
            Settings.RefocusBehavior = behavior;
        }
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };
        Assert.That(FocusId(await events.Next("focus")), Is.EqualTo(list[1].Id), "first the first locked one");
        Assert.That((await http.PostAsync("focus/" + list[2].Id, null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await events.Next("focus", f => FocusId(f) == list[2].Id, "the picked one");

        _ra.Unlock(list[2]);

        Assert.That(FocusId(await events.Next("focus")), Is.EqualTo(list[expected].Id), "the focus moves straight there");
        await events.Next("game", g => Earned(g, list[2].Id), "the unlock");
        Assert.That(host.Hub.Focus?.Id, Is.EqualTo(list[expected].Id), "and stays");
    }

    [Test]
    public async Task UnlockingTheLastAchievement_SendsMastery_AndClearsTheFocus()
    {
        FakeGame game = _ra.AddGame(1, "Core Game", 2);
        FakeAchievement last = game.Core.Achievements[1];
        _ra.Unlock(game.Core.Achievements[0], atUtc: DateTime.UtcNow.AddDays(-1));
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        Assert.That(FocusId(await events.Next("focus")), Is.EqualTo(last.Id));

        _ra.Unlock(last);

        Assert.That(Id(await events.Next("unlock")), Is.EqualTo(last.Id));
        Assert.That(FocusId(await events.Next("focus")), Is.Null, "nothing left to focus");
        JsonElement mastery = await events.Next("mastery");
        Assert.Multiple(() =>
        {
            Assert.That(Str(mastery, "title"), Is.EqualTo("Core Game"));
            Assert.That(Str(mastery, "console"), Is.EqualTo(game.ConsoleName));
            Assert.That(Str(mastery, "icon"), Is.EqualTo(Media + game.ImageIcon));
            Assert.That(Int(mastery, "achievements"), Is.EqualTo(2));
            Assert.That(Int(mastery, "points"), Is.EqualTo(game.Core.Achievements.Sum(a => a.Points)));
        });
        JsonElement shown = await events.Next("game", g => Earned(g, last.Id), "it earned");
        Assert.That(shown.GetProperty("percent").GetDouble(), Is.EqualTo(100));
        Assert.That(host.Hub.Focus, Is.Null);
    }

    [Test]
    public async Task PlayingAnotherGame_PublishesIt_AndFocusesItsFirstLockedAchievement()
    {
        _ra.AddGame(1, "First Game", 2);
        FakeGame second = _ra.AddGame(2, "Second Game", 3);
        _ra.Unlock(second.Core.Achievements[0], atUtc: DateTime.UtcNow.AddDays(-1));
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        await events.Next("game", g => Int(g, "id") == 1, "the first game");

        _ra.Play(second);

        JsonElement game = await events.Next("game", g => Int(g, "id") == 2, "the second game");
        Assert.That((Str(game, "title"), Int(game, "earned"), Int(game, "total")), Is.EqualTo(("Second Game", 1, 3)));
        Assert.That(FocusId(await events.Next("focus")), Is.EqualTo(second.Core.Achievements[1].Id));
        Assert.That(events.History.Where(e => e.Type is "unlock" or "mastery"), Is.Empty, "a game's history is not news");
    }

    [Test]
    public async Task ASubsetUnlock_CarriesItsSetName_OnTheCardAndInSets()
    {
        FakeGame smw = _ra.AddGame(228, "Super Mario World", 2, ("bonus", "Bonus Stars", 2), ("specialty", "Speedrun", 1));
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        JsonElement game = await events.Next("game");
        Assert.That(game.GetProperty("sets").EnumerateArray().Select(s => (Str(s, "name"), Str(s, "type"), Int(s, "earned"), Int(s, "total"))),
            Is.EqualTo(new[] { ("Core", "Core", 0, 2), ("Bonus Stars", "Bonus", 0, 2), ("Speedrun", "Specialty", 0, 1) }));

        FakeAchievement star = smw.Subsets[0].Achievements[1];
        _ra.Unlock(star);

        JsonElement unlock = await events.Next("unlock");
        Assert.That((Id(unlock), Str(unlock, "set"), Str(unlock, "setType")), Is.EqualTo((star.Id, "Bonus Stars", "Bonus")));
        JsonElement shown = await events.Next("game", g => Earned(g, star.Id), "it earned");
        Assert.That(shown.GetProperty("sets")[1].GetProperty("earned").GetInt32(), Is.EqualTo(1));
        Assert.That(Str(Cards(shown).Single(c => Id(c) == star.Id), "set"), Is.EqualTo("Bonus Stars"));
    }

    // The core counts a softcore unlock as earned (V1Mapper takes DateEarnedHardcore, else DateEarned).
    [Test]
    public async Task SoftcoreUnlocks_AlertToo_AndAHardcoreDateWinsOverASoftcoreOne()
    {
        FakeGame game = _ra.AddGame(1, "Core Game", 3);
        DateTime softcore = FakeRa.Truncate(DateTime.UtcNow.AddDays(-3)), hardcore = softcore.AddDays(1);
        _ra.Unlock(game.Core.Achievements[0], hardcore: false, atUtc: softcore);
        _ra.Unlock(game.Core.Achievements[0], hardcore: true, atUtc: hardcore);
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        Assert.That(EarnedAt(Cards(await events.Next("game")).First()), Is.EqualTo(hardcore));

        DateTime at = FakeRa.Truncate(DateTime.UtcNow.AddSeconds(-3));
        _ra.Unlock(game.Core.Achievements[2], hardcore: false, atUtc: at);

        JsonElement unlock = await events.Next("unlock");
        Assert.That((Id(unlock), EarnedAt(unlock)), Is.EqualTo((game.Core.Achievements[2].Id, at)));
        await events.Next("game", g => Earned(g, game.Core.Achievements[2].Id), "it earned");
    }

    [Test]
    public async Task ABadKey_ShowsAnErrorAndNoGame_UntilAGoodKeyIsSaved()
    {
        _ra.AddGame(1, "Core Game", 2);
        // Saved settings only: environment credentials would win over them.
        Settings.Username = FakeRa.UserName;
        SettingsService.Instance.SetApiKey("wrong-key");

        await using LiveHost host = await LiveHost.StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };

        string status = await StatusUntil(http, s => s.StartsWith("RetroAchievements error", StringComparison.Ordinal), "an error");
        Assert.That(status, Does.Contain("Web API key"), "it says what to check");
        host.Hub.Publish("marker", null);
        await events.Next("marker");
        Assert.That(events.History.Where(e => e.Type is "game" or "user"), Is.Empty, "nothing to show for a refused key");
        Assert.That(_ra.CallsTo("API_GetGameInfoAndUserProgress"), Is.Zero);

        HttpResponseMessage saved = await http.PostAsJsonAsync("settings", new { username = FakeRa.UserName, apiKey = FakeRa.ApiKey });
        Assert.That(saved.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        Assert.That(Str(await events.Next("game"), "title"), Is.EqualTo("Core Game"));
        await StatusUntil(http, s => !s.StartsWith("RetroAchievements error", StringComparison.Ordinal), "the error gone");
    }

    [Test]
    public async Task AKeyRefusedMidSession_ShowsAnError_UntilRaTakesItAgain()
    {
        _ra.AddGame(1, "Core Game", 2);
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };
        await events.Next("game");

        _ra.RejectKey = true;
        await StatusUntil(http, s => s.StartsWith("RetroAchievements error", StringComparison.Ordinal), "an error");
        Assert.That(host.Hub.Focus, Is.Not.Null, "the game stays on the overlays");

        _ra.RejectKey = false;
        await StatusUntil(http, s => !s.StartsWith("RetroAchievements error", StringComparison.Ordinal), "the error gone");
    }

    [Test]
    public async Task ThePollInterval_ComesFromRatrackerPollSeconds()
    {
        _ra.AddGame(1, "Core Game", 2);
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);

        // Every poll publishes the game: four of them within 10 s, not one every 30 s.
        for (int poll = 1; poll <= 4; poll++)
        {
            await events.Next("game", what: "poll " + poll);
        }

        // Each poll asks for the recently played games once, a second apart (RATRACKER_POLL_SECONDS=1).
        IReadOnlyList<DateTime> polls = _ra.TimesOf("/player-games?");
        double[] gaps = polls.Zip(polls.Skip(1), (a, b) => (b - a).TotalSeconds).ToArray();
        Assert.That(gaps, Has.Length.GreaterThanOrEqualTo(3).And.All.InRange(0.5, 2.5));
    }

    [Test]
    public async Task StreamLabels_SwitchedOn_WriteTheAlertFiles_OnAnUnlock()
    {
        FakeAchievement target = _ra.AddGame(1, "Core Game", 3).Core.Achievements[1];
        target.Title = "Star Road";
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };
        await events.Next("game");
        Assert.That((await http.PostAsJsonAsync("labels", new { enabled = true })).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        _ra.Unlock(target);
        await events.Next("game", g => Earned(g, target.Id), "it earned");

        string alerts = Path.Combine(TestEnvironment.DataDirectory, "stream-labels", "alerts");
        Assert.Multiple(() =>
        {
            Assert.That(File.ReadAllText(Path.Combine(alerts, "title.txt")), Is.EqualTo("Star Road"));
            Assert.That(File.ReadAllText(Path.Combine(alerts, "description.txt")), Is.EqualTo(target.Description));
            Assert.That(File.ReadAllText(Path.Combine(alerts, "points.txt")), Is.EqualTo(target.Points.ToString(CultureInfo.InvariantCulture)));
            Assert.That(File.ReadAllText(Path.Combine(alerts, "set-name.txt")), Is.Empty, "a core achievement");
        });
    }

    // ---- Helpers ----------------------------------------------------------------------------------------

    // Sets the display order of a set's achievements, given in id order.
    private static void Order(FakeSet set, params int[] displayOrder)
    {
        for (int i = 0; i < displayOrder.Length; i++)
        {
            set.Achievements[i].DisplayOrder = displayOrder[i];
        }
    }

    private static IEnumerable<JsonElement> Cards(JsonElement game) => game.GetProperty("achievements").EnumerateArray();

    private static int Id(JsonElement card) => card.GetProperty("id").GetInt32();

    private static int? FocusId(JsonElement focus) => focus.ValueKind == JsonValueKind.Null ? null : Id(focus);

    private static int Int(JsonElement e, string name) => e.GetProperty(name).GetInt32();

    private static string? Str(JsonElement e, string name) => e.GetProperty(name).GetString();

    private static bool Earned(JsonElement game, int id) => Cards(game).Any(c => Id(c) == id && Str(c, "earnedAt") != null);

    // earnedAt as UTC: v1 times come without a zone (UTC, as RA sends them), v2 times with Z.
    private static DateTime? EarnedAt(JsonElement card) => Str(card, "earnedAt") is string at
        ? DateTime.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal)
        : null;

    private static async Task<string> StatusUntil(HttpClient http, Func<string, bool> condition, string what, int seconds = 10)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (true)
        {
            using JsonDocument status = JsonDocument.Parse(await http.GetStringAsync("status"));
            string text = status.RootElement.GetProperty("status").GetString() ?? "";
            if (condition(text))
            {
                return text;
            }
            if (clock.Elapsed > TimeSpan.FromSeconds(seconds))
            {
                Assert.Fail($"/status never showed {what} in {seconds} s; it says \"{text}\"");
            }
            await Task.Delay(50);
        }
    }
}
