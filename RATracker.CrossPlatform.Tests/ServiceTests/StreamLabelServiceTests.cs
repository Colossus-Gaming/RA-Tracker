using RATracker.Models;
using RATracker.WPF.Services;

namespace RATracker.Tests.ServiceTests;

/// <summary>
/// The stream-label files OBS Text sources read, written into the test data folder. Both apps write
/// them through this service: the WPF window and the browser-source host.
/// </summary>
[TestFixture, NonParallelizable]
public class StreamLabelServiceTests
{
    private static StreamLabelService Labels => StreamLabelService.Instance;

    [SetUp]
    public void SetUp()
    {
        Labels.IsEnabled = false;
        if (Directory.Exists(StreamLabelService.BasePath))
        {
            Directory.Delete(StreamLabelService.BasePath, recursive: true);
        }
    }

    [TearDown]
    public void TearDown() => Labels.IsEnabled = false;

    private static string Label(string path) => File.ReadAllText(Path.Combine(StreamLabelService.BasePath, path));

    private static Achievement Earned(int id, string title, int points, DateTime? earned, int trueRatio = 0) =>
        new() { Id = id, Title = title, Description = title + " description", Points = points, TrueRatio = trueRatio, DateEarned = earned };

    [Test]
    public void Off_WritesNothing()
    {
        Labels.WriteUserInfoLabels(new UserSummary { UserName = "Someone", TotalPoints = 10 });
        Labels.WriteFocusLabels(Earned(1, "Focus", 5, null));
        Labels.ClearAllLabels();

        Assert.That(Directory.Exists(StreamLabelService.BasePath), Is.False);
    }

    [Test]
    public void On_MakesAFolderPerLabelGroup()
    {
        Labels.IsEnabled = true;

        Assert.That(Directory.GetDirectories(StreamLabelService.BasePath).Select(Path.GetFileName),
            Is.EquivalentTo(new[] { "focus", "alerts", "game-info", "user-info", "last-five" }));
    }

    [Test]
    public void UserInfo_WritesRankRatioPointsAndData()
    {
        Labels.IsEnabled = true;
        Labels.WriteUserInfoLabels(new UserSummary { UserName = "Someone", Rank = 1234, TotalPoints = 2000, TotalTruePoints = 3800 });

        Assert.Multiple(() =>
        {
            Assert.That(Label("user-info/rank.txt"), Is.EqualTo("1234"));
            Assert.That(Label("user-info/ratio.txt"), Is.EqualTo("1.90"));
            Assert.That(Label("user-info/points.txt"), Is.EqualTo("2000"));
            Assert.That(Label("user-info/true-points.txt"), Is.EqualTo("3800"));
            Assert.That(Label("user-info/data.json"), Does.Contain("\"userName\": \"Someone\""));
        });
    }

    [Test]
    public void UserInfo_RankZero_IsNoRank_AndNoPointsIsARatioOfZero()
    {
        Labels.IsEnabled = true;
        Labels.WriteUserInfoLabels(new UserSummary { UserName = "New", Rank = 0, TotalPoints = 0, TotalTruePoints = 0 });

        Assert.That(Label("user-info/rank.txt"), Is.EqualTo("No Rank"));
        Assert.That(Label("user-info/ratio.txt"), Is.EqualTo("0.00"));
    }

    [Test]
    [SetCulture("de-DE")]
    public void Ratios_UseAPoint_InEveryLanguage()
    {
        // The game ratio has always been written with a point; the user ratio has to match it, or one
        // stream shows "1,90" beside "2.00".
        Labels.IsEnabled = true;
        Labels.WriteUserInfoLabels(new UserSummary { UserName = "Someone", TotalPoints = 2000, TotalTruePoints = 3800 });
        Labels.WriteGameProgressLabels(new GameInfo { Achievements = { Earned(1, "A", 10, null, trueRatio: 20) } });

        Assert.That(Label("user-info/ratio.txt"), Is.EqualTo("1.90"));
        Assert.That(Label("game-info/ratio.txt"), Is.EqualTo("2.00"));
    }

