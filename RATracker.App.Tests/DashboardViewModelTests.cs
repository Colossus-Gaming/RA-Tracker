using System.Net;
using System.Net.Sockets;
using Avalonia.Headless.NUnit;
using RATracker.App;
using RATracker.Models;
using RATracker.Overlays;
using RATracker.Tests.Support;
using RATracker.WPF.Models;
using RATracker.WPF.Services;

namespace RATracker.Tests.Desktop;

/// <summary>
/// The dashboard's logic, no window: games go in through the overlay hub, as the tracker publishes them, and the
/// dashboard's actions come out on the hub, which is what OBS sees. Ports the intent of the WPF app's
/// MainViewModelFocusNavigationTests and MainViewModelMultiSetTests.
/// </summary>
[TestFixture, NonParallelizable]
public class DashboardViewModelTests
{
    private static readonly DateTime Earlier = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private OverlayHub _hub = null!;
    private MainViewModel _dashboard = null!;

    private static AppSettings Settings => SettingsService.Instance.Settings;

    [SetUp]
    public void SetUp()
    {
        (Settings.Username, Settings.EncryptedApiKey, Settings.EnableStreamLabels) = ("", "", false);
        (Settings.LastPlayedGameId, Settings.LastSelectedSetId, Settings.LastSelectedSetName) = (0, 0, "");
        _hub = new OverlayHub();
        _dashboard = NewDashboard();
    }

    [TearDown]
    public async Task TearDown()
    {
        Environment.SetEnvironmentVariable("RA_USERNAME", null);
        Environment.SetEnvironmentVariable("RA_API_KEY", null);
        await _dashboard.DisposeAsync();
    }

    private MainViewModel NewDashboard() => new(_hub, new Tracker(_hub), "http://localhost:4747");

    // As the tracker does after a poll; the dashboard follows on the UI thread.
    private void Publish(UserGameProgress game)
    {
        _hub.PublishGame(game);
        Ui.Flush();
    }

    // ---- Focus navigation (MainViewModelFocusNavigationTests) ------------------------------------------------

    [AvaloniaTest]
    public void AGame_FocusesItsFirstLockedAchievement_OnObsToo()
    {
        UserGameProgress game = Game(1, ("Core", AchievementSetType.Core, 5, 1));
        Publish(game);

        Assert.That(_dashboard.Focus, Is.EqualTo(game.Achievements[1]));
        Assert.That(_dashboard.FocusIndex, Is.EqualTo(0));
        Assert.That(_hub.Focus, Is.EqualTo(game.Achievements[1]));
        Assert.That(_dashboard.SelectedAchievement, Is.EqualTo(game.Achievements[1]), "the focus is the list's highlighted row");
    }

    [AvaloniaTest]
    public void NextAndPrevious_StepByOne_ThroughTheLockedOnes()
    {
        UserGameProgress game = Game(1, ("Core", AchievementSetType.Core, 5, 1));
        Publish(game);

        _dashboard.NextCommand.Execute(null);
        Assert.That(_dashboard.Focus, Is.EqualTo(game.Achievements[2]));
        _dashboard.NextCommand.Execute(null);
        Assert.That(_dashboard.Focus, Is.EqualTo(game.Achievements[3]));
        _dashboard.PreviousCommand.Execute(null);
        Assert.That(_dashboard.Focus, Is.EqualTo(game.Achievements[2]));
        Assert.That(_dashboard.FocusIndex, Is.EqualTo(1));
    }

    [AvaloniaTest]
    public void NextAndPrevious_DoNotWrap_AndAreDisabledAtTheEnds()
    {
        UserGameProgress game = Game(1, ("Core", AchievementSetType.Core, 3, 0));
        Publish(game);

        Assert.That(_dashboard.PreviousCommand.CanExecute(null), Is.False, "at the first");
        Assert.That(_dashboard.NextCommand.CanExecute(null), Is.True);
        _dashboard.PreviousCommand.Execute(null);
        Assert.That(_dashboard.Focus, Is.EqualTo(game.Achievements[0]), "no wrap to the last");

        _dashboard.NextCommand.Execute(null);
        _dashboard.NextCommand.Execute(null);
        Assert.That(_dashboard.NextCommand.CanExecute(null), Is.False, "at the last");
        Assert.That(_dashboard.PreviousCommand.CanExecute(null), Is.True);
        _dashboard.NextCommand.Execute(null);
        Assert.That(_dashboard.Focus, Is.EqualTo(game.Achievements[2]), "no wrap to the first");
    }

