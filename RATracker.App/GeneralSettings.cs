using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RATracker.Core.Localization;
using RATracker.WPF.Http.V2;
using RATracker.WPF.Models;
using RATracker.WPF.Services;

namespace RATracker.App;

/// <summary>What the focus moves to when it is unlocked.</summary>
public sealed record RefocusChoice(string Label, RefocusBehaviorEnum Value)
{
    public override string ToString() => Label;
}

/// <summary>
/// The General Settings tab: the WPF app's General page, less what moved (stream labels to the Dashboard, the time zone
/// to Recent Unlocks) and what Browser sources made obsolete (overlay auto-launch, position mode). Saved at once, in
/// the WPF app's keys.
/// </summary>
public sealed partial class GeneralSettings : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly Func<string> _apiKey;
    private readonly Action _languageChanged;

    /// <param name="settings">Where they are saved.</param>
    /// <param name="apiKey">The key in the Dashboard's box, for the V2 test.</param>
    /// <param name="languageChanged">Called after a new language is applied, for the strings built in code.</param>
    public GeneralSettings(SettingsService settings, Func<string> apiKey, Action languageChanged)
    {
        _settings = settings;
        _apiKey = apiKey;
        _languageChanged = languageChanged;
    }

    private AppSettings S => _settings.Settings;

    /// <summary>Start tracking when the app opens, if it has a username and key (saved, or from the environment).</summary>
    public bool AutoStart
    {
        get => S.AutoStart;
        set { if (SetProperty(S.AutoStart, value, v => S.AutoStart = v)) _settings.ScheduleSave(); }
    }

    // ---- Language ---------------------------------------------------------------------------------------------

    /// <summary>The system's language, then the eight translations.</summary>
    public IReadOnlyList<LanguageOption> Languages => LocalizationService.AvailableLanguages;

    /// <summary>Applied at once, as in the WPF app: the Dashboard's text changes in place.</summary>
    public LanguageOption Language
    {
        get => Languages.FirstOrDefault(l => l.Code.Equals(S.Language, StringComparison.OrdinalIgnoreCase)) ?? Languages[0];
        set
        {
            // The picker sends null while its list is replaced.
            if (value == null || value == Language)
            {
                return;
            }
            S.Language = value.Code;
            _settings.ScheduleSave();
            LocalizationService.Instance.SetLanguage(value.Code);
            OnPropertyChanged();
            _languageChanged();
        }
    }

    // ---- Refocus ----------------------------------------------------------------------------------------------

    /// <summary>The WPF app's choices without Random (the owner's ruling). Next is the default.</summary>
    public static IReadOnlyList<RefocusChoice> RefocusChoices { get; } = new RefocusChoice[]
    {
        new("The next locked achievement", RefocusBehaviorEnum.GO_TO_NEXT),
        new("The first locked achievement", RefocusBehaviorEnum.GO_TO_FIRST),
        new("The previous locked achievement", RefocusBehaviorEnum.GO_TO_PREVIOUS),
        new("The last locked achievement", RefocusBehaviorEnum.GO_TO_LAST),
    };

    /// <summary>
    /// What the tracker focuses when the focus is unlocked; it reads the setting at each unlock. A saved value it
    /// doesn't know (the WPF app's Random) shows, and works, as Next.
    /// </summary>
    public RefocusChoice Refocus
    {
        get => RefocusChoices.FirstOrDefault(c => c.Value.ToString() == S.RefocusBehavior) ?? RefocusChoices[0];
        set
        {
            if (value != null && value != Refocus)
            {
                S.RefocusBehavior = value.Value.ToString();
                _settings.ScheduleSave();
                OnPropertyChanged();
            }
        }
    }

    // ---- Diagnostics ------------------------------------------------------------------------------------------

    /// <summary>Every API request and its result, in the log folder's diag-*.log, from the next Start.</summary>
    public bool ApiLogging
    {
        get => S.EnableApiLogging;
        set { if (SetProperty(S.EnableApiLogging, value, v => S.EnableApiLogging = v)) _settings.ScheduleSave(); }
    }

    /// <summary>What the V2 test found: "OK (…)", "BLOCKED by Cloudflare (…)", "HTTP 401 (…)", "ERROR (…)".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(V2Ok), nameof(V2Failed))]
    private string? _v2Result;

    public bool V2Ok => V2Result?.StartsWith("OK", StringComparison.Ordinal) == true;

    public bool V2Failed => V2Result is { } result && !V2Ok && result != Testing;

    private const string Testing = "Testing…";

    /// <summary>Whether the V2 API answers this key, as the WPF app's button did.</summary>
    [RelayCommand]
    private async Task TestV2()
    {
        string key = _apiKey().Trim();
        if (key.Length == 0)
        {
            V2Result = "No Web API key: enter it on the Dashboard first.";
            return;
        }
        V2Result = Testing;
        using V2Client client = new(key);
        V2Result = await client.TestConnectivityAsync();
    }

    // ---- Updates ----------------------------------------------------------------------------------------------

    /// <summary>Check for updates on startup. Saved only: the installer and its updates come later.</summary>
    public bool AutoUpdate
    {
        get => S.AutoUpdateEnabled;
        set { if (SetProperty(S.AutoUpdateEnabled, value, v => S.AutoUpdateEnabled = v)) _settings.ScheduleSave(); }
    }

    /// <summary>Take pre-release (test) builds too.</summary>
    public bool Prereleases
    {
        get => S.UpdateToPrereleases;
        set { if (SetProperty(S.UpdateToPrereleases, value, v => S.UpdateToPrereleases = v)) _settings.ScheduleSave(); }
    }
}
