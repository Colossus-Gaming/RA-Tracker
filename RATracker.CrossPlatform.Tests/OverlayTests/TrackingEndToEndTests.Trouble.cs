using System.Diagnostics;
using System.Text.Json;
using RATracker.Tests.Support;

namespace RATracker.Tests.OverlayTests;

/// <summary>
/// RetroAchievements in trouble: down, failing, rate limiting, or answering nonsense. The app says why on
/// /status without blaming the key, keeps what the overlays show, asks no faster than it polls (or than
/// Retry-After allows), and carries on once RetroAchievements answers normally again.
/// </summary>
public partial class TrackingEndToEndTests
{
    private const string Error = "RetroAchievements error";
    private const string RecentlyPlayed = "sort=-lastPlayedAt";
    private const string PerGameProgress = "player-games?include=game,achievementSets,playerAchievementSets&filter[gameId]=1";

    [TestCase(500)]
    [TestCase(502)]
    [TestCase(503)]
    public async Task RaFailingAtStart_ShowsWhy_AsksOncePerPoll_AndStartsOnceItAnswers(int status)
    {
        _ra.AddGame(1, "Core Game", 2);
        _ra.Fail("/", status, "{\"message\":\"Server Error\"}");
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };

        string shown = await StatusUntil(http, s => s.StartsWith(Error, StringComparison.Ordinal), "an error");
        Assert.That(shown, Does.Contain(status.ToString()), "it says what RetroAchievements answered");
        Assert.That(shown, Does.Not.Contain("API key"), "the key is not the problem");
        await CallsUntil("API_GetUserSummary", 3);
        AssertNoFasterThanThePoll("API_GetUserSummary");
        await ExpectNoGameOrUser(host, events);

        _ra.Recover();