    [AvaloniaTest]
    public void Browsing_LeavesObsAlone_UntilSetFocus()
    {
        UserGameProgress game = Game(1, ("Core", AchievementSetType.Core, 4, 0));
        Publish(game);
        List<string> published = Record();

        _dashboard.NextCommand.Execute(null);
        _dashboard.NextCommand.Execute(null);
        Ui.Flush();
        Assert.That(_hub.Focus, Is.EqualTo(game.Achievements[0]), "Prev and Next only browse");
        Assert.That(published, Does.Not.Contain("focus"));

        _dashboard.SetFocusCommand.Execute(null);
        Ui.Flush();
        Assert.That(_hub.Focus, Is.EqualTo(game.Achievements[2]));
        Assert.That(published, Does.Contain("focus"));
        Assert.That(_dashboard.Focus, Is.EqualTo(game.Achievements[2]));
        Assert.That(_dashboard.SelectedAchievement, Is.EqualTo(game.Achievements[2]));
    }

    [AvaloniaTest]
    public void AGameUpdate_KeepsTheBrowsedAchievement_WhileItIsStillLocked()
    {
        Publish(Game(1, ("Core", AchievementSetType.Core, 5, 1)));
        _dashboard.NextCommand.Execute(null);
        _dashboard.NextCommand.Execute(null);
        UserGameProgress update = Game(1, ("Core", AchievementSetType.Core, 5, 1));
        update.EarnedPoints = 99; // new progress: a new instance, as after an unlock elsewhere

        Publish(update);

        Assert.That(_dashboard.Focus, Is.EqualTo(update.Achievements[3]));
        Assert.That(_dashboard.FocusIndex, Is.EqualTo(2), "the index into the new list, not a stale one");
        Assert.That(_dashboard.Focus, Is.SameAs(update.Achievements[3]), "the new progress's instance");
    }

    [AvaloniaTest]
    public void UnlockingTheFocus_MovesTheFocusOn()
    {
        Publish(Game(1, ("Core", AchievementSetType.Core, 4, 0)));

        // The focus (the first) is unlocked; the host refocuses on the next locked one.
        UserGameProgress update = Game(1, ("Core", AchievementSetType.Core, 4, 1));
        Publish(update);

        Assert.That(_hub.Focus, Is.EqualTo(update.Achievements[1]));
        Assert.That(_dashboard.Focus, Is.EqualTo(update.Achievements[1]));
        Assert.That(_dashboard.Locked, Has.Count.EqualTo(3));
        Assert.That((_dashboard.Earned, _dashboard.Total), Is.EqualTo((1, 4)));
    }

    // ---- Sets (MainViewModelMultiSetTests) -------------------------------------------------------------------

    [AvaloniaTest]
    public void AMultiSetGame_ShowsThePicker_WithTheCoreSetChosen()
    {
        Publish(Game(1, ("Core", AchievementSetType.Core, 3, 0), ("Bonus Stars", AchievementSetType.Bonus, 2, 0)));

        Assert.That(_dashboard.HasMultipleSets, Is.True);
        Assert.That(_dashboard.Sets.Select(s => s.Name), Is.EqualTo(new[] { "Core", "Bonus Stars" }));
        Assert.That(_dashboard.SelectedSet!.IsCore, Is.True);
        Assert.That(_dashboard.Achievements, Has.Count.EqualTo(3), "the core set's");
    }

    [AvaloniaTest]
    public void ASingleSetGame_HidesThePicker()
    {
        Publish(Game(1, ("Core", AchievementSetType.Core, 3, 0)));
        Assert.That(_dashboard.HasMultipleSets, Is.False);

        // A v1 game: no set ids at all.
        UserGameProgress legacy = Game(2, ("Core", AchievementSetType.Core, 4, 2));
        legacy.Achievements.ForEach(a => a.SetId = null);
        legacy.AchievementSets.Clear();
        Publish(legacy);

        Assert.That(_dashboard.HasMultipleSets, Is.False);
        Assert.That(_dashboard.GameTitle, Is.EqualTo("Game 2"));
        Assert.That(_dashboard.Achievements, Has.Count.EqualTo(4));
        Assert.That(_dashboard.Focus, Is.EqualTo(legacy.Achievements[2]));
    }

