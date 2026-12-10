using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.NUnit;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.VisualTree;
using RATracker.App;
using RATracker.Core.Localization;
using RATracker.Tests.Support;
using RATracker.WPF.Models;
using RATracker.WPF.Services;

namespace RATracker.Tests.Desktop;

/// <summary>
/// The real window, headless, driven with the mouse and keyboard. Its overlay host runs in the test's process
/// on a free port and tracks the fake RetroAchievements over real HTTP; what OBS gets is read from /events.
/// </summary>
[TestFixture, NonParallelizable]
public class DashboardEndToEndTests
{
    private FakeRa _ra = null!;
    private MainViewModel? _dashboard;
    private MainWindow? _window;
    private (string Username, string Key, bool Labels, long Game, long SetId, string SetName) _saved;

    private static AppSettings Settings => SettingsService.Instance.Settings;

    [SetUp]
    public void SetUp()
    {
        _ra = new FakeRa();
        Environment.SetEnvironmentVariable("RATRACKER_RA_SERVER", _ra.Url);
        Environment.SetEnvironmentVariable("RATRACKER_POLL_SECONDS", "1");
        _saved = (Settings.Username, Settings.EncryptedApiKey, Settings.EnableStreamLabels,
            Settings.LastPlayedGameId, Settings.LastSelectedSetId, Settings.LastSelectedSetName);
        // Signed out: the boxes start empty.
        (Settings.Username, Settings.EncryptedApiKey, Settings.EnableStreamLabels) = ("", "", false);
    }

    [TearDown]
    public async Task TearDown()
    {
        _window?.Close();
        if (_dashboard != null)
        {
            await _dashboard.DisposeAsync();
        }
        foreach (string variable in new[] { "RATRACKER_RA_SERVER", "RATRACKER_POLL_SECONDS", "RA_USERNAME", "RA_API_KEY" })
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
        (Settings.Username, Settings.EncryptedApiKey, Settings.EnableStreamLabels,
            Settings.LastPlayedGameId, Settings.LastSelectedSetId, Settings.LastSelectedSetName) = _saved;
        (Settings.UserInfoOverlay, Settings.FocusOverlay, Settings.AlertsOverlay) = (new(), new(), new());
        (Settings.AutoStart, Settings.EnableApiLogging, Settings.Language) = (false, false, "");
        LocalizationService.Instance.SetLanguage("");
        CrashLogger.DiagnosticsEnabled = false;
        SettingsService.Instance.SaveSettings();
        StreamLabelService.Instance.IsEnabled = false;
        try
        {
            Assert.That(_ra.Unrecognised, Is.Empty, "requests the fake RetroAchievements doesn't know");
            Assert.That(Pictures.Refused, Is.Empty, "pictures asked for from anywhere but RetroAchievements' media server");
        }
        finally
        {
            _ra.Dispose();
        }
    }