    [Test]
    public void UserInfo_Null_WritesNothing()
    {
        Labels.IsEnabled = true;
        Labels.WriteUserInfoLabels(null);

        Assert.That(File.Exists(Path.Combine(StreamLabelService.BasePath, "user-info", "rank.txt")), Is.False);
    }

    [Test]
    public void GameInfo_WritesTheGamesFields_AndTheCurrentSet()
    {
        Labels.IsEnabled = true;
        Labels.WriteGameInfoLabels(new GameInfo
        {
            Title = "Sample Quest", ConsoleName = "SNES/Super Famicom", Developer = "Dev", Publisher = "Pub",
            Genre = "Platformer", Released = "1991-11-21",
        }, "Bonus");

        Assert.Multiple(() =>
        {
            Assert.That(Label("game-info/title.txt"), Is.EqualTo("Sample Quest"));
            Assert.That(Label("game-info/console.txt"), Is.EqualTo("SNES/Super Famicom"));
            Assert.That(Label("game-info/developer.txt"), Is.EqualTo("Dev"));
            Assert.That(Label("game-info/publisher.txt"), Is.EqualTo("Pub"));
            Assert.That(Label("game-info/genre.txt"), Is.EqualTo("Platformer"));
            Assert.That(Label("game-info/released.txt"), Is.EqualTo("1991-11-21"));
            Assert.That(Label("game-info/current-set.txt"), Is.EqualTo("Bonus"));
            Assert.That(Label("game-info/data.json"), Does.Contain("\"title\": \"Sample Quest\""));
        });
    }

    [Test]
    public void GameProgress_WritesRatioPointsAchievementsAndCompleted()
    {
        Labels.IsEnabled = true;
        DateTime now = DateTime.UtcNow;
        Labels.WriteGameProgressLabels(new GameInfo
        {
            Achievements =
            {
                Earned(1, "A", 5, now, trueRatio: 7),
                Earned(2, "B", 10, now, trueRatio: 25),
                Earned(3, "C", 25, null, trueRatio: 40),
            },
        });

        Assert.Multiple(() =>
        {
            Assert.That(Label("game-info/ratio.txt"), Is.EqualTo("1.80"), "true points over points, 72 / 40");
            Assert.That(Label("game-info/points.txt"), Is.EqualTo("15 / 40"));
            Assert.That(Label("game-info/true-points.txt"), Is.EqualTo("32 / 72"));
            Assert.That(Label("game-info/achievements.txt"), Is.EqualTo("2 / 3"));
            Assert.That(Label("game-info/completed.txt"), Is.EqualTo("66.67 %"));
        });
    }

    [Test]
    public void GameProgress_NoAchievements_IsZeroWithoutDividingByZero()
    {
        Labels.IsEnabled = true;
        Labels.WriteGameProgressLabels(new GameInfo());

        Assert.That(Label("game-info/ratio.txt"), Is.EqualTo("0.00"));
        Assert.That(Label("game-info/achievements.txt"), Is.EqualTo("0 / 0"));
        Assert.That(Label("game-info/completed.txt"), Is.EqualTo("0.00 %"));
    }

    [Test]
    public void GameProgress_AllEarned_IsAHundredPercent()
    {
        Labels.IsEnabled = true;
        Labels.WriteGameProgressLabels(new GameInfo { Achievements = { Earned(1, "A", 5, DateTime.UtcNow), Earned(2, "B", 5, DateTime.UtcNow) } });

        Assert.That(Label("game-info/completed.txt"), Is.EqualTo("100.00 %"));
    }