    [AvaloniaTest]
    public void PickingASet_ListsIts_StatsFollow_AndItsFirstLockedIsFocused_OnObsToo()
    {
        UserGameProgress game = Game(1, ("Core", AchievementSetType.Core, 4, 1), ("Bonus Stars", AchievementSetType.Bonus, 3, 2));
        Publish(game);
        Achievement[] bonus = game.Achievements.Skip(4).ToArray();

        _dashboard.SelectedSet = _dashboard.Sets[1];
        Ui.Flush();

        Assert.That(_dashboard.Achievements, Is.EqualTo(new[] { bonus[2], bonus[1], bonus[0] }));
        Assert.That((_dashboard.Earned, _dashboard.Total), Is.EqualTo((2, 3)));
        Assert.That(_dashboard.ProgressText, Is.EqualTo("66.7%"));
        Assert.That(_dashboard.CountText, Is.EqualTo("2 / 3 achievements"));
        Assert.That(_dashboard.Focus, Is.EqualTo(bonus[2]));
        Assert.That(_hub.Focus, Is.EqualTo(bonus[2]));
        Assert.That(_dashboard.SelectedAchievement, Is.EqualTo(bonus[2]));
    }

    [AvaloniaTest]
    public void Next_StopsAtTheEndOfTheChosenSet()
    {
        UserGameProgress game = Game(1, ("Core", AchievementSetType.Core, 3, 0), ("Bonus Stars", AchievementSetType.Bonus, 3, 0));
        Publish(game);

        for (int i = 0; i < 5; i++)
        {
            _dashboard.NextCommand.Execute(null);
        }

        Assert.That(_dashboard.Focus, Is.EqualTo(game.Achievements[2]), "the core set's last, not the bonus set's first");
        Assert.That(_dashboard.NextCommand.CanExecute(null), Is.False);
    }

    [AvaloniaTest]
    public void PickingNoSet_IsIgnored()
    {
        Publish(Game(1, ("Core", AchievementSetType.Core, 3, 0), ("Bonus Stars", AchievementSetType.Bonus, 2, 0)));
        AchievementSet core = _dashboard.SelectedSet!;

        _dashboard.SelectedSet = null;

        Assert.That(_dashboard.SelectedSet, Is.SameAs(core));
    }

    [AvaloniaTest]
    public void TheChosenSet_IsRememberedForTheGame_AndRestored()
    {
        Publish(Game(7, ("Core", AchievementSetType.Core, 3, 0), ("Bonus Stars", AchievementSetType.Bonus, 2, 0)));
        _dashboard.SelectedSet = _dashboard.Sets[1];
        Assert.That((Settings.LastPlayedGameId, Settings.LastSelectedSetName), Is.EqualTo((7L, "Bonus Stars")));

        // The app again, later: the same game comes back.
        _hub = new OverlayHub();
        _dashboard = NewDashboard();
        UserGameProgress again = Game(7, ("Core", AchievementSetType.Core, 3, 0), ("Bonus Stars", AchievementSetType.Bonus, 2, 0));
        Publish(again);

        Assert.That(_dashboard.SelectedSet!.Name, Is.EqualTo("Bonus Stars"));
        Assert.That(_hub.Focus, Is.EqualTo(again.Achievements[3]), "the restored set's first locked one");

        // Another game starts at its core set.
        Publish(Game(8, ("Core", AchievementSetType.Core, 3, 0), ("Bonus Stars", AchievementSetType.Bonus, 2, 0)));
        Assert.That(_dashboard.SelectedSet!.IsCore, Is.True);
        Assert.That(Settings.LastPlayedGameId, Is.EqualTo(8));
    }

    [AvaloniaTest]
    public void AFocusInAnotherSet_SwitchesThePicker_WithoutPushingAnything()
    {
        UserGameProgress game = Game(1, ("Core", AchievementSetType.Core, 3, 0), ("Bonus Stars", AchievementSetType.Bonus, 2, 0));
        Publish(game);
        List<string> published = Record();

        // From the browser control page, say.
        _hub.SetFocus(game.Achievements[4].Id);
        Ui.Flush();

        Assert.That(_dashboard.SelectedSet!.Name, Is.EqualTo("Bonus Stars"));
        Assert.That(_dashboard.Focus, Is.EqualTo(game.Achievements[4]));
        Assert.That(_dashboard.SelectedAchievement, Is.EqualTo(game.Achievements[4]));
        Assert.That(published, Is.EqualTo(new[] { "focus" }), "only the hub's own");
    }

    // ---- The achievement list ---------------------------------------------------------------------------------

    [AvaloniaTest]
    public void TheList_HasTheLockedOnesInOrder_ThenTheUnlockedOnes_NewestFirst()
    {
        UserGameProgress game = Game(1, ("Core", AchievementSetType.Core, 5, 3));

        Publish(game);

        Achievement[] a = game.Achievements.ToArray();
        Assert.That(_dashboard.Achievements, Is.EqualTo(new[] { a[3], a[4], a[2], a[1], a[0] }));
    }