    [AvaloniaTest]
    public async Task SignIn_Start_PickASet_ClickAnAchievement_AndOverlaysGetTheFocus()
    {
        FakeGame smw = _ra.AddGame(228, "Super Mario World", 4, ("bonus", "Bonus Stars", 3));
        FakeAchievement[] core = smw.Core.Achievements.ToArray();
        FakeAchievement[] bonus = smw.Subsets[0].Achievements.ToArray();
        _ra.Unlock(core[0], atUtc: DateTime.UtcNow.AddDays(-2));

        MainWindow window = await OpenAsync();
        await using EventStream events = await EventStream.OpenAsync(Host);
        TextBlock status = window.Find<TextBlock>("StatusText");
        await Ui.Until(() => status.Text == "Stopped.", "the tracker waiting for Start");
        Assert.That(window.Find<Button>("StartButton").IsEffectivelyEnabled, Is.False, "no username or key yet");
        window.Save("1-signed-out");

        window.Type("UsernameBox", FakeRa.UserName);
        window.Type("ApiKeyBox", FakeRa.ApiKey);
        window.Click("StartButton");

        TextBlock title = window.Find<TextBlock>("GameTitle");
        await Ui.Until(() => title.Text == "Super Mario World", "the game on the dashboard");
        Assert.Multiple(() =>
        {
            Assert.That(window.Find<TextBox>("ApiKeyBox").PasswordChar, Is.Not.EqualTo(default(char)), "the key is masked");
            Assert.That(window.Find<TextBlock>("UserNameText").Text, Is.EqualTo(FakeRa.UserName));
            Assert.That(window.Find<TextBlock>("RankText").Text, Is.EqualTo("#" + _ra.Rank));
            Assert.That(window.Find<TextBlock>("CountText").Text, Is.EqualTo("1 / 4 achievements"));
            Assert.That(window.Find<TextBlock>("ProgressText").Text, Is.EqualTo("25.0%"));
            Assert.That(window.Find<TextBlock>("FocusTitle").Text, Is.EqualTo(core[1].Title), "the first locked one");
            Assert.That(window.Find<ListBox>("AchievementList").ItemCount, Is.EqualTo(4));
            Assert.That(window.Find<Button>("StopButton").IsVisible, Is.True);
            Assert.That(window.Find<TextBox>("UsernameBox").IsEnabled, Is.False, "no edits while tracking");
            Assert.That((Settings.Username, SettingsService.Instance.GetApiKey()), Is.EqualTo((FakeRa.UserName, FakeRa.ApiKey)), "saved on Start");
        });

        // Pick the bonus set, from the drop-down.
        ComboBox picker = window.Find<ComboBox>("SetPicker");
        window.Click(picker);
        Assert.That(picker.IsDropDownOpen, Is.True);
        window.Click(picker.ContainerFromIndex(1)!);

        ListBox list = window.Find<ListBox>("AchievementList");
        Assert.That(list.ItemCount, Is.EqualTo(3), "the bonus set's");
        Assert.That(window.Find<TextBlock>("CountText").Text, Is.EqualTo("0 / 3 achievements"));
        Assert.That(Id(await events.Next("focus", f => Id(f) == bonus[0].Id, "the bonus set's first")), Is.EqualTo(bonus[0].Id));

        // Click its third achievement.
        window.Click(list.ContainerFromIndex(2)!);

        JsonElement focus = await events.Next("focus", f => Id(f) == bonus[2].Id, "the clicked one");
        Assert.That(focus.GetProperty("title").GetString(), Is.EqualTo(bonus[2].Title));
        Assert.That(window.Find<TextBlock>("FocusTitle").Text, Is.EqualTo(bonus[2].Title));
        Assert.That(list.SelectedIndex, Is.EqualTo(2));

        // Badges and the avatar, from RetroAchievements' media server (the loopback stand-in).
        Image badge = window.Find<Image>("FocusBadge");
        await Ui.Until(() => badge.Source != null && window.Find<Image>("Avatar").Source != null, "the pictures");
        Assert.That(Pictures.Requested, Has.Member($"/Badge/{bonus[2].Id:D5}.png").And.Member($"/UserPic/{FakeRa.UserName}.png"));
        window.Save("2-tracking");
    }

    [AvaloniaTest]
    public async Task PrevNext_Browse_AndSetFocus_SendsIt()
    {
        FakeGame game = _ra.AddGame(1, "Core Game", 4);
        FakeAchievement[] core = game.Core.Achievements.ToArray();
        MainWindow window = await SignedInAsync("Core Game");
        await using EventStream events = await EventStream.OpenAsync(Host);
        await events.Next("focus", f => Id(f) == core[0].Id);

        window.Click("NextButton");
        window.Click("NextButton");
        Assert.That(window.Find<TextBlock>("FocusTitle").Text, Is.EqualTo(core[2].Title));
        window.Click("SetFocusButton");

        Assert.That(Id(await events.Next("focus")), Is.EqualTo(core[2].Id), "Prev and Next sent nothing; Set Focus did");
    }

