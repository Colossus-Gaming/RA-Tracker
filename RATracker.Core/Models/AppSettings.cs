using System.Text.Json.Serialization;

namespace RATracker.WPF.Models;

/// <summary>
/// Application settings model for JSON-based persistence.
/// Stores user preferences, auto-launch flags, and feature settings.
/// </summary>
public class AppSettings
{
    /// <summary>
    /// Gets or sets the RetroAchievements username.
    /// </summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the encrypted API key.
    /// The key is stored in an encrypted/encoded format for basic security.
    /// </summary>
    public string EncryptedApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the encrypted password for session-based login.
    /// Encrypted with DPAPI, same as API key.
    /// </summary>
    public string EncryptedPassword { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets whether to remember the password between sessions.
    /// </summary>
    public bool RememberPassword { get; set; }

    #region Auto-Start and Auto-Launch Settings

    /// <summary>
    /// Gets or sets whether polling should start automatically when the application opens.
    /// </summary>
    public bool AutoStart { get; set; }

    /// <summary>
    /// Gets or sets whether the Focus overlay should auto-launch when polling starts.
    /// </summary>
    public bool AutoLaunchFocus { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the Alerts overlay should auto-launch when polling starts.
    /// </summary>
    public bool AutoLaunchAlerts { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the User Info overlay should auto-launch when polling starts.
    /// </summary>
    public bool AutoLaunchUserInfo { get; set; }

    /// <summary>
    /// Gets or sets whether the Game Info overlay should auto-launch when polling starts.
    /// </summary>
    public bool AutoLaunchGameInfo { get; set; }

    /// <summary>
    /// Gets or sets whether the Game Progress overlay should auto-launch when polling starts.
    /// </summary>
    public bool AutoLaunchGameProgress { get; set; }

    /// <summary>
    /// Gets or sets whether the Recent Unlocks overlay should auto-launch when polling starts.
    /// </summary>
    public bool AutoLaunchRecentUnlocks { get; set; }

    /// <summary>
    /// Gets or sets whether the Achievement List overlay should auto-launch when polling starts.
    /// </summary>
    public bool AutoLaunchAchievementList { get; set; }

    /// <summary>
    /// Gets or sets whether the Related Media overlay should auto-launch when polling starts.
    /// </summary>
    public bool AutoLaunchRelatedMedia { get; set; }

    #endregion

    #region API Feature Flags

    /// <summary>
    /// Gets or sets whether to enable API request logging.
    /// </summary>
    public bool EnableApiLogging { get; set; }

    #endregion

    #region Stream Labels

    /// <summary>
    /// Gets or sets whether stream label file generation is enabled.
    /// When enabled, text files are written to the stream-labels/ directory for OBS integration.
    /// </summary>
    public bool EnableStreamLabels { get; set; }

    #endregion

    #region Refocus Behavior

    /// <summary>
    /// Gets or sets the refocus behavior when the current focus achievement is unlocked.
    /// Stored as string representation of RefocusBehaviorEnum.
    /// </summary>
    public string RefocusBehavior { get; set; } = "GO_TO_NEXT";

    #endregion

    #region Recent Unlocks Settings

    /// <summary>
    /// Gets or sets whether to auto-detect the timezone for the Recent Unlocks overlay.
    /// When true, uses the system's local timezone.
    /// </summary>
    public bool RecentUnlocksAutoDetectTimezone { get; set; } = true;

    /// <summary>
    /// Gets or sets the timezone ID for the Recent Unlocks overlay.
    /// Only used when AutoDetectTimezone is false.
    /// Stored as a TimeZoneInfo.Id string.
    /// </summary>
    public string RecentUnlocksTimezoneId { get; set; } = string.Empty;

    #endregion

    #region Focus Overlay Settings

    /// <summary>
    /// Gets or sets the Focus overlay window width.
    /// </summary>
    public double FocusWindowWidth { get; set; } = 700;

    /// <summary>
    /// Gets or sets the Focus overlay window height.
    /// </summary>
    public double FocusWindowHeight { get; set; } = 175;

    // The focus page's look lives in FocusOverlay; these keys keep the settings.json the WPF app reads and writes.

    public double FocusBadgeSize { get => FocusOverlay.BadgeSize; set => FocusOverlay.BadgeSize = value; }
    public double FocusBadgeCornerRadius { get => FocusOverlay.BadgeRadius; set => FocusOverlay.BadgeRadius = value; }
    public double FocusContainerCornerRadius { get => FocusOverlay.Radius; set => FocusOverlay.Radius = value; }
    public double FocusContainerMargin { get => FocusOverlay.Margin; set => FocusOverlay.Margin = value; }
    public double FocusContentSpacing { get => FocusOverlay.Spacing; set => FocusOverlay.Spacing = value; }
    public bool FocusShowBadge { get => FocusOverlay.Badge; set => FocusOverlay.Badge = value; }
    public bool FocusShowTitle { get => FocusOverlay.Title; set => FocusOverlay.Title = value; }
    public bool FocusShowLine { get => FocusOverlay.Line; set => FocusOverlay.Line = value; }
    public bool FocusShowPoints { get => FocusOverlay.Points; set => FocusOverlay.Points = value; }
    public bool FocusShowDescription { get => FocusOverlay.Description; set => FocusOverlay.Description = value; }
    public double FocusTitleFontSize { get => FocusOverlay.TitleSize; set => FocusOverlay.TitleSize = value; }
    public double FocusPointsFontSize { get => FocusOverlay.PointsSize; set => FocusOverlay.PointsSize = value; }
    public double FocusDescriptionFontSize { get => FocusOverlay.DescriptionSize; set => FocusOverlay.DescriptionSize = value; }

    /// <summary>
    /// Gets or sets the mastery info font size in the Focus overlay (WPF only: the browser page shows no mastery).
    /// </summary>
    public double FocusMasteryFontSize { get; set; } = 20;

    public double FocusLineHeight { get => FocusOverlay.LineHeight; set => FocusOverlay.LineHeight = value; }
    public double FocusLineMargin { get => FocusOverlay.LineMargin; set => FocusOverlay.LineMargin = value; }

    #endregion

    #region Overlay Pages

    // One object per overlay page (see OverlaySettings.cs). A settings.json from before these existed has none of
    // their sections and gets the defaults.

    /// <summary>focus.html. Saved in the Focus* keys above, not as a section of its own.</summary>
    [JsonIgnore]
    public FocusOverlaySettings FocusOverlay { get; set; } = new();

    public UserInfoOverlaySettings UserInfoOverlay { get; set; } = new();

    public GameInfoOverlaySettings GameInfoOverlay { get; set; } = new();

    public GameProgressOverlaySettings GameProgressOverlay { get; set; } = new();

    /// <summary>recent.html; its time zone is RecentUnlocksAutoDetectTimezone and RecentUnlocksTimezoneId.</summary>
    public RecentUnlocksOverlaySettings RecentUnlocksOverlay { get; set; } = new();

    public AchievementListOverlaySettings AchievementListOverlay { get; set; } = new();

    public RelatedMediaOverlaySettings RelatedMediaOverlay { get; set; } = new();

    #endregion

    #region Game and Set Selection

    /// <summary>
    /// Gets or sets the last played game ID for restoring state on restart.
    /// </summary>
    public long LastPlayedGameId { get; set; }

    /// <summary>
    /// Gets or sets the last selected achievement set ID.
    /// Used to restore the selected set when returning to a previously played game.
    /// </summary>
    public long LastSelectedSetId { get; set; }

    /// <summary>
    /// Gets or sets the last selected achievement set name.
    /// Used as a fallback when set ID is not available.
    /// </summary>
    public string LastSelectedSetName { get; set; } = string.Empty;

    #endregion

    #region Position Mode


    #endregion

    #region Window Positions

    /// <summary>
    /// Gets or sets the main window X position.
    /// </summary>
    public double? MainWindowX { get; set; }

    /// <summary>
    /// Gets or sets the main window Y position.
    /// </summary>
    public double? MainWindowY { get; set; }

    /// <summary>
    /// Gets or sets the Focus overlay X position.
    /// </summary>
    public double? FocusOverlayX { get; set; }

    /// <summary>
    /// Gets or sets the Focus overlay Y position.
    /// </summary>
    public double? FocusOverlayY { get; set; }

    /// <summary>
    /// Gets or sets the Alerts overlay X position.
    /// </summary>
    public double? AlertsOverlayX { get; set; }

    /// <summary>
    /// Gets or sets the Alerts overlay Y position.
    /// </summary>
    public double? AlertsOverlayY { get; set; }

    /// <summary>
    /// Two-letter UI language code (for example "de"). Empty means follow the operating system.
    /// Only affects the application's own text — achievement names come from RetroAchievements and
    /// are always English.
    /// </summary>
    public string Language { get; set; } = string.Empty;

    #region Updates

    /// <summary>
    /// Gets or sets whether the app checks GitHub Releases for updates on startup. Updates are only
    /// ever staged and applied on exit — never mid-session.
    /// </summary>
    public bool AutoUpdateEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets whether pre-release builds are offered. Testers turn this on to receive test
    /// builds; everyone else stays on stable releases.
    /// </summary>
    public bool UpdateToPrereleases { get; set; }

    #endregion

    #region Alerts

    /// <summary>alerts.html. Saved in the Alert*, Custom* and Enable*Alerts keys below, not as a section of its own.</summary>
    [JsonIgnore]
    public AlertsOverlaySettings AlertsOverlay { get; set; } = new();

    /// <summary>
    /// The WPF Alerts window's size. Kept for the WPF app; the browser page has none (OBS sets the source's size).
    /// </summary>
    public double AlertsWindowWidth { get; set; } = 550;

    public double AlertsWindowHeight { get; set; } = 250;

    // The alerts page's look lives in AlertsOverlay; these keys keep the settings.json the WPF app reads and writes.
    // Enable*Alerts are new: the WPF app's switches were never saved (nor used).

    public bool EnableAchievementAlerts { get => AlertsOverlay.Unlocks; set => AlertsOverlay.Unlocks = value; }
    public bool EnableMasteryAlerts { get => AlertsOverlay.Masteries; set => AlertsOverlay.Masteries = value; }
    public double AlertAchievementLeft { get => AlertsOverlay.Left; set => AlertsOverlay.Left = value; }
    public double AlertAchievementTop { get => AlertsOverlay.Top; set => AlertsOverlay.Top = value; }
    public double AlertNotificationWidth { get => AlertsOverlay.Width; set => AlertsOverlay.Width = value; }
    public double AlertNotificationHeight { get => AlertsOverlay.Height; set => AlertsOverlay.Height = value; }
    public double AlertContainerPadding { get => AlertsOverlay.Padding; set => AlertsOverlay.Padding = value; }
    public double AlertContainerCornerRadius { get => AlertsOverlay.Radius; set => AlertsOverlay.Radius = value; }
    public string AlertBadgePlacement { get => AlertsOverlay.Badge; set => AlertsOverlay.Badge = value; }
    public double AlertBadgeSize { get => AlertsOverlay.BadgeSize; set => AlertsOverlay.BadgeSize = value; }
    public double AlertBadgeCornerRadius { get => AlertsOverlay.BadgeRadius; set => AlertsOverlay.BadgeRadius = value; }
    public double AlertContentSpacing { get => AlertsOverlay.Spacing; set => AlertsOverlay.Spacing = value; }

    public bool CustomAchievementEnabled { get => AlertsOverlay.AchievementVideo.Enabled; set => AlertsOverlay.AchievementVideo.Enabled = value; }
    public string CustomAchievementVideoPath { get => AlertsOverlay.AchievementVideo.Path; set => AlertsOverlay.AchievementVideo.Path = value; }
    public double CustomAchievementX { get => AlertsOverlay.AchievementVideo.X; set => AlertsOverlay.AchievementVideo.X = value; }
    public double CustomAchievementY { get => AlertsOverlay.AchievementVideo.Y; set => AlertsOverlay.AchievementVideo.Y = value; }
    public double CustomAchievementScale { get => AlertsOverlay.AchievementVideo.Scale; set => AlertsOverlay.AchievementVideo.Scale = value; }
    public int CustomAchievementInTime { get => AlertsOverlay.AchievementVideo.InTime; set => AlertsOverlay.AchievementVideo.InTime = value; }
    public int CustomAchievementOutTime { get => AlertsOverlay.AchievementVideo.OutTime; set => AlertsOverlay.AchievementVideo.OutTime = value; }
    public int CustomAchievementInSpeed { get => AlertsOverlay.AchievementVideo.InSpeed; set => AlertsOverlay.AchievementVideo.InSpeed = value; }
    public int CustomAchievementOutSpeed { get => AlertsOverlay.AchievementVideo.OutSpeed; set => AlertsOverlay.AchievementVideo.OutSpeed = value; }
    public string CustomAchievementInDirection { get => AlertsOverlay.AchievementVideo.InDirection; set => AlertsOverlay.AchievementVideo.InDirection = value; }
    public string CustomAchievementOutDirection { get => AlertsOverlay.AchievementVideo.OutDirection; set => AlertsOverlay.AchievementVideo.OutDirection = value; }
    public int CustomAchievementVolume { get => AlertsOverlay.AchievementVideo.Volume; set => AlertsOverlay.AchievementVideo.Volume = value; }

    public bool CustomMasteryEnabled { get => AlertsOverlay.MasteryVideo.Enabled; set => AlertsOverlay.MasteryVideo.Enabled = value; }
    public string CustomMasteryVideoPath { get => AlertsOverlay.MasteryVideo.Path; set => AlertsOverlay.MasteryVideo.Path = value; }
    public double CustomMasteryX { get => AlertsOverlay.MasteryVideo.X; set => AlertsOverlay.MasteryVideo.X = value; }
    public double CustomMasteryY { get => AlertsOverlay.MasteryVideo.Y; set => AlertsOverlay.MasteryVideo.Y = value; }
    public double CustomMasteryScale { get => AlertsOverlay.MasteryVideo.Scale; set => AlertsOverlay.MasteryVideo.Scale = value; }
    public int CustomMasteryInTime { get => AlertsOverlay.MasteryVideo.InTime; set => AlertsOverlay.MasteryVideo.InTime = value; }
    public int CustomMasteryOutTime { get => AlertsOverlay.MasteryVideo.OutTime; set => AlertsOverlay.MasteryVideo.OutTime = value; }
    public int CustomMasteryInSpeed { get => AlertsOverlay.MasteryVideo.InSpeed; set => AlertsOverlay.MasteryVideo.InSpeed = value; }
    public int CustomMasteryOutSpeed { get => AlertsOverlay.MasteryVideo.OutSpeed; set => AlertsOverlay.MasteryVideo.OutSpeed = value; }
    public string CustomMasteryInDirection { get => AlertsOverlay.MasteryVideo.InDirection; set => AlertsOverlay.MasteryVideo.InDirection = value; }
    public string CustomMasteryOutDirection { get => AlertsOverlay.MasteryVideo.OutDirection; set => AlertsOverlay.MasteryVideo.OutDirection = value; }
    public int CustomMasteryVolume { get => AlertsOverlay.MasteryVideo.Volume; set => AlertsOverlay.MasteryVideo.Volume = value; }

    #endregion

    /// <summary>
    /// Gets or sets the User Info overlay X position.
    /// </summary>
    public double? UserInfoOverlayX { get; set; }

    /// <summary>
    /// Gets or sets the User Info overlay Y position.
    /// </summary>
    public double? UserInfoOverlayY { get; set; }

    /// <summary>
    /// Gets or sets the Game Info overlay X position.
    /// </summary>
    public double? GameInfoOverlayX { get; set; }

    /// <summary>
    /// Gets or sets the Game Info overlay Y position.
    /// </summary>
    public double? GameInfoOverlayY { get; set; }

    /// <summary>
    /// Gets or sets the Game Progress overlay X position.
    /// </summary>
    public double? GameProgressOverlayX { get; set; }

    /// <summary>
    /// Gets or sets the Game Progress overlay Y position.
    /// </summary>
    public double? GameProgressOverlayY { get; set; }

    /// <summary>
    /// Gets or sets the Recent Unlocks overlay X position.
    /// </summary>
    public double? RecentUnlocksOverlayX { get; set; }

    /// <summary>
    /// Gets or sets the Recent Unlocks overlay Y position.
    /// </summary>
    public double? RecentUnlocksOverlayY { get; set; }

    /// <summary>
    /// Gets or sets the Achievement List overlay X position.
    /// </summary>
    public double? AchievementListOverlayX { get; set; }

    /// <summary>
    /// Gets or sets the Achievement List overlay Y position.
    /// </summary>
    public double? AchievementListOverlayY { get; set; }

    /// <summary>
    /// Gets or sets the Related Media overlay X position.
    /// </summary>
    public double? RelatedMediaOverlayX { get; set; }

    /// <summary>
    /// Gets or sets the Related Media overlay Y position.
    /// </summary>
    public double? RelatedMediaOverlayY { get; set; }

    #endregion

    /// <summary>
    /// Gets the settings file version for migration purposes.
    /// </summary>
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;
}