    [Test]
    public void LastFive_NewestFirst_OnlyFive_LockedOnesLeftOut()
    {
        Labels.IsEnabled = true;
        DateTime t = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        List<Achievement> list = Enumerable.Range(1, 7).Select(i => Earned(i, "Unlock " + i, i, t.AddMinutes(i))).ToList();
        list.Add(Earned(99, "Still locked", 50, null));
        Labels.WriteRecentUnlocksLabels(list);

        Assert.Multiple(() =>
        {
            Assert.That(Enumerable.Range(1, 5).Select(i => Label($"last-five/last-{i}-title.txt")),
                Is.EqualTo(new[] { "Unlock 7", "Unlock 6", "Unlock 5", "Unlock 4", "Unlock 3" }));
            Assert.That(Label("last-five/last-1-points.txt"), Is.EqualTo("7"));
            Assert.That(Label("last-five/last-1-description.txt"), Is.EqualTo("Unlock 7 description"));
            Assert.That(File.Exists(Path.Combine(StreamLabelService.BasePath, "last-five", "last-6-title.txt")), Is.False);
        });
    }

    [Test]
    public void LastFive_AShorterListThanBefore_BlanksTheSlotsPastIt()
    {
        Labels.IsEnabled = true;
        DateTime t = DateTime.UtcNow;
        Labels.WriteRecentUnlocksLabels(Enumerable.Range(1, 5).Select(i => Earned(i, "Old " + i, 1, t.AddMinutes(i))).ToList());
        Labels.WriteRecentUnlocksLabels(new List<Achievement> { Earned(10, "New", 1, t) });

        Assert.Multiple(() =>
        {
            Assert.That(Label("last-five/last-1-title.txt"), Is.EqualTo("New"));
            Assert.That(Enumerable.Range(2, 4).Select(i => Label($"last-five/last-{i}-title.txt")), Is.All.Empty);
            Assert.That(Label("last-five/last-5-data.json"), Is.EqualTo("{}"));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void LastFive_NothingUnlocked_EmptiesEverySlot(bool nullList)
    {
        Labels.IsEnabled = true;
        Labels.WriteRecentUnlocksLabels(new List<Achievement> { Earned(1, "Old", 1, DateTime.UtcNow) });
        Labels.WriteRecentUnlocksLabels(nullList ? null : new List<Achievement>());

        Assert.That(Enumerable.Range(1, 5).Select(i => Label($"last-five/last-{i}-title.txt")), Is.All.Empty);
    }

    [Test]
    public void Focus_WritesTheAchievement_AndNullEmptiesIt()
    {
        Labels.IsEnabled = true;
        Labels.WriteFocusLabels(Earned(5, "Castle Crasher", 25, null), "Bonus");

        Assert.Multiple(() =>
        {
            Assert.That(Label("focus/title.txt"), Is.EqualTo("Castle Crasher"));
            Assert.That(Label("focus/description.txt"), Is.EqualTo("Castle Crasher description"));
            Assert.That(Label("focus/points.txt"), Is.EqualTo("25"));
            Assert.That(Label("focus/set-name.txt"), Is.EqualTo("Bonus"));
            Assert.That(Label("focus/data.json"), Does.Contain("\"id\": 5"));
        });

        Labels.WriteFocusLabels(null);

        Assert.Multiple(() =>
        {
            Assert.That(Label("focus/title.txt"), Is.Empty);
            Assert.That(Label("focus/points.txt"), Is.Empty);
            Assert.That(Label("focus/set-name.txt"), Is.Empty);
            Assert.That(Label("focus/data.json"), Is.EqualTo("{}"));
        });
    }

    [Test]
    public void Alert_ForAnUnlock_WritesItsFields()
    {
        Labels.IsEnabled = true;
        Labels.WriteAlertLabels(Earned(7, "Speedy", 10, DateTime.UtcNow), "Bonus");

        Assert.Multiple(() =>
        {
            Assert.That(Label("alerts/title.txt"), Is.EqualTo("Speedy"));
            Assert.That(Label("alerts/description.txt"), Is.EqualTo("Speedy description"));
            Assert.That(Label("alerts/points.txt"), Is.EqualTo("10"));
            Assert.That(Label("alerts/set-name.txt"), Is.EqualTo("Bonus"));
        });
    }

    [Test]
    public void Alert_ForAMasteredGame_SaysMastered_WithThePointsOfTheGame()
    {
        Labels.IsEnabled = true;
        Labels.WriteAlertLabels(new GameInfo { Title = "Sample Quest", Achievements = { Earned(1, "A", 5, DateTime.UtcNow), Earned(2, "B", 20, DateTime.UtcNow) } });

        Assert.Multiple(() =>
        {
            Assert.That(Label("alerts/title.txt"), Is.EqualTo("Sample Quest"));
            Assert.That(Label("alerts/description.txt"), Is.EqualTo("MASTERED!"));
            Assert.That(Label("alerts/points.txt"), Is.EqualTo("25"));
            Assert.That(Label("alerts/data.json"), Does.Contain("\"title\": \"Sample Quest\""));
        });
    }

    // OBS reads a Text source's file whenever it likes. macOS and Linux don't lock a file being written, so a
    // file rewritten in place can be read empty or half-written: a blank flash on stream.
    [Test]
    public void AReader_NeverSeesAnEmptyOrHalfWrittenLabel()
    {
        Labels.IsEnabled = true;
        UserSummary[] users = { new() { UserName = "A", TotalPoints = 1111111111 }, new() { UserName = "A", TotalPoints = 222222222 } };
        Labels.WriteUserInfoLabels(users[0]);
        string path = Path.Combine(StreamLabelService.BasePath, "user-info", "points.txt");
        List<string> seen = new();
        using CancellationTokenSource stop = new();
        Task reader = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                try { seen.Add(File.ReadAllText(path)); }
                catch (IOException) { } // Windows: the writer has it open
            }
        });

        for (int i = 0; i < 2000; i++)
        {
            Labels.WriteUserInfoLabels(users[i % 2]);
        }
        stop.Cancel();
        reader.Wait();

        Assert.That(seen, Is.Not.Empty, "the reader read");
        Assert.That(seen.Distinct(), Is.SubsetOf(new[] { "1111111111", "222222222" }), "every read is a whole value");
        Assert.That(Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "*.tmp"), Is.Empty, "no files left behind");
    }

    // The host rewrites the game and user labels every poll; text that hasn't changed is left alone.
    [Test]
    public void TheSameTextAgain_LeavesTheFileAlone()
    {
        Labels.IsEnabled = true;
        UserSummary user = new() { UserName = "A", TotalPoints = 10 };
        Labels.WriteUserInfoLabels(user);
        string path = Path.Combine(StreamLabelService.BasePath, "user-info", "points.txt");
        DateTime longAgo = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, longAgo);

        Labels.WriteUserInfoLabels(user);

        Assert.That(File.GetLastWriteTimeUtc(path), Is.EqualTo(longAgo));
    }

    [Test]
    public void ClearAll_EmptiesEveryLabel()
    {
        Labels.IsEnabled = true;
        DateTime now = DateTime.UtcNow;
        Labels.WriteUserInfoLabels(new UserSummary { UserName = "Someone", Rank = 5, TotalPoints = 10, TotalTruePoints = 20 });
        Labels.WriteGameInfoLabels(new GameInfo { Title = "Game", ConsoleName = "SNES" }, "Bonus");
        Labels.WriteGameProgressLabels(new GameInfo { Achievements = { Earned(1, "A", 5, now) } });
        Labels.WriteFocusLabels(Earned(2, "B", 5, null));
        Labels.WriteAlertLabels(Earned(1, "A", 5, now));
        Labels.WriteRecentUnlocksLabels(new List<Achievement> { Earned(1, "A", 5, now) });

        Labels.ClearAllLabels();

        string[] files = Directory.GetFiles(StreamLabelService.BasePath, "*", SearchOption.AllDirectories);
        Assert.That(files, Is.Not.Empty);
        Assert.That(files.Where(f => File.ReadAllText(f) is not ("" or "{}")).Select(Path.GetFileName), Is.Empty,
            "every text file empty and every data.json {}");
    }

    [Test]
    public void TheFolder_IsInTheDataFolder_NotWhereTheAppWasStarted()
    {
        Assert.That(StreamLabelService.BasePath, Is.EqualTo(Path.Combine(SettingsService.DataDirectory, "stream-labels")));
        Assert.That(StreamLabelService.BasePath, Does.Not.StartWith(Directory.GetCurrentDirectory() + Path.DirectorySeparatorChar));
    }
}