    [AvaloniaTest]
    public async Task Stop_StopsPolling_AndStartResumesIt()
    {
        _ra.AddGame(1, "Core Game", 2);
        MainWindow window = await SignedInAsync("Core Game");

        window.Click("StopButton");
        TextBlock status = window.Find<TextBlock>("StatusText");
        await Ui.Until(() => status.Text == "Stopped.", "the tracker stopped");
        Assert.That(window.Find<TextBlock>("GameTitle").Text, Is.EqualTo("Core Game"), "the game stays");
        int polls = _ra.CallsTo("/player-games?");

        // Three poll intervals (RATRACKER_POLL_SECONDS=1) with no poll. Proving an absence takes waiting.
        await Task.Delay(TimeSpan.FromSeconds(3));
        Assert.That(_ra.CallsTo("/player-games?"), Is.EqualTo(polls), "no polls while stopped");

        window.Click("StartButton");
        await Ui.Until(() => _ra.CallsTo("/player-games?") > polls, "polling again");
    }

    [AvaloniaTest]
    public async Task AFailedPoll_TurnsTheStatusRed_UntilPollsWorkAgain()
    {
        _ra.AddGame(1, "Core Game", 2);
        _ra.RejectKey = true;
        MainWindow window = await OpenAsync();
        TextBlock status = window.Find<TextBlock>("StatusText");
        IBrush? normal = status.Foreground;
        window.Type("UsernameBox", FakeRa.UserName);
        window.Type("ApiKeyBox", FakeRa.ApiKey);
        window.Click("StartButton");

        // The next poll's progress ("Updating user info...") shows in red too, until that poll succeeds.
        await Ui.Until(() => status.Classes.Contains("failed") && status.Text!.StartsWith("RetroAchievements error", StringComparison.Ordinal),
            "the error, in red");
        Assert.That(((ISolidColorBrush)status.Foreground!).Color, Is.EqualTo(Color.Parse("#E43E2C")));
        window.Save("3-poll-failed");

        _ra.RejectKey = false;
        await Ui.Until(() => !status.Classes.Contains("failed"), "the red gone once a poll works");
        Assert.That(status.Foreground, Is.EqualTo(normal));
    }

    [AvaloniaTest]
    public async Task TheLabelsToggle_WritesTheStreamLabelFiles()
    {
        FakeGame game = _ra.AddGame(1, "Core Game", 2);
        MainWindow window = await SignedInAsync("Core Game");
        string gameTitle = Path.Combine(StreamLabelService.BasePath, "game-info", "title.txt");
        string focusTitle = Path.Combine(StreamLabelService.BasePath, "focus", "title.txt");
        if (File.Exists(gameTitle))
        {
            File.Delete(gameTitle);
        }

        window.Click("LabelsToggle");

        Assert.That(Settings.EnableStreamLabels, Is.True, "remembered");
        await Ui.Until(() => File.Exists(gameTitle) && File.ReadAllText(gameTitle).Trim() == "Core Game", "game-info/title.txt");
        Assert.That(File.ReadAllText(focusTitle).Trim(), Is.EqualTo(game.Core.Achievements[0].Title));

        window.Click("LabelsToggle");
        Assert.That(Settings.EnableStreamLabels, Is.False);
    }

    [AvaloniaTest]
    public async Task Copy_PutsAPagesUrlOnTheClipboard()
    {
        MainWindow window = await OpenAsync();
        Control focusRow = window.Find<ItemsControl>("PageList").ContainerFromIndex(2)!;

        window.Click(focusRow.GetVisualDescendants().OfType<Button>().Single());
        Ui.Flush();

        Assert.That(await window.Clipboard!.TryGetTextAsync(), Is.EqualTo(new Uri(Host, "focus.html").ToString()));
    }

    // As the WPF Stop did (ClearAllLabels): a stopped tracker leaves no stale text on stream.
    [AvaloniaTest]
    public async Task Stop_EmptiesTheStreamLabelFiles()
    {
        _ra.AddGame(1, "Core Game", 2);
        MainWindow window = await SignedInAsync("Core Game");
        string gameTitle = Path.Combine(StreamLabelService.BasePath, "game-info", "title.txt");
        string focusTitle = Path.Combine(StreamLabelService.BasePath, "focus", "title.txt");
        window.Click("LabelsToggle");
        await Ui.Until(() => File.Exists(gameTitle) && File.ReadAllText(gameTitle).Trim() == "Core Game", "game-info/title.txt");

        window.Click("StopButton");

        await Ui.Until(() => File.ReadAllText(gameTitle) == "" && File.ReadAllText(focusTitle) == "", "the label files emptied");
        Assert.That(Settings.EnableStreamLabels, Is.True, "the labels stay switched on");
    }

