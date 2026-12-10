using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;
using Avalonia.Headless.NUnit;
using RATracker.App;
using RATracker.Core.Localization;
using RATracker.Models;
using RATracker.Overlays;
using RATracker.Tests.Support;
using RATracker.WPF.Http;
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
        ResetOverlaySettings();
        _hub = new OverlayHub();
        _dashboard = NewDashboard();
    }

    [TearDown]
    public async Task TearDown()
    {
        Environment.SetEnvironmentVariable("RA_USERNAME", null);
        Environment.SetEnvironmentVariable("RA_API_KEY", null);
        await _dashboard.DisposeAsync();
        ResetOverlaySettings();
    }

    private static void ResetOverlaySettings()
    {
        Settings.AlertsOverlay = new();
        Settings.FocusOverlay = new();
        Settings.UserInfoOverlay = new();
        Settings.GameInfoOverlay = new();
        Settings.GameProgressOverlay = new();
        Settings.RecentUnlocksOverlay = new();
        Settings.AchievementListOverlay = new();
        Settings.RelatedMediaOverlay = new();
        (Settings.RecentUnlocksAutoDetectTimezone, Settings.RecentUnlocksTimezoneId) = (true, "");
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
        Assert.That(PublishedSettings().GetProperty("achievements").GetProperty("set").GetString(), Is.EqualTo("Bonus Stars"),
            "the Achievement List follows the picker");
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
        dashboard.NewBrowserWindow = _ => new FakeBrowser(RaServer.Site);
        Assert.That(dashboard.SignInCommand.CanExecute(null), Is.False, "the key can't be replaced");
        dashboard.StartCommand.Execute(null);
        Assert.That((Settings.Username, Settings.EncryptedApiKey), Is.EqualTo(("Saved", "")));
    }

    // ---- Sign-in (SiteSignInTests has its steps) ------------------------------------------------------------------

    [AvaloniaTest]
    public async Task SignIn_FillsTheUsernameAndKey_AndSavesThem_TheKeyEncrypted()
    {
        FakeBrowser browser = new(RaServer.Site);
        _dashboard.NewBrowserWindow = _ => browser;
        _dashboard.Username = "Typed"; // the account signed in to wins
        Assert.That(_dashboard.StartCommand.CanExecute(null), Is.False, "no key");

        _dashboard.SignInCommand.Execute(null);
        await Ui.Until(() => browser.Shown, "the sign-in window shown");
        Assert.That(_dashboard.SignInCommand.CanExecute(null), Is.False, "one sign-in at a time");
        browser.Load("/"); // the user signs in
        await Ui.Until(() => _dashboard.ApiKey == FakeBrowser.Key, "the key filled in");

        Assert.That(_dashboard.Username, Is.EqualTo(FakeBrowser.User));
        Assert.That((Settings.Username, SettingsService.Instance.GetApiKey()), Is.EqualTo((FakeBrowser.User, FakeBrowser.Key)), "saved at once");
        Assert.That(Settings.EncryptedApiKey, Is.Not.Empty.And.Not.Contains(FakeBrowser.Key));
        Assert.That((_dashboard.Status, _dashboard.StatusFailed), Is.EqualTo((LocalizationService.Get("Status_KeyFilled"), false)));
        Assert.That((browser.IsClosed, _dashboard.IsPolling), Is.EqualTo((true, false)));
        Assert.That(_dashboard.StartCommand.CanExecute(null), Is.True);

        _dashboard.StartCommand.Execute(null);
        Assert.That(_dashboard.SignInCommand.CanExecute(null), Is.False, "not while tracking");
    }

    [AvaloniaTest]
    public async Task APageWithoutTheUsername_KeepsTheTypedOne()
    {
        FakeBrowser browser = new(RaServer.Site) { UsernameOnPage = "" };
        _dashboard.NewBrowserWindow = _ => browser;
        _dashboard.Username = "Typed";

        _dashboard.SignInCommand.Execute(null);
        await Ui.Until(() => browser.Shown, "the sign-in window shown");
        browser.Load("/");
        await Ui.Until(() => _dashboard.ApiKey == FakeBrowser.Key, "the key filled in");

        Assert.That((_dashboard.Username, Settings.Username), Is.EqualTo(("Typed", "Typed")));
    }

    [AvaloniaTest]
    public async Task SignIn_LeavesAUsernameFromTheEnvironment()
    {
        Environment.SetEnvironmentVariable("RA_USERNAME", "FromEnvironment");
        Settings.Username = "Saved";
        MainViewModel dashboard = NewDashboard();
        FakeBrowser browser = new(RaServer.Site);
        dashboard.NewBrowserWindow = _ => browser;

        dashboard.SignInCommand.Execute(null);
        await Ui.Until(() => browser.Shown, "the sign-in window shown");
        browser.Load("/");
        await Ui.Until(() => dashboard.ApiKey == FakeBrowser.Key, "the key filled in");

        Assert.That((dashboard.Username, Settings.Username), Is.EqualTo(("FromEnvironment", "Saved")));
        Assert.That(SettingsService.Instance.GetApiKey(), Is.EqualTo(FakeBrowser.Key));
    }

    [AvaloniaTest]
    public async Task ASignInWithoutAKey_SaysSoInRed_AndAsksForTheKey()
    {
        FakeBrowser browser = new(RaServer.Site) { KeyOnPage = "" };
        _dashboard.NewBrowserWindow = _ => browser;
        _dashboard.Username = "Someone";
        bool asked = false;
        _dashboard.KeyNeeded += () => asked = true;

        _dashboard.SignInCommand.Execute(null);
        await Ui.Until(() => browser.Shown, "the sign-in window shown");
        browser.Load("/");
        await Ui.Until(() => asked, "the key asked for");

        Assert.That((_dashboard.Status, _dashboard.StatusFailed), Is.EqualTo((LocalizationService.Get("Status_ApiKeyScrapeFailed"), true)));
        Assert.That((_dashboard.ApiKey, _dashboard.IsPolling), Is.EqualTo(("", false)));
        Assert.That(_dashboard.SignInCommand.CanExecute(null), Is.True, "to try again");

        // The hub's own status shows again from the next Start.
        _dashboard.ApiKey = "a-key";
        _dashboard.StartCommand.Execute(null);
        _hub.Status = "Checking";
        Ui.Flush();
        Assert.That((_dashboard.Status, _dashboard.StatusFailed), Is.EqualTo(("Checking", false)));
    }

    [AvaloniaTest]
    public async Task ClosingTheSignInWindow_Cancels_WithoutRed()
    {
        FakeBrowser browser = new(RaServer.Site);
        _dashboard.NewBrowserWindow = _ => browser;

        _dashboard.SignInCommand.Execute(null);
        await Ui.Until(() => browser.Shown, "the window shown");
        browser.UserCloses();
        await Ui.Until(() => _dashboard.Status == LocalizationService.Get("Status_SignInCancelled"), "cancelled");

        Assert.That((_dashboard.StatusFailed, _dashboard.ApiKey), Is.EqualTo((false, "")));
    }

    [AvaloniaTest]
    public void WithoutAWebView_ThereIsNoSignInOrGuideWindow_ButTheLinkToTheKey()
    {
        _dashboard.NewBrowserWindow = null;

        Assert.That(_dashboard.HasWebView, Is.False);
        Assert.That(_dashboard.SignInCommand.CanExecute(null), Is.False);
        Assert.That(_dashboard.ViewGuideCommand.CanExecute(null), Is.False);
        Assert.That(_dashboard.KeyPage, Is.EqualTo(new Uri(RaServer.Site + "/settings?tab=applications")), "the link to the key's tab");
    }

    // ---- Guide ------------------------------------------------------------------------------------------------

    [AvaloniaTest]
    public void TheGuide_IsTheGamesPage_InOneWindow()
    {
        List<FakeBrowser> windows = new();
        _dashboard.NewBrowserWindow = _ =>
        {
            windows.Add(new FakeBrowser(RaServer.Site));
            return windows[^1];
        };
        Assert.That(_dashboard.GuideUrl, Is.EqualTo(RaServer.Site), "the site, with no game");

        Publish(Game(228, ("Core", AchievementSetType.Core, 3, 0)));
        Assert.That(_dashboard.GuideUrl, Is.EqualTo(RaServer.Site + "/game/228"));
        _dashboard.ViewGuideCommand.Execute(null);
        Publish(Game(229, ("Core", AchievementSetType.Core, 3, 0)));
        _dashboard.ViewGuideCommand.Execute(null);
        Ui.Flush();

        Assert.That(windows, Has.Count.EqualTo(1));
        Assert.That(windows[0].Shown, Is.True);
        Assert.That(windows[0].Loaded, Is.EqualTo(new[] { "/game/228", "/game/229" }));

        // Closed, the next guide opens a new window.
        windows[0].UserCloses();
        _dashboard.ViewGuideCommand.Execute(null);
        Assert.That(windows, Has.Count.EqualTo(2));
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
            "Alerts", "Game Progress", "Focus", "Achievement List", "Recent Unlocks", "User Info", "Related Media", "Game Info",
        }));
    }

    [AvaloniaTest]
    public void EnvironmentCredentials_LockTheirBoxes_WithANote()
    {
        Assert.That((_dashboard.CanEditUsername, _dashboard.CanEditApiKey, _dashboard.CredentialsNote), Is.EqualTo((true, true, (string?)null)));
        _dashboard.Username = "Someone";
        _dashboard.ApiKey = "a-key";
        _dashboard.StartCommand.Execute(null);
        Assert.That((_dashboard.CanEditUsername, _dashboard.CanEditApiKey), Is.EqualTo((false, false)), "not while tracking");

        Environment.SetEnvironmentVariable("RA_API_KEY", "env-key");
        MainViewModel keyOnly = NewDashboard();
        Assert.That((keyOnly.CanEditUsername, keyOnly.CanEditApiKey), Is.EqualTo((true, false)));
        Assert.That(keyOnly.CredentialsNote, Does.Contain("RA_API_KEY").And.Not.Contain("RA_USERNAME"));

        Environment.SetEnvironmentVariable("RA_USERNAME", "FromEnvironment");
        MainViewModel both = NewDashboard();
        Assert.That((both.CanEditUsername, both.CanEditApiKey), Is.EqualTo((false, false)));
        Assert.That(both.CredentialsNote, Does.Contain("RA_USERNAME").And.Contain("RA_API_KEY"));
    }

    // ---- Overlay Settings -------------------------------------------------------------------------------------

    [AvaloniaTest]
    public void OverlaySettings_HaveAPageForEachOverlay_WithItsUrlAndSize()
    {
        Assert.That(_dashboard.OverlaySettings.Select(p => p.Page.Name), Is.EqualTo(new[]
        {
            "Alerts", "Focus", "User Info", "Game Info", "Game Progress", "Recent Unlocks", "Achievement List", "Related Media",
        }));
        OverlaySettingsPage gameInfo = SettingsPage("Game Info");
        Assert.That((gameInfo.Page.Url, gameInfo.Page.Size), Is.EqualTo(("http://localhost:4747/gameinfo.html", "500 × 320")));
        Assert.That(gameInfo.PreviewUrl, Is.EqualTo("http://localhost:4747/gameinfo.html?preview"));
        Assert.That(gameInfo.Toggles.Select(t => t.Label), Is.EqualTo(new[] { "Badge", "Title", "Console", "Developer", "Publisher", "Genre", "Released" }));
        Assert.That(SettingsPage("Recent Unlocks").TimeZone, Is.Not.Null, "Recent Unlocks has the time zone");
        Assert.That(_dashboard.OverlaySettings.Where(p => p.Alerts != null).Select(p => p.Page.Name), Is.EqualTo(new[] { "Alerts" }));
    }

    // The WPF app's ranges; every default within them (WPF's Focus reset went past them).
    [AvaloniaTest]
    public void EverySlider_StartsAtItsDefault_WithinTheWpfRange()
    {
        // The alert container's sliders go wider than the WPF app's, as the layout editor's panel can.
        Assert.That(SliderRanges("Alerts"), Is.EqualTo(new[]
        {
            ("Width", 0.0, 1920.0, 500.0), ("Height", 0, 1080, 0), ("Padding", 0, 100, 15), ("Container corner", 0, 100, 10),
            ("Badge size", 16, 512, 96), ("Badge corner", 0, 256, 5), ("Content spacing", 0, 100, 15),
        }));
        Assert.That(SliderRanges("Focus"), Is.EqualTo(new[]
        {
            ("Badge size", 50.0, 200.0, 140.0), ("Badge corner", 0, 50, 5), ("Container corner", 0, 30, 8), ("Container margin", 0, 20, 5),
            ("Content spacing", 0, 40, 15), ("Title font", 12, 48, 26), ("Points font", 16, 60, 36), ("Description font", 10, 32, 16),
            ("Line height", 1, 10, 4), ("Line margin", 0, 20, 8),
        }));
        Assert.That(SliderRanges("User Info"), Is.EqualTo(new[] { ("Label font", 10.0, 36.0, 18.0), ("Value font", 12, 48, 24) }));
        Assert.That(SliderRanges("Game Info"), Is.EqualTo(new[]
        {
            ("Badge size", 48.0, 192.0, 96.0), ("Label font", 10, 30, 16), ("Value font", 10, 36, 18), ("Title font", 14, 40, 22),
        }));
        Assert.That(SliderRanges("Game Progress"), Is.EqualTo(new[] { ("Label font", 10.0, 36.0, 18.0), ("Value font", 12, 48, 24) }));
        Assert.That(SliderRanges("Recent Unlocks"), Is.EqualTo(new[]
        {
            ("Badge size", 32.0, 128.0, 64.0), ("Item spacing", 2, 30, 10), ("Title font", 10, 30, 16), ("Date font", 8, 24, 12), ("Points font", 10, 32, 18),
        }));
        Assert.That(SliderRanges("Achievement List"), Is.EqualTo(new[] { ("Badge size", 32.0, 128.0, 64.0), ("Badge spacing", 0, 20, 4) }));
        Assert.That(SliderRanges("Related Media"), Is.EqualTo(new[] { ("Container corner", 0.0, 30.0, 8.0), ("Image corner", 0, 30, 5) }));
        Assert.That(_dashboard.OverlaySettings.SelectMany(p => p.Toggles).Where(t => t.Value == false), Is.Empty, "everything shown");
    }

    [AvaloniaTest]
    public void ChangingASetting_ChangesTheSavedSettings_AndPublishesThem()
    {
        List<string> published = new();
        _hub.Changed += (_, type) => published.Add(type);

        Slider("User Info", "Label font").Value = 30;
        Toggle("Game Progress", "True Points").Value = false;

        Assert.That((Settings.UserInfoOverlay.LabelSize, Settings.GameProgressOverlay.TruePoints), Is.EqualTo((30.0, false)));
        Assert.That(published, Is.EqualTo(new[] { "settings", "settings" }));
        JsonElement settings = PublishedSettings();
        Assert.That(settings.GetProperty("user").GetProperty("labelSize").GetDouble(), Is.EqualTo(30));
        Assert.That(settings.GetProperty("progress").GetProperty("truePoints").GetBoolean(), Is.False);
    }

    [AvaloniaTest]
    public void Reset_RestoresThePagesDefaults_Only()
    {
        Slider("Focus", "Title font").Value = 48;
        Slider("Focus", "Badge corner").Value = 50;
        Toggle("Focus", "Line").Value = false;
        Slider("User Info", "Value font").Value = 40;
        List<string> changed = new();
        Slider("Focus", "Title font").PropertyChanged += (_, e) => changed.Add(e.PropertyName!);

        SettingsPage("Focus").ResetCommand.Execute(null);

        Assert.That(JsonSerializer.Serialize(Settings.FocusOverlay), Is.EqualTo(JsonSerializer.Serialize(new FocusOverlaySettings())));
        Assert.That((Settings.FocusTitleFontSize, Settings.FocusBadgeCornerRadius, Settings.FocusShowLine), Is.EqualTo((26.0, 5.0, true)), "not doubled");
        Assert.That(Slider("Focus", "Title font").Value, Is.EqualTo(26));
        Assert.That(changed, Does.Contain("Value"), "the slider moves back");
        Assert.That(Settings.UserInfoOverlay.ValueSize, Is.EqualTo(40), "another page's settings stay");
        Assert.That(PublishedSettings().GetProperty("focus").GetProperty("titleSize").GetDouble(), Is.EqualTo(26));
    }

    [AvaloniaTest]
    public void Reset_OnRecentUnlocks_GoesBackToTheAutomaticTimeZone()
    {
        OverlaySettingsPage recent = SettingsPage("Recent Unlocks");
        recent.TimeZone!.Automatic = false;
        Assert.That(Settings.RecentUnlocksTimezoneId, Is.EqualTo(TimeZoneInfo.Local.Id), "a zone to start from");
        recent.TimeZone.Zone = recent.TimeZone.Zones.First(z => z.Id != TimeZoneInfo.Local.Id);
        Assert.That(PublishedSettings().GetProperty("recent").GetProperty("timeZone").GetString(),
            Is.EqualTo(OverlayHub.IanaTimeZone(recent.TimeZone.Zone!.Id)));

        recent.ResetCommand.Execute(null);

        Assert.That((Settings.RecentUnlocksAutoDetectTimezone, Settings.RecentUnlocksTimezoneId), Is.EqualTo((true, "")));
        Assert.That((recent.TimeZone.Automatic, recent.TimeZone.Zone), Is.EqualTo((true, (TimeZoneInfo?)null)));
        Assert.That(PublishedSettings().GetProperty("recent").GetProperty("timeZone").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [AvaloniaTest]
    public async Task OverlaySettings_SurviveARestartOfTheViewModel()
    {
        Slider("Achievement List", "Badge size").Value = 100;
        Toggle("Game Info", "Genre").Value = false;
        Slider("Focus", "Points font").Value = 60;

        await _dashboard.DisposeAsync(); // the app closes

        string saved = File.ReadAllText(Path.Combine(SettingsService.DataDirectory, "settings.json"));
        JsonElement file = JsonDocument.Parse(saved).RootElement;
        Assert.That(file.GetProperty("achievementListOverlay").GetProperty("size").GetDouble(), Is.EqualTo(100));
        Assert.That(file.GetProperty("gameInfoOverlay").GetProperty("genre").GetBoolean(), Is.False);
        Assert.That(file.GetProperty("focusPointsFontSize").GetDouble(), Is.EqualTo(60));

        _hub = new OverlayHub();
        _dashboard = NewDashboard();
        Assert.That(Slider("Achievement List", "Badge size").Value, Is.EqualTo(100));
        Assert.That(Toggle("Game Info", "Genre").Value, Is.False);
        Assert.That(PublishedSettings().GetProperty("focus").GetProperty("pointsSize").GetDouble(), Is.EqualTo(60), "the pages get them at start");
    }

    // ---- The Alerts page --------------------------------------------------------------------------------------

    private AlertsOptions Alerts => SettingsPage("Alerts").Alerts!;

    private AlertVideoOptions Video(string name) => Alerts.Videos.Single(v => v.Name == name);

    private JsonElement PublishedAlerts() => PublishedSettings().GetProperty("alerts");

    [AvaloniaTest]
    public void TheAlertsControls_ChangeTheSavedSettings_AndPublishThem()
    {
        List<string> published = new();
        _hub.Changed += (_, type) => published.Add(type);

        Toggle("Alerts", "Mastery alerts").Value = false;
        Slider("Alerts", "Width").Value = 640;
        Slider("Alerts", "Badge size").Value = 64;
        Alerts.BadgePlacement = "Top";
        (Alerts.Left, Alerts.Top) = (100, 40);
        Video("Achievement").X = 300;
        Video("Achievement").Scale = 1.234m;
        Video("Mastery").InTime = 250;
        Video("Mastery").OutDirection = "Right";
        Video("Mastery").Volume = 42.4;

        Assert.That(published, Has.Count.EqualTo(11).And.All.EqualTo("settings"), "one each");
        Assert.Multiple(() =>
        {
            Assert.That((Settings.EnableMasteryAlerts, Settings.AlertNotificationWidth, Settings.AlertBadgeSize, Settings.AlertBadgePlacement),
                Is.EqualTo((false, 640.0, 64.0, "Top")), "the WPF app's keys");
            Assert.That((Settings.AlertAchievementLeft, Settings.AlertAchievementTop), Is.EqualTo((100.0, 40.0)));
            Assert.That((Settings.CustomAchievementX, Settings.CustomAchievementScale), Is.EqualTo((300.0, 1.23)), "the scale in hundredths");
            Assert.That((Settings.CustomMasteryInTime, Settings.CustomMasteryOutDirection), Is.EqualTo((250, "Right")));
            Assert.That(Settings.CustomMasteryVolume, Is.EqualTo(42), "a whole percent");
        });
        JsonElement alerts = PublishedAlerts();
        Assert.Multiple(() =>
        {
            Assert.That(alerts.GetProperty("masteries").GetBoolean(), Is.False);
            Assert.That(alerts.GetProperty("width").GetDouble(), Is.EqualTo(640));
            Assert.That(alerts.GetProperty("badgeSize").GetDouble(), Is.EqualTo(64));
            Assert.That(alerts.GetProperty("badge").GetString(), Is.EqualTo("Top"));
            Assert.That((alerts.GetProperty("left").GetDouble(), alerts.GetProperty("top").GetDouble()), Is.EqualTo((100.0, 40.0)));
            Assert.That(alerts.GetProperty("achievementVideo").GetProperty("x").GetDouble(), Is.EqualTo(300));
            Assert.That(alerts.GetProperty("achievementVideo").GetProperty("scale").GetDouble(), Is.EqualTo(1.23));
            Assert.That(alerts.GetProperty("masteryVideo").GetProperty("inTime").GetInt32(), Is.EqualTo(250));
            Assert.That(alerts.GetProperty("masteryVideo").GetProperty("outDirection").GetString(), Is.EqualTo("Right"));
            Assert.That(alerts.GetProperty("masteryVideo").GetProperty("volume").GetInt32(), Is.EqualTo(42));
        });
    }

    [AvaloniaTest]
    public void Reset_OnAlerts_RestoresTheContainerShape_NotThePlaceTheSwitchesOrTheVideos()
    {
        Slider("Alerts", "Width").Value = 640;
        Slider("Alerts", "Height").Value = 300;
        Slider("Alerts", "Content spacing").Value = 40;
        Alerts.BadgePlacement = "Hidden";
        Toggle("Alerts", "Achievement alerts").Value = false;
        (Alerts.Left, Alerts.Top) = (100, 40);
        Video("Mastery").X = 12;
        List<string> changed = new();
        Alerts.PropertyChanged += (_, e) => changed.Add(e.PropertyName!);

        SettingsPage("Alerts").ResetCommand.Execute(null);

        AlertsOverlaySettings defaults = new();
        Assert.Multiple(() =>
        {
            Assert.That((Settings.AlertNotificationWidth, Settings.AlertNotificationHeight, Settings.AlertContentSpacing, Settings.AlertBadgePlacement),
                Is.EqualTo((defaults.Width, defaults.Height, defaults.Spacing, defaults.Badge)));
            Assert.That((Slider("Alerts", "Width").Value, Alerts.BadgePlacement), Is.EqualTo((500.0, "Left")), "the controls show it");
            Assert.That(changed, Does.Contain(nameof(AlertsOptions.BadgePlacement)));
            Assert.That((Settings.EnableAchievementAlerts, Settings.AlertAchievementLeft, Settings.AlertAchievementTop), Is.EqualTo((false, 100.0, 40.0)), "these stay");
            Assert.That(Settings.CustomMasteryX, Is.EqualTo(12));
            Assert.That(PublishedAlerts().GetProperty("width").GetDouble(), Is.EqualTo(500));
        });
    }

    [AvaloniaTest]
    public async Task AChosenVideo_IsSaved_AndThePagesGetItsUrl_NeverItsPath()
    {
        // The window's file picker sets Path; no dialog runs headless.
        string folder = Directory.CreateDirectory(Path.Combine(SettingsService.DataDirectory, "videos-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        string file = Path.Combine(folder, "my unlock.webm");
        File.WriteAllBytes(file, new byte[] { 0x1a, 0x45, 0xdf, 0xa3 });
        List<string> changed = new();
        Video("Achievement").PropertyChanged += (_, e) => changed.Add(e.PropertyName!);
        Assert.That(Video("Achievement").FileName, Does.StartWith("No video"));

        Video("Achievement").Path = file;

        Assert.That((Video("Achievement").Enabled, Video("Achievement").FileName), Is.EqualTo((true, "my unlock.webm")), "picking switches it on");
        Assert.That(changed, Does.Contain("Enabled").And.Contain("FileName"));
        Assert.That((Settings.CustomAchievementEnabled, Settings.CustomAchievementVideoPath), Is.EqualTo((true, file)));
        JsonElement video = PublishedAlerts().GetProperty("achievementVideo");
        Assert.That(video.GetProperty("src").GetString(), Does.StartWith("/video/achievement?v="));
        Assert.That(PublishedSettings().GetRawText(), Does.Not.Contain("my unlock").And.Not.Contain(folder.Replace("\\", "\\\\")));
        Assert.That(PublishedAlerts().GetProperty("masteryVideo").GetProperty("src").ValueKind, Is.EqualTo(JsonValueKind.Null), "the other kind has none");

        await _dashboard.DisposeAsync(); // the app closes: saved
        JsonElement saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(SettingsService.DataDirectory, "settings.json"))).RootElement;
        Assert.That((saved.GetProperty("customAchievementEnabled").GetBoolean(), saved.GetProperty("customAchievementVideoPath").GetString()), Is.EqualTo((true, file)));

        _hub = new OverlayHub();
        _dashboard = NewDashboard();
        Assert.That(Video("Achievement").FileName, Is.EqualTo("my unlock.webm"));
        Video("Achievement").ClearCommand.Execute(null);
        Assert.That((Settings.CustomAchievementEnabled, Settings.CustomAchievementVideoPath), Is.EqualTo((false, "")));
        Assert.That(PublishedAlerts().GetProperty("achievementVideo").GetProperty("src").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [AvaloniaTest]
    public void TheLayoutEditor_IsThePagesPreview_AndItsMovesShowInTheApp()
    {
        Assert.That(Alerts.EditLayoutUrl, Is.EqualTo("http://localhost:4747/alerts.html?preview&edit"));
        List<string> changed = new();
        Video("Mastery").PropertyChanged += (_, e) => changed.Add(e.PropertyName!);

        // As POST /alerts/layout does.
        Assert.That(_hub.MoveAlert(new AlertLayout(120, 60, null, null, null, null)), Is.True);
        Assert.That(_hub.MoveAlert(new AlertLayout(null, null, "mastery", 30, -5, 2.5)), Is.True);
        Ui.Flush();

        Assert.That((Alerts.Left, Alerts.Top), Is.EqualTo((120m, 60m)));
        Assert.That((Video("Mastery").X, Video("Mastery").Y, Video("Mastery").Scale), Is.EqualTo((30m, -5m, 2.5m)));
        Assert.That(changed, Does.Contain("Scale"), "the boxes show it");
        Assert.That((Settings.AlertAchievementLeft, Settings.CustomMasteryScale), Is.EqualTo((120.0, 2.5)));
    }

    [AvaloniaTest]
    public void TheWpfAppsUpperCaseDirections_ShowByName_AndStayUntilChanged()
    {
        (Settings.CustomAchievementInDirection, Settings.CustomAchievementOutDirection) = ("STATIC", "UP");

        Assert.That((Video("Achievement").InDirection, Video("Achievement").OutDirection), Is.EqualTo(("Static", "Up")));
        Video("Achievement").InDirection = "Static";
        Assert.That(Settings.CustomAchievementInDirection, Is.EqualTo("STATIC"), "the same direction: nothing to save");
        Video("Achievement").InDirection = "Left";
        Assert.That(Settings.CustomAchievementInDirection, Is.EqualTo("Left"));
    }

    [AvaloniaTest]
    public void TheAlertsPagesTestButtons_SendEachTestAlert()
    {
        List<string> types = Record();

        Alerts.TestUnlockCommand.Execute(null);
        Alerts.TestMasteryCommand.Execute(null);
        Alerts.TestSubsetUnlockCommand.Execute(null);
        Alerts.TestSubsetMasteryCommand.Execute(null);

        Assert.That(types, Is.EqualTo(new[] { "unlock", "mastery", "unlock", "mastery" }));
    }

    [AvaloniaTest]
    public void TheAchievementList_IsToldTheSetOnShow()
    {
        Publish(Game(1, ("Core", AchievementSetType.Core, 3, 0), ("Bonus Stars", AchievementSetType.Bonus, 2, 0)));
        Assert.That(PublishedSettings().GetProperty("achievements").GetProperty("set").ValueKind, Is.EqualTo(JsonValueKind.Null), "the core set");

        _dashboard.SelectedSet = _dashboard.Sets[1];
        Assert.That(PublishedSettings().GetProperty("achievements").GetProperty("set").GetString(), Is.EqualTo("Bonus Stars"));

        _dashboard.SelectedSet = _dashboard.Sets[0];
        Assert.That(PublishedSettings().GetProperty("achievements").GetProperty("set").ValueKind, Is.EqualTo(JsonValueKind.Null));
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

    // What the hub publishes from now on (its event types), but the status and the overlay settings.
    private List<string> Record()
    {
        List<string> types = new();
        _hub.Changed += (_, type) =>
        {
            if (type is not ("status" or "settings"))
            {
                types.Add(type);
            }
        };
        return types;
    }

    private OverlaySettingsPage SettingsPage(string page) => _dashboard.OverlaySettings.Single(p => p.Page.Name == page);

    private ToggleOption Toggle(string page, string label) => SettingsPage(page).Toggles.Single(t => t.Label == label);

    private SliderOption Slider(string page, string label) => SettingsPage(page).Sliders.Single(s => s.Label == label);

    private (string, double, double, double)[] SliderRanges(string page) =>
        SettingsPage(page).Sliders.Select(s => (s.Label, s.Minimum, s.Maximum, s.Value)).ToArray();

    // The overlay settings a page that connects now gets.
    private JsonElement PublishedSettings()
    {
        using CancellationTokenSource disconnect = new();
        ChannelReader<string> events = _hub.Subscribe(disconnect.Token);
        try
        {
            while (events.TryRead(out string? message))
            {
                if (message.StartsWith("event: settings\n", StringComparison.Ordinal))
                {
                    return JsonDocument.Parse(message[(message.IndexOf("data: ", StringComparison.Ordinal) + "data: ".Length)..]).RootElement.Clone();
                }
            }
            throw new InvalidOperationException("No settings published");
        }
        finally
        {
            disconnect.Cancel();
        }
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