    [AvaloniaTest]
    public void ClickingALockedOne_FocusesIt_OnObsToo()
    {
        UserGameProgress game = Game(1, ("Core", AchievementSetType.Core, 5, 1));
        Publish(game);

        _dashboard.SelectedAchievement = game.Achievements[3];
        Ui.Flush();

        Assert.That(_hub.Focus, Is.EqualTo(game.Achievements[3]));
        Assert.That(_dashboard.Focus, Is.EqualTo(game.Achievements[3]));
        Assert.That(_dashboard.FocusIndex, Is.EqualTo(2));
    }

    [AvaloniaTest]
    public void ClickingAnUnlockedOne_KeepsTheFocus()
    {
        UserGameProgress game = Game(1, ("Core", AchievementSetType.Core, 5, 1));
        Publish(game);

        _dashboard.SelectedAchievement = game.Achievements[0];
        Ui.Flush();

        Assert.That(_hub.Focus, Is.EqualTo(game.Achievements[1]));
        Assert.That(_dashboard.SelectedAchievement, Is.EqualTo(game.Achievements[1]), "the highlight goes back to the focus");
    }

    [AvaloniaTest]
    public void AMasteredSet_SaysSo()
    {
        Publish(Game(1, ("Core", AchievementSetType.Core, 2, 2)));

        Assert.That(_dashboard.IsMastered, Is.True);
        Assert.That(_dashboard.ProgressText, Is.EqualTo("MASTERED!"));
        Assert.That(_dashboard.Focus, Is.Null);
        Assert.That(_dashboard.FocusTitle, Is.EqualTo("No achievement selected"));
        Assert.That(_dashboard.SetFocusCommand.CanExecute(null), Is.False);
    }

    // ---- User, status, sign-in ---------------------------------------------------------------------------------

    [AvaloniaTest]
    public void TheUser_ShowsRankAndPoints_AndNoRankForRankZero()
    {
        _hub.PublishUser(new UserSummary { UserName = "Someone", Rank = 1234, TotalPoints = 12345, TotalTruePoints = 23456 });
        Ui.Flush();
        Assert.That((_dashboard.UserRank, _dashboard.User!.UserName), Is.EqualTo(("#1234", "Someone")));
        Assert.That(_dashboard.UserPoints, Is.EqualTo(12345.ToString("N0")));
        Assert.That(_dashboard.UserTruePoints, Is.EqualTo($"({23456:N0})"));

        _hub.PublishUser(new UserSummary { UserName = "Someone", Rank = 0, TotalPoints = 12346 });
        Ui.Flush();
        Assert.That(_dashboard.UserRank, Is.EqualTo("No Rank"));

        // Same scores, new motto: UserSummary counts those equal, the profile must not.
        _hub.PublishUser(new UserSummary { UserName = "Someone", Rank = 0, TotalPoints = 12346, Motto = "New motto" });
        Ui.Flush();
        Assert.That(_dashboard.User!.Motto, Is.EqualTo("New motto"));
    }

    [AvaloniaTest]
    public void TheStatus_FollowsTheHub_AndIsRedWhileAPollFails()
    {
        _hub.Status = "Checking";
        Ui.Flush();
        Assert.That((_dashboard.Status, _dashboard.StatusFailed), Is.EqualTo(("Checking", false)));

        _hub.PollFailed = true;
        _hub.Status = "RetroAchievements error: refused";
        Ui.Flush();
        Assert.That((_dashboard.Status, _dashboard.StatusFailed), Is.EqualTo(("RetroAchievements error: refused", true)));

        _hub.PollFailed = false;
        Ui.Flush();
        Assert.That(_dashboard.StatusFailed, Is.False);
    }

    [AvaloniaTest]
    public void Start_NeedsAUsernameAndKey_SavesThem_AndStopUndoesIt()
    {
        Assert.That(_dashboard.StartCommand.CanExecute(null), Is.False);
        _dashboard.Username = " Someone ";
        Assert.That(_dashboard.StartCommand.CanExecute(null), Is.False, "no key yet");
        _dashboard.ApiKey = "a-key";
        Assert.That(_dashboard.StartCommand.CanExecute(null), Is.True);

        _dashboard.StartCommand.Execute(null);

        Assert.That((Settings.Username, SettingsService.Instance.GetApiKey()), Is.EqualTo(("Someone", "a-key")));
        Assert.That(Settings.EncryptedApiKey, Is.Not.Empty.And.Not.Contains("a-key"));
        Assert.That(_dashboard.IsPolling, Is.True);
        Assert.That(_dashboard.StartCommand.CanExecute(null), Is.False);
        Assert.That(_dashboard.StopCommand.CanExecute(null), Is.True);

        _dashboard.StopCommand.Execute(null);
        Assert.That(_dashboard.IsPolling, Is.False);
        Assert.That(_dashboard.StartCommand.CanExecute(null), Is.True);
    }

