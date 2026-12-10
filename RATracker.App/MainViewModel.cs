using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using RATracker.Core.Localization;
using RATracker.Models;
using RATracker.Overlays;
using RATracker.WPF.Http;
using RATracker.WPF.Services;

namespace RATracker.App;

/// <summary>An overlay page for an OBS Browser source: its URL and the source size it is made for.</summary>
public sealed record OverlayPage(string Name, string Url, string Size);

/// <summary>
/// The dashboard. It shows what the overlay hub has (the same game, user and focus the OBS pages get), and its
/// actions go through the hub, so OBS sees them too.
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IAsyncDisposable
{
    // As the control page (wwwroot/index.html) lists them.
    private static readonly (string Name, string Path, string Size)[] OverlayPages =
    {
        ("Alerts", "/alerts.html", "800 × 200"),
        ("Game Progress", "/progress.html", "600 × 280"),
        ("Focus", "/focus.html", "1400 × 350"),
        ("Achievement List", "/achievements.html", "640 × 488"),
        ("Recent Unlocks", "/recent.html", "450 × 500"),
        ("User Info", "/user.html", "400 × 200"),
        ("Related Media", "/media.html", "640 × 480"),
        ("Game Info", "/gameinfo.html", "500 × 320"),
    };

    private readonly OverlayHub _hub;
    private readonly Tracker _tracker;
    private readonly string? _hostError;
    private readonly SettingsService _settings = SettingsService.Instance;
    private WebApplication? _host;
    private UserGameProgress? _progress;
    private AchievementSet? _selectedSet;
    private Achievement? _focus;
    private int _focusIndex = -1;
    private Achievement? _selectedAchievement;
    private List<Achievement> _locked = new();
    private string? _listSet; // the set the Achievement List was last told to show

    /// <param name="hub">The overlay host's hub.</param>
    /// <param name="tracker">The overlay host's tracker, stopped until Start.</param>
    /// <param name="address">Where the host serves the pages, e.g. http://localhost:4747.</param>
    /// <param name="hostError">Why the host could not start, shown instead of the hub's status.</param>
    public MainViewModel(OverlayHub hub, Tracker tracker, string address, string? hostError = null)
    {
        _hub = hub;
        _tracker = tracker;
        _hostError = hostError;
        // Environment credentials win, as in the host, and are never saved.
        Username = EnvironmentCredentials.GetUsername() ?? _settings.Settings.Username;
        ApiKey = EnvironmentCredentials.GetApiKey() ?? _settings.GetApiKey();
        Pages = OverlayPages.Select(p => new OverlayPage(p.Name, address.TrimEnd('/') + p.Path, p.Size)).ToList();
        OverlaySettings = OverlaySettingsPage.All(_settings.Settings, name => Pages.Single(p => p.Name == name), hub, OnOverlaySettingChanged);
        General = new GeneralSettings(_settings, () => ApiKey, OnLanguageChanged);

        hub.Changed += OnHubChanged;
        SyncStatus();
        SyncUser();
        SyncGame();
    }

    /// <summary>
    /// Builds and starts the overlay host in this process, on http://localhost:4747 unless <paramref name="args"/>
    /// say otherwise with --urls. Its tracker polls only after Start. A taken port is reported in the status,
    /// not worked around: the URLs in OBS name the port.
    /// </summary>
    public static async Task<MainViewModel> StartAsync(string[] args)
    {
        WebApplication host = OverlayApp.Build(args);
        OverlayHub hub = host.Services.GetRequiredService<OverlayHub>();
        Tracker tracker = host.Services.GetRequiredService<Tracker>();
        tracker.Stop();
        MainViewModel dashboard;
        try
        {
            // On the thread pool: BackgroundService starts its loop on the calling thread's context.
            await Task.Run(() => host.StartAsync());
            dashboard = new MainViewModel(hub, tracker, host.Urls.First());
        }
        catch (IOException e)
        {
            dashboard = new MainViewModel(hub, tracker, host.Configuration["urls"] ?? "http://localhost:4747",
                $"The OBS pages can't be served: {e.Message} Close the program using that port (another RA Tracker?) and restart this one.");
        }
        dashboard._host = host;

        // As the WPF app's AutoStart: with a username and key at hand (saved, or from the environment).
        if (dashboard.General.AutoStart && dashboard.CanStart)
        {
            dashboard.StartCommand.Execute(null);
        }
        return dashboard;
    }

    public async ValueTask DisposeAsync()
    {
        _hub.Changed -= OnHubChanged;
        if (_host != null)
        {
            // OBS keeps /events open, so stop without waiting for those requests to end.
            using CancellationTokenSource soon = new(TimeSpan.FromSeconds(2));
            await _host.StopAsync(soon.Token);
            await _host.DisposeAsync();
        }
        _settings.Flush();
    }

    // The hub changes on the tracker's thread (or a web request's); the dashboard follows on the UI thread,
    // reading the hub's state as it is by then.
    private void OnHubChanged(object? sender, string type) => Dispatcher.UIThread.Post(() =>
    {
        switch (type)
        {
            case "status": SyncStatus(); break;
            case "user": SyncUser(); break;
            case "game": SyncGame(); break;
            case "focus": SyncFocus(); break;
            case "settings": Alerts.Refresh(); break; // the layout editor moved the panel or a video
        }
    });

    // ---- Login bar and status strip ---------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private string _username = "";

    /// <summary>The Web API key, saved encrypted (the OS keychain holds the key to it) when Start is pressed.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    private string _apiKey = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand), nameof(StopCommand), nameof(SignInCommand))]
    [NotifyPropertyChangedFor(nameof(CanEditUsername), nameof(CanEditApiKey), nameof(ShowFindKeyLink))]
    private bool _isPolling;

    // Environment credentials win and are never saved, so their boxes can't be edited.
    public bool UsernameFromEnvironment { get; } = EnvironmentCredentials.GetUsername() != null;

    public bool ApiKeyFromEnvironment { get; } = EnvironmentCredentials.GetApiKey() != null;

    public bool CanEditUsername => !IsPolling && !UsernameFromEnvironment;

    public bool CanEditApiKey => !IsPolling && !ApiKeyFromEnvironment;

    /// <summary>Says where the credentials come from when an environment variable sets them; else null.</summary>
    public string? CredentialsNote => (UsernameFromEnvironment, ApiKeyFromEnvironment) switch
    {
        (true, true) => $"From the {EnvironmentCredentials.UsernameVariable} and {EnvironmentCredentials.ApiKeyVariable} environment variables.",
        (true, false) => $"The username is from the {EnvironmentCredentials.UsernameVariable} environment variable.",
        (false, true) => $"The key is from the {EnvironmentCredentials.ApiKeyVariable} environment variable.",
        _ => null,
    };

    /// <summary>
    /// Opens a browser window with this title: the system's web view, or null when there is none (a Linux without
    /// WebKitGTK). Without one the app offers no sign-in and no guide window. The tests set a fake.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWebView), nameof(ShowFindKeyLink))]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand), nameof(ViewGuideCommand))]
    private Func<string, IBrowserWindow>? _newBrowserWindow = BrowserWindow.IsAvailable ? title => new BrowserWindow(title) : null;

    public bool HasWebView => NewBrowserWindow != null;

    /// <summary>The website's settings page, on its Applications tab, where the Web API key is shown.</summary>
    public Uri KeyPage { get; } = new(RaServer.Site + "/settings?tab=applications");

    /// <summary>The link to <see cref="KeyPage"/> in the user's browser: only without a web view, which signs in instead.</summary>
    public bool ShowFindKeyLink => CanEditApiKey && !HasWebView;

    /// <summary>The sign-in found no key: the window moves the focus to the key box.</summary>
    public event Action? KeyNeeded;

    // What the sign-in says, shown instead of the hub's status until the next Start.
    private (string Text, bool Failed)? _signInStatus;

    /// <summary>The tracker's status; red (<see cref="StatusFailed"/>) when the last poll failed.</summary>
    [ObservableProperty]
    private string _status = "";

    [ObservableProperty]
    private bool _statusFailed;

    private bool CanStart => !IsPolling && _hostError == null && !string.IsNullOrWhiteSpace(Username) && !string.IsNullOrWhiteSpace(ApiKey);

    /// <summary>Saves the username and key and starts tracking.</summary>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private void Start()
    {
        _signInStatus = null;
        SaveCredentials();
        _tracker.Start();
        IsPolling = true;
    }

    // Saved where the tracker reads them, the key encrypted (DPAPI, or the OS keychain's key). The tracker takes
    // environment credentials first, which are never saved.
    private void SaveCredentials()
    {
        if (EnvironmentCredentials.GetUsername() == null)
        {
            _settings.Settings.Username = Username.Trim();
        }
        if (EnvironmentCredentials.GetApiKey() == null)
        {
            _settings.SetApiKey(ApiKey.Trim());
        }
        _settings.SaveSettings();
    }

    private bool CanSignIn => HasWebView && CanEditApiKey;

    /// <summary>
    /// Fills the username and key boxes from the website and saves them: the user signs in there in a window of its own
    /// (<see cref="SiteSignIn"/>), so the app never sees the password.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private async Task SignIn()
    {
        SiteSignIn signIn = new(NewBrowserWindow!("RetroAchievements sign-in"), RaServer.Site, text => ShowSignInStatus(text, false));
        RaAccount? account = await signIn.RunAsync();
        if (account != null)
        {
            if (account.Username.Length > 0 && !UsernameFromEnvironment)
            {
                Username = account.Username; // the account the key belongs to, whatever was typed
            }
            ApiKey = account.ApiKey;
            SaveCredentials();
            ShowSignInStatus(LocalizationService.Get("Status_KeyFilled"), false);
            return;
        }
        ShowSignInStatus(LocalizationService.Get(signIn.Cancelled ? "Status_SignInCancelled" : "Status_ApiKeyScrapeFailed"), !signIn.Cancelled);
        if (!signIn.Cancelled)
        {
            KeyNeeded?.Invoke();
        }
    }

    [RelayCommand(CanExecute = nameof(IsPolling))]
    private void Stop()
    {
        _tracker.Stop();
        IsPolling = false;
    }

    private void SyncStatus()
    {
        Status = _hostError ?? _signInStatus?.Text ?? _hub.Status;
        StatusFailed = _hostError != null || (_signInStatus?.Failed ?? _hub.PollFailed);
    }

    private void ShowSignInStatus(string text, bool failed)
    {
        _signInStatus = (text, failed);
        SyncStatus();
    }

    // ---- User profile -----------------------------------------------------------------------------------------

    private UserSummary? _user;

    // UserSummary.Equals compares only the scores; a new motto or picture must show too.
    public UserSummary? User
    {
        get => _user;
        private set
        {
            if (SetProperty(ref _user, value, ReferenceEqualityComparer.Instance))
            {
                OnPropertyChanged(nameof(UserRank));
                OnPropertyChanged(nameof(UserPoints));
                OnPropertyChanged(nameof(UserTruePoints));
            }
        }
    }

    public string UserRank => User is { Rank: > 0 } user ? "#" + user.Rank : LocalizationService.Get("Dash_NoRank");

    public string UserPoints => (User?.TotalPoints ?? 0).ToString("N0");

    public string UserTruePoints => $"({User?.TotalTruePoints ?? 0:N0})";

    private void SyncUser() => User = _hub.User;

    // ---- Game card and achievement list -----------------------------------------------------------------------

    /// <summary>The game on show, as the core models it: its sets, each in display order.</summary>
    public GameInfo? Game { get; private set; }

    public string GameTitle => Game?.Title ?? LocalizationService.Get("Dash_NoGameLoaded");

    public IReadOnlyList<AchievementSet> Sets { get; private set; } = Array.Empty<AchievementSet>();

    /// <summary>The set picker is shown for a game with more than one set.</summary>
    public bool HasMultipleSets => Sets.Count > 1;

    /// <summary>
    /// The set on show. Picking one remembers it for this game and focuses its first locked achievement,
    /// on OBS too, as the WPF app does.
    /// </summary>
    public AchievementSet? SelectedSet
    {
        get => _selectedSet;
        set
        {
            // The picker sends null while its list is replaced.
            if (value == null || value == _selectedSet)
            {
                return;
            }
            ShowSet(value);
            SaveSet();
            Preview(Locked.FirstOrDefault());
            Push(_focus);
        }
    }

    /// <summary>A subset's own badge when one is picked, else the game's.</summary>
    public string? GameBadge => SelectedSet is { IsCore: false, BadgeUrl.Length: > 0 } set ? set.BadgeUrl : Game?.BadgeUri;

    /// <summary>The set's locked achievements in display order: what Prev and Next browse.</summary>
    public IReadOnlyList<Achievement> Locked => _locked;

    /// <summary>The set's achievements: the locked ones in display order, then the unlocked ones, newest first.</summary>
    public IReadOnlyList<Achievement> Achievements { get; private set; } = Array.Empty<Achievement>();

    public int Earned => Achievements.Count - Locked.Count;

    public int Total => Achievements.Count;

    public double Percent => Total == 0 ? 0 : 100.0 * Earned / Total;

    public bool IsMastered => Total > 0 && Earned == Total;

    public string ProgressText => IsMastered ? "MASTERED!" : $"{Percent:F1}%";

    public string CountText => $"{Earned} / {Total} {LocalizationService.Get("Dash_Achievements")}";

    /// <summary>
    /// The highlighted row of the achievement list: the focus. Clicking a locked achievement focuses it, on OBS too.
    /// </summary>
    public Achievement? SelectedAchievement
    {
        get => _selectedAchievement;
        set
        {
            if (Equals(value, _selectedAchievement))
            {
                return;
            }
            _selectedAchievement = value;
            OnPropertyChanged();
            if (value is { DateEarned: null })
            {
                Preview(value);
                Push(value);
            }
            else if (value != null)
            {
                // An unlocked one can't be the focus; keep the focus highlighted.
                Dispatcher.UIThread.Post(() => SelectRow(_hub.Focus));
            }
        }
    }

    // Every poll publishes the game; only a new game or new progress (an unlock) changes it.
    private void SyncGame()
    {
        UserGameProgress? progress = _hub.Game;
        if (progress == _progress)
        {
            return;
        }
        _progress = progress;
        GameInfo? game = progress == null ? null : AchievementTrackingService.CreateGameInfoFromProgress(progress);
        bool newGame = game?.Id != Game?.Id;
        long? setId = SelectedSet?.Id;
        Achievement? browsed = _focus;

        Game = game;
        Sets = game?.AchievementSets ?? new List<AchievementSet>();
        OnPropertyChanged(nameof(Game));
        OnPropertyChanged(nameof(GameTitle));
        OnPropertyChanged(nameof(GuideUrl));
        OnPropertyChanged(nameof(Sets));
        OnPropertyChanged(nameof(HasMultipleSets));
        AchievementSet? set = newGame ? SavedSet() : Sets.FirstOrDefault(s => s.Id == setId);
        ShowSet(set ?? game?.CoreSet ?? Sets.FirstOrDefault());

        if (newGame)
        {
            // As the WPF app does for a new game: remember it, and focus the first locked achievement of the set
            // on show (the saved one, else the core set).
            SaveSet();
            Preview(Locked.FirstOrDefault());
            Push(_focus);
        }
        else if (Locked.FirstOrDefault(a => a.Equals(browsed)) is { } stillLocked)
        {
            Preview(stillLocked);
        }
        else
        {
            SyncFocus();
        }
    }

    private void ShowSet(AchievementSet? set)
    {
        _selectedSet = set;
        List<Achievement> all = set?.Achievements ?? Game?.Achievements ?? new List<Achievement>();
        _locked = all.Where(a => a.DateEarned == null).ToList();
        Achievements = _locked.Concat(all.Where(a => a.DateEarned != null).OrderByDescending(a => a.DateEarned)).ToList();
        foreach (string property in new[]
        {
            nameof(SelectedSet), nameof(GameBadge), nameof(Locked), nameof(Achievements), nameof(Earned), nameof(Total),
            nameof(Percent), nameof(IsMastered), nameof(ProgressText), nameof(CountText),
        })
        {
            OnPropertyChanged(property);
        }
        SelectRow(_hub.Focus);

        // The Achievement List follows the set on show, as the WPF overlay followed the dashboard's.
        if (ListSet != _listSet)
        {
            PublishSettings();
        }
    }

    /// <summary>What the Achievement List is told to show: a subset's name, or null for the core set.</summary>
    private string? ListSet => SelectedSet is { IsCore: false } set ? set.Name : null;

    // Remembered per game, as the WPF app does (SaveSelectedSetToSettings, TryRestoreSavedSetSelection).
    private void SaveSet()
    {
        if (Game == null)
        {
            return;
        }
        _settings.Settings.LastPlayedGameId = Game.Id;
        _settings.Settings.LastSelectedSetId = SelectedSet?.Id ?? 0;
        _settings.Settings.LastSelectedSetName = SelectedSet?.Name ?? "";
        _settings.ScheduleSave();
    }

    private AchievementSet? SavedSet()
    {
        var saved = _settings.Settings;
        if (!HasMultipleSets || saved.LastPlayedGameId != Game?.Id)
        {
            return null;
        }
        return Sets.FirstOrDefault(s => saved.LastSelectedSetId > 0 && s.Id == saved.LastSelectedSetId)
            ?? Sets.FirstOrDefault(s => saved.LastSelectedSetName.Length > 0 && s.Name.Equals(saved.LastSelectedSetName, StringComparison.OrdinalIgnoreCase));
    }

    private void SelectRow(Achievement? focus)
    {
        _selectedAchievement = Achievements.FirstOrDefault(a => a.Equals(focus));
        OnPropertyChanged(nameof(SelectedAchievement));
    }

    // ---- Focus card -------------------------------------------------------------------------------------------

    /// <summary>The achievement on the focus card: the focus, or one browsed to with Prev and Next.</summary>
    public Achievement? Focus => _focus;

    /// <summary>Where <see cref="Focus"/> is in <see cref="Locked"/>; -1 when it isn't.</summary>
    public int FocusIndex => _focusIndex;

    public string FocusTitle => _focus?.Title ?? LocalizationService.Get("Dash_NoAchievementSelected");

    private bool HasFocus => _focus != null;

    private bool CanGoPrevious => _focusIndex > 0;

    private bool CanGoNext => _focusIndex >= 0 && _focusIndex < Locked.Count - 1;

    /// <summary>Browses back through the set's locked achievements; stops at the first, and leaves OBS alone.</summary>
    [RelayCommand(CanExecute = nameof(CanGoPrevious))]
    private void Previous()
    {
        if (CanGoPrevious)
        {
            Preview(_locked[_focusIndex - 1]);
        }
    }

    /// <summary>Browses on; stops at the last, and leaves OBS alone.</summary>
    [RelayCommand(CanExecute = nameof(CanGoNext))]
    private void Next()
    {
        if (CanGoNext)
        {
            Preview(_locked[_focusIndex + 1]);
        }
    }

    /// <summary>Makes the achievement on the card the focus, on OBS too.</summary>
    [RelayCommand(CanExecute = nameof(HasFocus))]
    private void SetFocus() => Push(_focus);

    private void Preview(Achievement? achievement)
    {
        _focus = achievement;
        _focusIndex = achievement == null ? -1 : _locked.IndexOf(achievement);
        OnPropertyChanged(nameof(Focus));
        OnPropertyChanged(nameof(FocusIndex));
        OnPropertyChanged(nameof(FocusTitle));
        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        SetFocusCommand.NotifyCanExecuteChanged();
    }

    private void Push(Achievement? achievement)
    {
        // Already the focus (a new game's first locked one, which the host focuses itself): nothing to send.
        if (achievement != null && !achievement.Equals(_hub.Focus))
        {
            _hub.SetFocus(achievement.Id);
        }
    }

    // The focus moved: Set Focus or a click here, the browser control page, a new game, or the refocus after
    // the focused achievement was unlocked. The card shows it, in its set.
    private void SyncFocus()
    {
        Achievement? focus = _hub.Focus;
        AchievementSet? home = focus == null ? null : Sets.FirstOrDefault(s => s.Achievements.Contains(focus));
        if (home != null && home != SelectedSet)
        {
            ShowSet(home);
            SaveSet();
        }
        Preview(Locked.FirstOrDefault(a => a.Equals(focus)) ?? focus);
        SelectRow(focus);
    }

    // ---- Guide ----------------------------------------------------------------------------------------------

    private IBrowserWindow? _guide;

    /// <summary>The game's page on RetroAchievements, where its guide is linked; the site's front page with no game.</summary>
    public string GuideUrl => Game is { Id: > 0 } game ? $"{RaServer.Site}/game/{game.Id}" : RaServer.Site;

    /// <summary>The guide in a window of its own, one for all games; "Open in browser" works without a web view.</summary>
    [RelayCommand(CanExecute = nameof(HasWebView))]
    private void ViewGuide()
    {
        if (_guide == null)
        {
            _guide = NewBrowserWindow!("RA Guide");
            _guide.Closed += (_, _) => _guide = null;
        }
        _guide.Show();
        _guide.Navigate(new Uri(GuideUrl));
    }

    // ---- General Settings ---------------------------------------------------------------------------------------

    public GeneralSettings General { get; }

    // The strings built here follow a new language (and its number format); the window's own follow by themselves.
    private void OnLanguageChanged()
    {
        foreach (string property in new[] { nameof(UserRank), nameof(UserPoints), nameof(UserTruePoints), nameof(GameTitle), nameof(ProgressText),
            nameof(CountText), nameof(FocusTitle), nameof(LabelsFolderText) })
        {
            OnPropertyChanged(property);
        }
    }

    // ---- OBS: page URLs, stream labels, test alerts -----------------------------------------------------------

    public IReadOnlyList<OverlayPage> Pages { get; }

    // ---- Overlay Settings ---------------------------------------------------------------------------------------

    /// <summary>A page of settings for each overlay. Changes are saved and reach OBS at once.</summary>
    public IReadOnlyList<OverlaySettingsPage> OverlaySettings { get; }

    /// <summary>The Alerts page's own controls.</summary>
    public AlertsOptions Alerts => OverlaySettings.Select(p => p.Alerts).OfType<AlertsOptions>().Single();

    private void OnOverlaySettingChanged()
    {
        _settings.ScheduleSave();
        PublishSettings();
    }

    private void PublishSettings()
    {
        _listSet = ListSet;
        _hub.PublishSettings(_settings.Settings, _listSet);
    }

    /// <summary>Stream-label text files for OBS Text sources, which the hub writes.</summary>
    public bool LabelsEnabled
    {
        get => _settings.Settings.EnableStreamLabels;
        set
        {
            if (value == LabelsEnabled)
            {
                return;
            }
            _settings.Settings.EnableStreamLabels = value;
            _settings.SaveSettings();
            _hub.EnableLabels(value);
            OnPropertyChanged();
        }
    }

    public string LabelsFolder => StreamLabelService.BasePath;

    public string LabelsFolderText => string.Format(LocalizationService.Get("Dash_LabelsFolder"), LabelsFolder);

    [RelayCommand]
    private void TestUnlock() => _hub.PublishTestUnlock();

    [RelayCommand]
    private void TestMastery() => _hub.PublishTestMastery();
}