    [AvaloniaTest]
    public async Task EnvironmentCredentials_LockTheirBoxes_AndSaySo()
    {
        Environment.SetEnvironmentVariable("RA_USERNAME", FakeRa.UserName);
        Environment.SetEnvironmentVariable("RA_API_KEY", FakeRa.ApiKey);

        MainWindow window = await OpenAsync();

        Assert.That(window.Find<TextBox>("UsernameBox").IsEnabled, Is.False);
        Assert.That(window.Find<TextBox>("ApiKeyBox").IsEnabled, Is.False);
        TextBlock note = window.Find<TextBlock>("CredentialsNote");
        Assert.That(note.IsEffectivelyVisible, Is.True);
        Assert.That(note.Text, Does.Contain("RA_USERNAME").And.Contain("RA_API_KEY"));
        Assert.That(window.Find<Button>("StartButton").IsEffectivelyEnabled, Is.True, "ready to start");
        window.Save("4-environment-credentials");
    }

    [AvaloniaTest]
    public async Task WithoutEnvironmentCredentials_TheNoteIsHidden()
    {
        MainWindow window = await OpenAsync();

        Assert.That(window.Find<TextBox>("UsernameBox").IsEnabled, Is.True);
        Assert.That(window.Find<TextBlock>("CredentialsNote").IsVisible, Is.False);
    }

    // Each page's URL in full, even the longest (achievements.html), at the window's smallest width.
    [AvaloniaTest]
    public async Task ThePageUrls_FitTheirColumn_AtTheSmallestWindow()
    {
        MainWindow window = await OpenAsync();
        (window.Width, window.Height) = (window.MinWidth, window.MinHeight);
        window.UpdateLayout();

        ItemsControl pages = window.Find<ItemsControl>("PageList");
        for (int i = 0; i < pages.ItemCount; i++)
        {
            SelectableTextBlock url = pages.ContainerFromIndex(i)!.GetVisualDescendants().OfType<SelectableTextBlock>().Single(b => b.Name == "PageUrl");
            Assert.That(url.TextLayout.TextLines.Any(l => l.HasCollapsed), Is.False, url.Text + " is cut short");
        }
        window.Save("5-smallest");
    }

    [AvaloniaTest]
    public async Task AnOverlaySlider_ChangesWhatThePagesGet_AndResetPutsItBack()
    {
        MainWindow window = await OpenAsync();
        await using EventStream events = await EventStream.OpenAsync(Host);
        await events.Next("settings", s => s.GetProperty("user").GetProperty("labelSize").GetDouble() == 18, "the saved settings at start");
        OverlaySettingsPage userInfo = OpenOverlaySettings(window, "User Info");
        Assert.That(Shown<SelectableTextBlock>(window, "SettingsUrl").Text, Is.EqualTo(new Uri(Host, "user.html").ToString()));

        // A click on the track, right of the thumb: the thumb jumps there, to a whole pixel size.
        Slider label = window.GetVisualDescendants().OfType<Slider>().First(s => s.DataContext is SliderOption { Label: "Label font" });
        Track track = label.GetVisualDescendants().OfType<Track>().Single();
        window.Click(track.IncreaseButton!);

        double size = Settings.UserInfoOverlay.LabelSize;
        Assert.That(size, Is.GreaterThan(18).And.LessThanOrEqualTo(36).And.EqualTo(Math.Round(size)).And.EqualTo(label.Value));
        await events.Next("settings", s => s.GetProperty("user").GetProperty("labelSize").GetDouble() == size, "the new label size, live");

        CheckBox ratio = window.GetVisualDescendants().OfType<CheckBox>().First(c => c.DataContext is ToggleOption { Label: "Ratio" });
        window.Click(ratio);
        Assert.That(Settings.UserInfoOverlay.Ratio, Is.False);
        await events.Next("settings", s => !s.GetProperty("user").GetProperty("ratio").GetBoolean(), "the ratio row hidden");
        window.Save("6-overlay-settings");

        window.Click(Shown<Button>(window, "ResetButton"));

        Assert.That((Settings.UserInfoOverlay.LabelSize, Settings.UserInfoOverlay.Ratio), Is.EqualTo((18.0, true)));
        Assert.That((label.Value, ratio.IsChecked), Is.EqualTo((18.0, (bool?)true)), "the controls moved back");
        await events.Next("settings", s => s.GetProperty("user").GetProperty("labelSize").GetDouble() == 18
            && s.GetProperty("user").GetProperty("ratio").GetBoolean(), "the defaults, live");
        Assert.That(userInfo.Page.Name, Is.EqualTo("User Info"));
    }