    [AvaloniaTest]
    public void EnvironmentCredentials_Win_AndAreNeverSaved()
    {
        Settings.Username = "Saved";
        Environment.SetEnvironmentVariable("RA_USERNAME", "FromEnvironment");
        Environment.SetEnvironmentVariable("RA_API_KEY", "env-key");
        MainViewModel dashboard = NewDashboard();

        Assert.That((dashboard.Username, dashboard.ApiKey), Is.EqualTo(("FromEnvironment", "env-key")));
        dashboard.StartCommand.Execute(null);
        Assert.That((Settings.Username, Settings.EncryptedApiKey), Is.EqualTo(("Saved", "")));
    }

    [AvaloniaTest]
    public void TestAlerts_GoOutThroughTheHub()
    {
        Publish(Game(1, ("Core", AchievementSetType.Core, 3, 1)));
        List<string> published = Record();

        _dashboard.TestUnlockCommand.Execute(null);
        _dashboard.TestMasteryCommand.Execute(null);

        Assert.That(published, Is.EqualTo(new[] { "unlock", "mastery" }));
    }

    [AvaloniaTest]
    public void ThePages_AreListedWithTheHostsAddress()
    {
        Assert.That(_dashboard.Pages.Select(p => p.Url), Has.Member("http://localhost:4747/focus.html"));
        Assert.That(_dashboard.Pages.Select(p => p.Name), Is.EqualTo(new[]
        {
            "Alerts", "Game Progress", "Focus", "Achievement List", "Recent Unlocks", "User Info", "Related Media",
        }));
    }

    [AvaloniaTest]
    public async Task APortInUse_IsReported_NotWorkedAround()
    {
        TcpListener taken = new(IPAddress.Loopback, 0);
        taken.Start();
        try
        {
            string url = "http://127.0.0.1:" + ((IPEndPoint)taken.LocalEndpoint).Port;
            await using MainViewModel dashboard = await MainViewModel.StartAsync(new[] { "--urls", url });
            Ui.Flush();

            Assert.That(dashboard.Status, Does.Contain("can't be served"));
            Assert.That(dashboard.StatusFailed, Is.True);
            Assert.That(dashboard.Pages[0].Url, Is.EqualTo(url + "/alerts.html"), "the port asked for, not another");
            dashboard.Username = "Someone";
            dashboard.ApiKey = "a-key";
            Assert.That(dashboard.StartCommand.CanExecute(null), Is.False);
        }
        finally
        {
            taken.Stop();
        }
    }

    // ---- Helpers ---------------------------------------------------------------------------------------------

    // What the hub publishes from now on (its event types).
    private List<string> Record()
    {
        List<string> types = new();
        _hub.Changed += (_, type) =>
        {
            if (type != "status")
            {
                types.Add(type);
            }
        };
        return types;
    }

    /// <summary>
    /// A game's progress as the tracker gets it: its sets in order, each with <c>Earned</c> of its first
    /// achievements unlocked (each an hour after the one before). Ids are stable, so the same call twice gives
    /// the same game, as a later poll does.
    /// </summary>
    private static UserGameProgress Game(long id, params (string Name, AchievementSetType Type, int Count, int Earned)[] sets)
    {
        UserGameProgress game = new()
        {
            GameId = id,
            GameTitle = "Game " + id,
            ConsoleName = "SNES/Super Famicom",
            BadgeUri = $"{FakeRa.Media}/Images/{id:D6}.png",
        };
        int achievementId = (int)id * 100;
        long setId = id * 10;
        foreach ((string name, AchievementSetType type, int count, int earned) in sets)
        {
            setId++;
            game.AchievementSets.Add(new AchievementSetProgress
            {
                SetId = setId, SetName = name, SetType = type, TotalAchievements = count, EarnedAchievements = earned,
            });
            for (int i = 0; i < count; i++)
            {
                achievementId++;
                game.Achievements.Add(new Achievement
                {
                    Id = achievementId,
                    Title = $"{name} {i + 1}",
                    Description = $"Do thing {i + 1}",
                    Points = 5,
                    BadgeUri = $"{FakeRa.Media}/Badge/{achievementId:D5}.png",
                    DisplayOrder = i + 1,
                    SetId = setId,
                    SetName = name,
                    SetType = type,
                    DateEarned = i < earned ? Earlier.AddHours(i) : null,
                });
            }
        }
        return game;
    }
}
