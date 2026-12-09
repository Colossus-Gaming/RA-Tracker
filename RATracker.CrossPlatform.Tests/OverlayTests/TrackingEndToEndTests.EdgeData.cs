using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RATracker.Tests.Support;

namespace RATracker.Tests.OverlayTests;

/// <summary>
/// Data at the edges: lists longer than one v2 page, an unranked user, a game with no achievements.
/// </summary>
public partial class TrackingEndToEndTests
{
    private static readonly string Labels = Path.Combine(TestEnvironment.DataDirectory, "stream-labels");

    // The app rewrites the user and game labels every poll, and a write holds the file: a read that meets one
    // tries again.
    private static string ReadLabel(string path)
    {
        for (Stopwatch clock = Stopwatch.StartNew(); ; Thread.Yield())
        {
            try
            {
                return File.ReadAllText(path);
            }
            catch (IOException) when (clock.Elapsed < TimeSpan.FromSeconds(5) && File.Exists(path))
            {
            }
        }
    }

    // v2 pages hold 100 at most (docs/v2/README.md). 225 achievements are three pages of /v2/achievements;
    // 101 unlocks in each set are two pages of player-achievements, by game and by set.
    [Test]
    public async Task AGameOfMoreThan100Achievements_ReadsEveryPage()
    {
        FakeGame big = _ra.AddGame(1, "Big Game", 120, ("bonus", "Big Bonus", 105));
        List<FakeAchievement> core = big.Core.Achievements, bonus = big.Subsets[0].Achievements;
        DateTime earlier = FakeRa.Truncate(DateTime.UtcNow.AddDays(-3));
        _ra.Change(() =>
        {
            for (int i = 0; i < 101; i++)
            {
                _ra.Unlock(core[i], atUtc: earlier.AddMinutes(i));
                _ra.Unlock(bonus[i], atUtc: earlier.AddMinutes(200 + i));
            }
        });

        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);

        JsonElement game = await events.Next("game");
        JsonElement[] cards = Cards(game).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(cards.Select(Id), Is.EqualTo(core.Concat(bonus).Select(a => a.Id)), "every achievement, core then bonus");
            Assert.That(cards.Select(c => Str(c, "earnedAt") != null), Is.EqualTo(core.Concat(bonus).Select(a => a.Softcore != null)), "earned or not");
            Assert.That(EarnedAt(cards[120 + 100]), Is.EqualTo(earlier.AddMinutes(300)), "an unlock from the second page");
            Assert.That(game.GetProperty("sets").EnumerateArray().Select(s => (Str(s, "name"), Int(s, "earned"), Int(s, "total"))),
                Is.EqualTo(new[] { ("Core", 101, 120), ("Big Bonus", 101, 105) }));
            Assert.That((Int(game, "earned"), Int(game, "total")), Is.EqualTo((101, 120)));
            Assert.That(_ra.Calls.Where(c => c.StartsWith("/v2/achievements?", StringComparison.Ordinal)).Select(c => c.Contains("page[number]=3")), Has.Some.True, "page 3 of the achievements");
            Assert.That(_ra.CallsTo($"filter[achievementSetId]={big.Subsets[0].Id}&page[number]=2"), Is.EqualTo(1), "page 2 of the bonus unlocks");
        });
        Assert.That(FocusId(await events.Next("focus")), Is.EqualTo(core[101].Id), "the first locked one");
    }

    // RetroAchievements' v1 sends "Rank": null for an unranked user (the comment in V1ApiModels.cs; docs/v1 shows
    // only a ranked one). The event carries 0, as the app's model does; the label says so in words.
    [TestCase(null, TestName = "AnUnrankedUser_IsRankZero_AndTheLabelSaysNoRank")]
    [TestCase(0, TestName = "ARankOfZero_IsRankZero_AndTheLabelSaysNoRank")]
    public async Task AnUnrankedUser_IsRankZero_AndTheLabelSaysNoRank(int? rank)
    {
        _ra.Rank = rank;
        _ra.AddGame(1, "Core Game", 2);
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };

        JsonElement user = await events.Next("user");
        Assert.That((Str(user, "name"), Int(user, "rank"), Int(user, "points")), Is.EqualTo((FakeRa.UserName, 0, _ra.Points)));

        Assert.That((await http.PostAsJsonAsync("labels", new { enabled = true })).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        Assert.That(ReadLabel(Path.Combine(Labels, "user-info", "rank.txt")), Is.EqualTo("No Rank"));
        Assert.That(ReadLabel(Path.Combine(Labels, "user-info", "points.txt")), Is.EqualTo(_ra.Points.ToString()));
    }

    // A game whose set has no published achievements yet. RetroAchievements still lists it as played.
    [Test]
    public async Task AGameWithNoAchievements_IsPublished_AtZeroPercent_WithNothingToFocus()
    {
        _ra.AddGame(1, "No Set Yet", 0);
        if (Directory.Exists(Labels)) Directory.Delete(Labels, recursive: true); // only this run's labels
        await using LiveHost host = await StartAsync();
        await using EventStream events = await EventStream.OpenAsync(host.Address);
        using HttpClient http = new() { BaseAddress = host.Address };

        JsonElement game = await events.Next("game");
        Assert.Multiple(() =>
        {
            Assert.That(Str(game, "title"), Is.EqualTo("No Set Yet"));
            Assert.That((Int(game, "earned"), Int(game, "total"), Int(game, "earnedPoints"), Int(game, "totalPoints")), Is.EqualTo((0, 0, 0, 0)));
            Assert.That(game.GetProperty("percent").GetDouble(), Is.EqualTo(0));
            Assert.That(Cards(game), Is.Empty);
        });
        Assert.That(FocusId(await events.Next("focus")), Is.Null, "nothing to focus");
        Assert.That((await http.PostAsJsonAsync("labels", new { enabled = true })).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await events.Next("game", what: "the next poll");

        Assert.Multiple(() =>
        {
            string info = Path.Combine(Labels, "game-info");
            Assert.That(ReadLabel(Path.Combine(info, "title.txt")), Is.EqualTo("No Set Yet"));
            Assert.That(ReadLabel(Path.Combine(info, "achievements.txt")), Is.EqualTo("0 / 0"));
            Assert.That(ReadLabel(Path.Combine(info, "completed.txt")), Is.EqualTo("0.00 %"));
            Assert.That(ReadLabel(Path.Combine(info, "ratio.txt")), Is.EqualTo("0.00"));
            Assert.That(ReadLabel(Path.Combine(Labels, "focus", "title.txt")), Is.Empty);
            Assert.That(Directory.EnumerateFiles(Labels, "*.txt", SearchOption.AllDirectories).Select(ReadLabel),
                Has.None.Contains("NaN").And.None.Contains("Infinity").And.None.Contains("∞"));
        });
        Assert.That(events.History.Where(e => e.Type is "mastery" or "unlock"), Is.Empty, "0 of 0 is not a mastery");
    }
}