    [AvaloniaTest]
    public async Task TheAlertsPage_SendsTestAlerts_SubsetsWithTheirSetType_AndMovesThePanel()
    {
        MainWindow window = await OpenAsync();
        await using EventStream events = await EventStream.OpenAsync(Host);
        OpenOverlaySettings(window, "Alerts");
        Assert.That(Shown<Button>(window, "EditLayoutButton").IsVisible, Is.True);

        window.Click(Shown<Button>(window, "AlertTestSubsetUnlock"));
        JsonElement unlock = await events.Next("unlock");
        Assert.That((unlock.GetProperty("title").GetString(), unlock.GetProperty("setType").GetString(), unlock.GetProperty("set").GetString()),
            Is.EqualTo(("Bonus Challenge Complete!", "Bonus", "Bonus")));

        window.Click(Shown<Button>(window, "AlertTestSubsetMastery"));
        JsonElement mastery = await events.Next("mastery");
        Assert.That((mastery.GetProperty("setType").GetString(), mastery.GetProperty("set").GetString()), Is.EqualTo(("Bonus", "Bonus")));

        window.Click(Shown<Button>(window, "AlertTestUnlock"));
        Assert.That((await events.Next("unlock")).GetProperty("setType").GetString(), Is.EqualTo("Core"));
        window.Click(Shown<Button>(window, "AlertTestMastery"));
        Assert.That((await events.Next("mastery")).GetProperty("setType").GetString(), Is.EqualTo("Core"));

        Shown<NumericUpDown>(window, "AlertLeft").Value = 64;
        await events.Next("settings", s => s.GetProperty("alerts").GetProperty("left").GetDouble() == 64, "the panel's new place, live");
        Assert.That(Settings.AlertAchievementLeft, Is.EqualTo(64));
        window.Save("7-alerts-settings");
    }

    // ---- Sign-in, General Settings -------------------------------------------------------------------------------

    [AvaloniaTest]
    public async Task SigningInOnTheSite_FillsAndSavesTheUsernameAndKey_ThenStartTracks()
    {
        _ra.AddGame(1, "Core Game", 2);
        MainWindow window = await OpenAsync();
        FakeBrowser browser = new(_ra.Url) { KeyOnPage = FakeRa.ApiKey, UsernameOnPage = FakeRa.UserName };
        _dashboard!.NewBrowserWindow = _ => browser;
        Ui.Flush();
        Assert.That(window.Find<HyperlinkButton>("FindKeyLink").IsEffectivelyVisible, Is.False, "the sign-in, not the browser");
        window.Save("8-sign-in");

        window.Click("SignInButton");
        await Ui.Until(() => browser.Shown, "the sign-in window shown");
        browser.Load("/"); // the user signs in there
        await Ui.Until(() => window.Find<TextBox>("ApiKeyBox").Text == FakeRa.ApiKey, "the key filled in");
        Assert.That(window.Find<TextBox>("UsernameBox").Text, Is.EqualTo(FakeRa.UserName));
        Assert.That(window.Find<TextBlock>("StatusText").Text, Is.EqualTo(LocalizationService.Get("Status_KeyFilled")));
        Assert.That((Settings.Username, SettingsService.Instance.GetApiKey()), Is.EqualTo((FakeRa.UserName, FakeRa.ApiKey)));

        window.Click("StartButton");

        await Ui.Until(() => window.Find<TextBlock>("GameTitle").Text == "Core Game", "the game, tracked");
        Assert.That(browser.Loaded, Is.EqualTo(new[] { "/login", "/", "/settings?tab=applications" }));
        Assert.That(window.Find<Button>("SignInButton").IsEffectivelyEnabled, Is.False, "not while tracking");
    }