        Assert.That(Int(await events.Next("user"), "rank"), Is.EqualTo(42));
        Assert.That(Str(await events.Next("game"), "title"), Is.EqualTo("Core Game"));
        await StatusUntil(http, s => !s.StartsWith(Error, StringComparison.Ordinal), "the error gone");
    }

    [Test]
    public async Task RaDownMidSession_KeepsTheGame_AndAnUnlockFromTheOutageAlertsOnceItIsBack()
    {
        FakeGame game = _ra.AddGame(1, "Core Game", 3);
        FakeAchievement target = game.Core.Achievements[1];
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };
        await events.Next("game");

        _ra.GoDown(); // connection refused, which Windows takes about 2 s per request to report
        string shown = await StatusUntil(http, s => s.StartsWith(Error, StringComparison.Ordinal), "an error", seconds: 30);
        Assert.That(shown, Does.Not.Contain("API key"), "the key is not the problem");
        await using (EventStream reloaded = await EventStream.OpenAsync(host.Address)) // OBS reloads a page meanwhile
        {
            Assert.That(Int(await reloaded.Next("game"), "id"), Is.EqualTo(1), "the game stays on the overlays");
        }
        Assert.That(host.Hub.Focus?.Id, Is.EqualTo(game.Core.Achievements[0].Id));
        _ra.Unlock(target);

        _ra.ComeBack();

        Assert.That(Id(await events.Next("unlock")), Is.EqualTo(target.Id));
        await events.Next("game", g => Earned(g, target.Id), "it earned");
        await StatusUntil(http, s => !s.StartsWith(Error, StringComparison.Ordinal), "the error gone");
        Assert.That(events.History.Count(e => e.Type == "unlock"), Is.EqualTo(1), "one alert");
    }

    [Test]
    public async Task RaFailingMidSession_KeepsTheGame_AsksOncePerPoll_AndAlertsTheUnlockOnceItAnswers()
    {
        FakeGame game = _ra.AddGame(1, "Core Game", 3);
        FakeAchievement target = game.Core.Achievements[2];
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };
        await events.Next("game");

        int before = _ra.CallsTo(RecentlyPlayed);
        _ra.Fail("/", 503, "<html><body>503 Service Unavailable</body></html>");
        _ra.Unlock(target);
        string shown = await StatusUntil(http, s => s.StartsWith(Error, StringComparison.Ordinal), "an error");
        Assert.That(shown, Does.Contain("503"));
        Assert.That(shown, Does.Not.Contain("API key"), "the key is not the problem");
        await CallsUntil(RecentlyPlayed, before + 3);
        AssertNoFasterThanThePoll(RecentlyPlayed);
        AssertNoFasterThanThePoll("API_GetUserRecentlyPlayedGames");
        Assert.That(Int(await events.Next("game"), "id"), Is.EqualTo(1), "the game is still published every poll");
        Assert.That(events.History.Where(e => e.Type == "unlock"), Is.Empty, "nothing to alert yet");

        _ra.Recover();

        Assert.That(Id(await events.Next("unlock")), Is.EqualTo(target.Id));
        await events.Next("game", g => Earned(g, target.Id), "it earned");
        await StatusUntil(http, s => !s.StartsWith(Error, StringComparison.Ordinal), "the error gone");
    }

    // v2 answers 429 for 3 seconds at a time. v1 serves the same data meanwhile.
    [Test]
    public async Task V2RateLimited_CarriesOnWithV1_AndAsksV2AgainOnlyAfterRetryAfter()
    {
        FakeGame game = _ra.AddGame(1, "Core Game", 3);
        FakeAchievement target = game.Core.Achievements[1];
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };
        await events.Next("game");

        DateTime limited = DateTime.UtcNow;
        _ra.Fail("/v2/", 429, "{\"message\":\"Too Many Attempts.\"}", retryAfter: 3);
        DateTime first = (await CallsAfter("/v2/", limited, 1))[0];
        _ra.Unlock(target);

        Assert.That(Id(await events.Next("unlock")), Is.EqualTo(target.Id), "v1 still sees the unlock");
        await events.Next("game", g => Earned(g, target.Id), "it earned");
        Assert.That(await Status(http), Does.Not.StartWith(Error), "nothing is missing on stream");
        DateTime[] limitedCalls = await CallsAfter("/v2/", first, 1);
        Assert.That((limitedCalls[0] - first).TotalSeconds, Is.GreaterThanOrEqualTo(2.9), "the next v2 request waits for Retry-After");

        _ra.Recover();

        await CallsUntil(RecentlyPlayed, _ra.CallsTo(RecentlyPlayed) + 2);
        await StatusUntil(http, s => !s.StartsWith(Error, StringComparison.Ordinal), "no error");
        Assert.That(events.History.Count(e => e.Type == "unlock"), Is.EqualTo(1), "one alert");
    }

    // v1 is the only source of the rank and of the game's achievement list, so a v1 429 holds the overlays.
    [Test]
    public async Task V1RateLimited_ShowsWhy_AsksAgainOnlyAfterRetryAfter_AndStartsOnceItAnswers()
    {
        _ra.AddGame(1, "Core Game", 2);
        _ra.Fail("/API/", 429, "{\"message\":\"Too Many Attempts.\"}", retryAfter: 2);
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };

        string shown = await StatusUntil(http, s => s.StartsWith(Error, StringComparison.Ordinal), "an error");
        Assert.That(shown, Does.Contain("429"), "it says RetroAchievements is rate limiting");
        Assert.That(shown, Does.Not.Contain("API key"), "the key is not the problem");
        await CallsUntil("/API/", 3);
        IReadOnlyList<DateTime> v1 = _ra.TimesOf("/API/");
        Assert.That(v1.Zip(v1.Skip(1), (a, b) => (b - a).TotalSeconds), Has.All.GreaterThanOrEqualTo(1.9), "v1 waits for Retry-After");
        await ExpectNoGameOrUser(host, events);

        _ra.Recover();

        Assert.That(Int(await events.Next("user"), "rank"), Is.EqualTo(42), "the rank, which only v1 has");
        Assert.That(Str(await events.Next("game"), "title"), Is.EqualTo("Core Game"));
        await StatusUntil(http, s => !s.StartsWith(Error, StringComparison.Ordinal), "the error gone");
    }

    // v2 answers 200 with a body that isn't JSON:API. v1 serves the same data meanwhile.
    [TestCase("{\"data\":[{\"type\":\"player-games\",", TestName = "V2AnswersCutOffJson_CarriesOnWithV1")]
    [TestCase("", TestName = "V2AnswersAnEmptyBody_CarriesOnWithV1")]
    [TestCase("<!DOCTYPE html><html><body>Maintenance</body></html>", TestName = "V2AnswersHtml_CarriesOnWithV1")]
    public async Task V2AnswersNonsense_CarriesOnWithV1(string body)
    {
        FakeGame game = _ra.AddGame(1, "Core Game", 3);
        FakeAchievement target = game.Core.Achievements[0];
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };
        await events.Next("game");

        int before = _ra.CallsTo(RecentlyPlayed);
        _ra.Fail("/v2/", 200, body);
        _ra.Unlock(target);

        Assert.That(Id(await events.Next("unlock")), Is.EqualTo(target.Id), "v1 still sees the unlock");
        await events.Next("game", g => Earned(g, target.Id), "it earned");
        await CallsUntil(RecentlyPlayed, before + 3);
        AssertNoFasterThanThePoll(RecentlyPlayed);
        Assert.That(await Status(http), Does.Not.StartWith(Error), "nothing is missing on stream");
        Assert.That(events.History.Count(e => e.Type == "unlock"), Is.EqualTo(1), "one alert");
    }

    // A slow RetroAchievements still gets a full poll's rest after each poll, as the WPF app's countdown gave it.
    // On a fixed schedule a slow poll eats into the rest, and one that overruns its slot is followed at once.
    [Test]
    public async Task ASlowRetroAchievements_GetsAFullRestAfterEachPoll()
    {
        _ra.AddGame(1, "Core Game", 2);
        _ra.Delay = TimeSpan.FromSeconds(0.2); // a poll makes three or more requests in turn
        await using LiveHost host = await StartAsync();

        // Each poll starts by asking for the recently played games.
        await CallsUntil(RecentlyPlayed, 4);
        IReadOnlyList<DateTime> all = _ra.TimesOf("");
        IEnumerable<double> rests = _ra.TimesOf(RecentlyPlayed).Skip(1)
            .Select(start => (start - all.Where(t => t < start).Max() - _ra.Delay).TotalSeconds);
        Assert.That(rests, Has.All.GreaterThanOrEqualTo(0.9), "seconds from the end of one poll to the start of the next");
    }

    // v1's game call answers 200 with nonsense. Without it there is no achievement list to show.
    [TestCase("{\"ID\":1,\"Title\":\"Core Ga", TestName = "V1AnswersCutOffJson_ForTheGame_ShowsWhy_AndKeepsTheGame")]
    [TestCase("", TestName = "V1AnswersAnEmptyBody_ForTheGame_ShowsWhy_AndKeepsTheGame")]
    [TestCase("<!DOCTYPE html><html><body>Maintenance</body></html>", TestName = "V1AnswersHtml_ForTheGame_ShowsWhy_AndKeepsTheGame")]
    public async Task V1AnswersNonsense_ForTheGame_ShowsWhy_AndKeepsTheGame(string body)
    {
        FakeGame game = _ra.AddGame(1, "Core Game", 3);
        FakeAchievement target = game.Core.Achievements[1];
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };
        await events.Next("game");

        _ra.Fail("/API/API_GetGameInfoAndUserProgress.php", 200, body);
        _ra.Unlock(target);

        string shown = await StatusUntil(http, s => s.StartsWith(Error, StringComparison.Ordinal), "an error");
        Assert.That(shown, Does.Not.Contain("API key"), "the key is not the problem");
        JsonElement still = await events.Next("game", what: "the next poll");
        Assert.That((Int(still, "id"), Cards(still).Count()), Is.EqualTo((1, 3)), "the game as it was");
        Assert.That(events.History.Where(e => e.Type == "unlock"), Is.Empty, "nothing to alert yet");
        int calls = _ra.CallsTo("API_GetGameInfoAndUserProgress");
        await CallsUntil("API_GetGameInfoAndUserProgress", calls + 2);
        AssertNoFasterThanThePoll("API_GetGameInfoAndUserProgress");

        _ra.Recover();

        Assert.That(Id(await events.Next("unlock")), Is.EqualTo(target.Id));
        await events.Next("game", g => Earned(g, target.Id), "it earned");
        await StatusUntil(http, s => !s.StartsWith(Error, StringComparison.Ordinal), "the error gone");
    }

    // The v2 per-game progress (player-games?filter[gameId]) is tried only when the v1 game call fails. It
    // has no achievement list, so the app publishes no game from it rather than an empty one.
    [Test]
    public async Task V1GameCallFailing_TriesV2PerGameProgress_PublishesNoEmptyGame_AndStartsOnceV1Answers()
    {
        _ra.AddGame(1, "Core Game", 2, ("bonus", "Bonus", 1));
        _ra.Fail("/API/API_GetGameInfoAndUserProgress.php", 503);
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };

        string shown = await StatusUntil(http, s => s.StartsWith(Error, StringComparison.Ordinal), "an error");
        Assert.That(shown, Does.Contain("Core Game").Or.Contain("503"));
        Assert.That(shown, Does.Not.Contain("API key"), "the key is not the problem");
        await CallsUntil(PerGameProgress, 2);
        AssertNoFasterThanThePoll(PerGameProgress);
        int tries = _ra.CallsTo(PerGameProgress);
        Assert.That(tries, Is.LessThanOrEqualTo(_ra.CallsTo("API_GetGameInfoAndUserProgress")), "one v2 try per failed v1 game call at most");
        host.Hub.Publish("marker", null);
        await events.Next("marker");
        Assert.That(events.History.Where(e => e.Type == "game"), Is.Empty, "no game without its achievements");

        _ra.Recover();

        JsonElement game = await events.Next("game");
        Assert.That((Int(game, "total"), Cards(game).Count()), Is.EqualTo((2, 3)));
        await StatusUntil(http, s => !s.StartsWith(Error, StringComparison.Ordinal), "the error gone");
    }

    // With v2 down, the game is fetched from v1 alone, which has no subsets. Once v2 is back, the subset's
    // old unlocks are not news.
    [Test]
    public async Task V2DownDuringAnUnlock_AlertsIt_AndOnceV2IsBack_OldSubsetUnlocksAreNotAlertedAgain()
    {
        FakeGame game = _ra.AddGame(1, "Subset Game", 3, ("bonus", "Bonus", 2));
        List<FakeAchievement> core = game.Core.Achievements, bonus = game.Subsets[0].Achievements;
        _ra.Unlock(bonus[0], atUtc: DateTime.UtcNow.AddDays(-1));
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        await events.Next("game", g => Cards(g).Count() == 5, "both sets");

        _ra.Fail("/v2/", 503);
        _ra.Unlock(core[0]);

        Assert.That(Id(await events.Next("unlock")), Is.EqualTo(core[0].Id));
        await events.Next("game", g => Earned(g, core[0].Id), "it earned");

        _ra.Recover();
        _ra.Unlock(core[1]);

        await events.Next("game", g => Earned(g, core[1].Id) && Cards(g).Count() == 5, "the next unlock, both sets");
        Assert.That(events.History.Where(e => e.Type == "unlock").Select(e => Id(e.Data)).ToArray(), Is.EqualTo(new[] { core[0].Id, core[1].Id }),
            "each new unlock once, and nothing old");
    }

    // ---- Helpers ----------------------------------------------------------------------------------------

    private static async Task<string> Status(HttpClient http)
    {
        using JsonDocument status = JsonDocument.Parse(await http.GetStringAsync("status"));
        return status.RootElement.GetProperty("status").GetString() ?? "";
    }

    // Waits (10 s at most) until the fake has had this many requests containing fragment.
    private async Task CallsUntil(string fragment, int count)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (_ra.CallsTo(fragment) < count)
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10))
            {
                Assert.Fail($"{_ra.CallsTo(fragment)} requests to {fragment} in 10 s, not {count}");
            }
            await Task.Delay(50);
        }
    }

    // Waits (10 s at most) for this many requests containing fragment after a time, and returns when they came.
    private async Task<DateTime[]> CallsAfter(string fragment, DateTime after, int count)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (true)
        {
            DateTime[] times = _ra.TimesOf(fragment).Where(t => t > after).ToArray();
            if (times.Length >= count)
            {
                return times;
            }
            if (clock.Elapsed > TimeSpan.FromSeconds(10))
            {
                Assert.Fail($"{times.Length} requests to {fragment} in 10 s, not {count}");
            }
            await Task.Delay(50);
        }
    }

    // The same request again no sooner than about the poll (RATRACKER_POLL_SECONDS=1): a failure is not retried in a loop.
    private void AssertNoFasterThanThePoll(string fragment)
    {
        IReadOnlyList<DateTime> times = _ra.TimesOf(fragment);
        Assert.That(times.Zip(times.Skip(1), (a, b) => (b - a).TotalSeconds), Has.All.GreaterThanOrEqualTo(0.5),
            $"seconds between requests to {fragment}");
    }

    private static async Task ExpectNoGameOrUser(LiveHost host, EventStream events)
    {
        host.Hub.Publish("marker", null);
        await events.Next("marker");
        Assert.That(events.History.Where(e => e.Type is "game" or "user" or "focus"), Is.Empty, "nothing to show yet");
    }
}