    [AvaloniaTest]
    public async Task ASignInThatFindsNoKey_SaysSoInRed_AndPutsTheCursorInTheKeyBox()
    {
        MainWindow window = await OpenAsync();
        FakeBrowser browser = new(_ra.Url) { KeyOnPage = "" };
        _dashboard!.NewBrowserWindow = _ => browser;
        Ui.Flush();

        window.Click("SignInButton");
        await Ui.Until(() => browser.Shown, "the sign-in window shown");
        browser.Load("/");

        TextBlock status = window.Find<TextBlock>("StatusText");
        await Ui.Until(() => status.Classes.Contains("failed"), "the status, red");
        Assert.That(status.Text, Is.EqualTo(LocalizationService.Get("Status_ApiKeyScrapeFailed")));
        Assert.That(window.Find<TextBox>("ApiKeyBox").IsFocused, Is.True);
        window.Save("9-sign-in-no-key");
    }

    [AvaloniaTest]
    public async Task WithoutAWebView_ThereIsNoSignInOrGuideWindow_ButTheBrowserLinks()
    {
        MainWindow window = await OpenAsync();
        _dashboard!.NewBrowserWindow = null;
        Ui.Flush();

        Assert.Multiple(() =>
        {
            Assert.That(window.Find<Button>("SignInButton").IsEffectivelyVisible, Is.False);
            Assert.That(window.Find<Button>("ViewGuideButton").IsEffectivelyVisible, Is.False);
            Assert.That(window.Find<Button>("OpenGuideButton").IsEffectivelyVisible, Is.True);
            HyperlinkButton link = window.Find<HyperlinkButton>("FindKeyLink");
            Assert.That(link.IsEffectivelyVisible, Is.True);
            Assert.That(link.NavigateUri, Is.EqualTo(new Uri(_ra.Url + "/settings?tab=applications")), "the tab with the key");
        });
        window.Save("10-no-web-view");
    }

    [AvaloniaTest]
    public async Task AutoStart_TracksOnLaunch_WithTheSavedUsernameAndKey()
    {
        _ra.AddGame(1, "Core Game", 2);
        Settings.Username = FakeRa.UserName;
        SettingsService.Instance.SetApiKey(FakeRa.ApiKey);
        Settings.AutoStart = true;

        MainWindow window = await OpenAsync();

        await Ui.Until(() => window.Find<TextBlock>("GameTitle").Text == "Core Game", "the game, with no click");
        Assert.That(window.Find<Button>("StopButton").IsEffectivelyVisible, Is.True);
    }

    [AvaloniaTest]
    public async Task AutoStart_WithoutAKey_Waits()
    {
        Settings.Username = FakeRa.UserName;
        Settings.AutoStart = true;

        MainWindow window = await OpenAsync();

        TextBlock status = window.Find<TextBlock>("StatusText");
        await Ui.Until(() => status.Text == "Stopped.", "the tracker waiting for Start");
        Assert.That(_dashboard!.IsPolling, Is.False);
    }

    [AvaloniaTest]
    public async Task ALanguage_ChangesTheDashboardAtOnce()
    {
        _ra.AddGame(1, "Core Game", 3);
        MainWindow window = await SignedInAsync("Core Game");
        window.Click("GeneralTab");
        ComboBox picker = window.Find<ComboBox>("LanguagePicker");
        Assert.That(picker.SelectedItem, Is.EqualTo(LocalizationService.AvailableLanguages[0]), "the system's language");
        window.Save("11-general-settings");

        picker.SelectedItem = LocalizationService.AvailableLanguages.Single(l => l.Code == "de");
        Ui.Flush();

        Assert.That(Settings.Language, Is.EqualTo("de"));
        Assert.That(window.Find<TabItem>("GeneralTab").Header, Is.EqualTo("Allgemeine Einstellungen"));
        window.Click("DashboardTab");
        Assert.Multiple(() =>
        {
            Assert.That(window.Find<Button>("StopButton").Content, Is.EqualTo("■ Stopp"));
            Assert.That(window.Find<TextBlock>("CountText").Text, Is.EqualTo("0 / 3 Erfolge"));
            Assert.That(window.Find<TextBlock>("ProgressText").Text, Is.EqualTo("0,0%"), "German numbers");
            Assert.That(window.Find<Button>("SetFocusButton").Content, Is.EqualTo("Fokus setzen"));
        });
        window.Save("12-german");
    }

    [AvaloniaTest]
    public async Task ApiLogging_WritesTheDiagnosticLog_FromTheNextStart()
    {
        _ra.AddGame(1, "Core Game", 2);
        foreach (string old in Directory.Exists(CrashLogger.LogDirectory) ? Directory.GetFiles(CrashLogger.LogDirectory, "diag-*.log") : [])
        {
            File.Delete(old);
        }
        MainWindow window = await OpenAsync();
        window.Click("GeneralTab");
        window.Click("ApiLoggingToggle");
        Assert.That(Settings.EnableApiLogging, Is.True);
        window.Click("DashboardTab");

        window.Type("UsernameBox", FakeRa.UserName);
        window.Type("ApiKeyBox", FakeRa.ApiKey);
        window.Click("StartButton");
        await Ui.Until(() => window.Find<TextBlock>("GameTitle").Text == "Core Game", "the game");

        string log = File.ReadAllText(Directory.GetFiles(CrashLogger.LogDirectory, "diag-*.log").Single());
        Assert.That(log, Does.Contain("poll"));
        Assert.That(log, Does.Not.Contain(FakeRa.ApiKey), "the key stays out of a log sent with a bug report");
    }

    // ---- Helpers ---------------------------------------------------------------------------------------------

    // A control of the shown overlay settings page (they are in a template, so not found by name).
    private static T Shown<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name && c.IsEffectivelyVisible);

    // The Overlay Settings tab, on one overlay's page.
    private static OverlaySettingsPage OpenOverlaySettings(MainWindow window, string name)
    {
        window.Click("SettingsTab");
        TabControl tabs = window.Find<TabControl>("OverlaySettingsTabs");
        int index = tabs.Items.Cast<OverlaySettingsPage>().ToList().FindIndex(p => p.Page.Name == name);
        window.Click(tabs.ContainerFromIndex(index)!);
        Assert.That(tabs.SelectedIndex, Is.EqualTo(index));
        return (OverlaySettingsPage)tabs.SelectedItem!;
    }



    // The app as Program.Main starts it, on a free port.
    private async Task<MainWindow> OpenAsync()
    {
        _dashboard = await MainViewModel.StartAsync(new[] { "--urls", "http://127.0.0.1:0" });
        _window = new MainWindow { DataContext = _dashboard };
        _window.Show();
        Ui.Flush();
        return _window;
    }

    private async Task<MainWindow> SignedInAsync(string gameTitle)
    {
        MainWindow window = await OpenAsync();
        window.Type("UsernameBox", FakeRa.UserName);
        window.Type("ApiKeyBox", FakeRa.ApiKey);
        window.Click("StartButton");
        TextBlock title = window.Find<TextBlock>("GameTitle");
        await Ui.Until(() => title.Text == gameTitle, gameTitle + " on the dashboard");
        return window;
    }

    /// <summary>The overlay host's address, as the page URLs give it.</summary>
    private Uri Host => new(new Uri(_dashboard!.Pages[0].Url), "/");

    private static int? Id(JsonElement focus) => focus.ValueKind == JsonValueKind.Object ? focus.GetProperty("id").GetInt32() : null;
}
