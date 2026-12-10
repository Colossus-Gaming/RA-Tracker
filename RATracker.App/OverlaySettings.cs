using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RATracker.Overlays;
using RATracker.WPF.Models;

namespace RATracker.App;

/// <summary>
/// One overlay's page of Overlay Settings: show/hide boxes and sliders (the WPF app's ranges) that write straight into
/// the page's settings object (RATracker.Core OverlaySettings.cs), by property name. Every change calls back, and the
/// dashboard saves it and pushes it to the OBS pages.
/// </summary>
public sealed partial class OverlaySettingsPage : ObservableObject
{
    private readonly Func<object> _settings;
    private readonly Action _reset;
    private readonly Action _changed;

    /// <param name="page">The overlay page in OBS.</param>
    /// <param name="settings">Its settings object, read anew each time: Reset replaces it.</param>
    /// <param name="reset">Puts back the defaults.</param>
    /// <param name="changed">Called after every change.</param>
    public OverlaySettingsPage(OverlayPage page, Func<object> settings, Action reset, Action changed)
    {
        Page = page;
        _settings = settings;
        _reset = reset;
        _changed = changed;
    }

    public OverlayPage Page { get; }

    /// <summary>The page with sample data, for "Open preview"; the settings still apply live.</summary>
    public string PreviewUrl => Page.Url + "?preview";

    public List<ToggleOption> Toggles { get; } = new();

    public List<SliderOption> Sliders { get; } = new();

    /// <summary>Recent Unlocks only: the zone its dates are in.</summary>
    public TimeZoneOption? TimeZone { get; init; }

    /// <summary>Alerts only: the badge's place, the panel's place, the videos, the test alerts and the layout editor.</summary>
    public AlertsOptions? Alerts { get; init; }

    public string? Note { get; init; }

    public OverlaySettingsPage Toggle(string label, string property)
    {
        Toggles.Add(new ToggleOption(label, _settings, property, _changed));
        return this;
    }

    public OverlaySettingsPage Slider(string label, string property, double minimum, double maximum)
    {
        Sliders.Add(new SliderOption(label, _settings, property, _changed) { Minimum = minimum, Maximum = maximum });
        return this;
    }

    /// <summary>The page's defaults, from the settings classes.</summary>
    [RelayCommand]
    private void Reset()
    {
        _reset();
        Toggles.ForEach(o => o.Refresh());
        Sliders.ForEach(o => o.Refresh());
        TimeZone?.Refresh();
        Alerts?.Refresh();
        _changed();
    }

    /// <summary>Every overlay's page, in the order of the tabs. The hub takes the Alerts page's test alerts.</summary>
    public static IReadOnlyList<OverlaySettingsPage> All(AppSettings s, Func<string, OverlayPage> page, OverlayHub hub, Action changed) => new[]
    {
        // Reset gives back the WPF app's banner shape: not the place, the switches or the videos.
        new OverlaySettingsPage(page("Alerts"), () => s.AlertsOverlay, () => s.AlertsOverlay.ResetShape(), changed)
        {
            Note = "Width or height 0 fits the content. Edit layout opens the page in your browser with a sample alert pinned and "
                + "your video looping: drag them into place and see the OBS source size they need.",
            Alerts = new AlertsOptions(s, hub, page("Alerts").Url, changed),
        }
            .Toggle("Achievement alerts", "Unlocks").Toggle("Mastery alerts", "Masteries")
            .Slider("Width", "Width", 0, 1920).Slider("Height", "Height", 0, 1080).Slider("Padding", "Padding", 0, 100)
            .Slider("Container corner", "Radius", 0, 100).Slider("Badge size", "BadgeSize", 16, 512).Slider("Badge corner", "BadgeRadius", 0, 256)
            .Slider("Content spacing", "Spacing", 0, 100),

        new OverlaySettingsPage(page("Focus"), () => s.FocusOverlay, () => s.FocusOverlay = new(), changed)
        {
            Note = "Sizes are in px of a 700 × 175 banner, which grows with the OBS source. The WPF app's mastery font has no use here: the page shows no mastery.",
        }
            .Toggle("Badge", "Badge").Toggle("Title", "Title").Toggle("Line", "Line").Toggle("Points", "Points").Toggle("Description", "Description")
            .Slider("Badge size", "BadgeSize", 50, 200).Slider("Badge corner", "BadgeRadius", 0, 50)
            .Slider("Container corner", "Radius", 0, 30).Slider("Container margin", "Margin", 0, 20).Slider("Content spacing", "Spacing", 0, 40)
            .Slider("Title font", "TitleSize", 12, 48).Slider("Points font", "PointsSize", 16, 60).Slider("Description font", "DescriptionSize", 10, 32)
            .Slider("Line height", "LineHeight", 1, 10).Slider("Line margin", "LineMargin", 0, 20),

        new OverlaySettingsPage(page("User Info"), () => s.UserInfoOverlay, () => s.UserInfoOverlay = new(), changed)
            .Toggle("Rank", "Rank").Toggle("Points", "Points").Toggle("True Points", "TruePoints").Toggle("Ratio", "Ratio")
            .Slider("Label font", "LabelSize", 10, 36).Slider("Value font", "ValueSize", 12, 48),

        new OverlaySettingsPage(page("Game Info"), () => s.GameInfoOverlay, () => s.GameInfoOverlay = new(), changed)
        {
            Note = "A row the game has no value for is left out.",
        }
            .Toggle("Badge", "Badge").Toggle("Title", "Title").Toggle("Console", "Console").Toggle("Developer", "Developer")
            .Toggle("Publisher", "Publisher").Toggle("Genre", "Genre").Toggle("Released", "Released")
            .Slider("Badge size", "BadgeSize", 48, 192).Slider("Label font", "LabelSize", 10, 30)
            .Slider("Value font", "ValueSize", 10, 36).Slider("Title font", "TitleSize", 14, 40),

        new OverlaySettingsPage(page("Game Progress"), () => s.GameProgressOverlay, () => s.GameProgressOverlay = new(), changed)
            .Toggle("Achievements", "Achievements").Toggle("Points", "Points").Toggle("True Points", "TruePoints")
            .Toggle("Ratio", "Ratio").Toggle("Completed %", "Completed")
            .Slider("Label font", "LabelSize", 10, 36).Slider("Value font", "ValueSize", 12, 48),

        new OverlaySettingsPage(page("Recent Unlocks"), () => s.RecentUnlocksOverlay, () =>
        {
            s.RecentUnlocksOverlay = new();
            (s.RecentUnlocksAutoDetectTimezone, s.RecentUnlocksTimezoneId) = (true, "");
        }, changed)
        {
            TimeZone = new TimeZoneOption(s, changed),
        }
            .Slider("Badge size", "BadgeSize", 32, 128).Slider("Item spacing", "Spacing", 2, 30)
            .Slider("Title font", "TitleSize", 10, 30).Slider("Date font", "DateSize", 8, 24).Slider("Points font", "PointsSize", 10, 32),

        new OverlaySettingsPage(page("Achievement List"), () => s.AchievementListOverlay, () => s.AchievementListOverlay = new(), changed)
        {
            Note = "The list shows the set picked on the Dashboard; set= in the URL fixes one instead.",
        }
            .Toggle("Unlocked first", "UnlockedFirst")
            .Slider("Badge size", "Size", 32, 128).Slider("Badge spacing", "Spacing", 0, 20),

        new OverlaySettingsPage(page("Related Media"), () => s.RelatedMediaOverlay, () => s.RelatedMediaOverlay = new(), changed)
            .Slider("Container corner", "Radius", 0, 30).Slider("Image corner", "ImageRadius", 0, 30),
    };
}

/// <summary>A setting of a page, a property of its settings object.</summary>
public abstract class OverlayOption<T> : ObservableObject
{
    private readonly Func<object> _owner;
    private readonly PropertyInfo _property;
    private readonly Action _changed;

    protected OverlayOption(string label, Func<object> owner, string property, Action changed)
    {
        Label = label;
        _owner = owner;
        _changed = changed;
        _property = owner().GetType().GetProperty(property) ?? throw new ArgumentException($"{owner().GetType().Name} has no {property}", nameof(property));
    }

    public string Label { get; }

    public T Value
    {
        get => (T)_property.GetValue(_owner())!;
        set
        {
            if (EqualityComparer<T>.Default.Equals(Value, value))
            {
                return;
            }
            _property.SetValue(_owner(), value);
            OnPropertyChanged();
            _changed();
        }
    }

    /// <summary>Shows the value again, after Reset replaced the settings object.</summary>
    public void Refresh() => OnPropertyChanged(nameof(Value));
}

/// <summary>A show/hide box.</summary>
public sealed class ToggleOption(string label, Func<object> owner, string property, Action changed)
    : OverlayOption<bool>(label, owner, property, changed);

/// <summary>A size, in whole px.</summary>
public sealed class SliderOption(string label, Func<object> owner, string property, Action changed)
    : OverlayOption<double>(label, owner, property, changed)
{
    public double Minimum { get; init; }

    public double Maximum { get; init; }
}

/// <summary>
/// Recent Unlocks' time zone, moved here from the WPF app's General page and kept in its settings: automatic (the
/// browser's), or one of this computer's zones.
/// </summary>
public sealed class TimeZoneOption : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly Action _changed;

    public TimeZoneOption(AppSettings settings, Action changed)
    {
        _settings = settings;
        _changed = changed;
    }

    /// <summary>The system's zones, west to east, as the WPF app lists them.</summary>
    public IReadOnlyList<TimeZoneInfo> Zones { get; } =
        TimeZoneInfo.GetSystemTimeZones().OrderBy(z => z.BaseUtcOffset).ThenBy(z => z.DisplayName).ToList();

    public bool Automatic
    {
        get => _settings.RecentUnlocksAutoDetectTimezone;
        set
        {
            if (value == Automatic)
            {
                return;
            }
            _settings.RecentUnlocksAutoDetectTimezone = value;
            if (!value && Zone == null)
            {
                _settings.RecentUnlocksTimezoneId = TimeZoneInfo.Local.Id; // a zone to start from
            }
            Refresh();
            _changed();
        }
    }

    public TimeZoneInfo? Zone
    {
        get => Zones.FirstOrDefault(z => z.Id == _settings.RecentUnlocksTimezoneId);
        set
        {
            // The picker sends null while its list is replaced.
            if (value == null || value.Id == _settings.RecentUnlocksTimezoneId)
            {
                return;
            }
            _settings.RecentUnlocksTimezoneId = value.Id;
            OnPropertyChanged();
            _changed();
        }
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Automatic));
        OnPropertyChanged(nameof(Zone));
    }
}

/// <summary>
/// The Alerts page's own controls, beyond its switches and sliders: where the badge sits, where the panel is, the two
/// custom videos, the test alerts, and the address of the layout editor.
/// </summary>
public sealed partial class AlertsOptions : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly OverlayHub _hub;
    private readonly Action _changed;

    public AlertsOptions(AppSettings settings, OverlayHub hub, string pageUrl, Action changed)
    {
        _settings = settings;
        _hub = hub;
        _changed = changed;
        EditLayoutUrl = pageUrl + "?preview&edit";
        Videos = new[]
        {
            new AlertVideoOptions("Achievement", () => settings.AlertsOverlay.AchievementVideo, changed),
            new AlertVideoOptions("Mastery", () => settings.AlertsOverlay.MasteryVideo, changed),
        };
    }

    public static IReadOnlyList<string> Placements { get; } = new[] { "Left", "Right", "Top", "Bottom", "Hidden" };

    /// <summary>The layout editor: the page's preview, in the browser.</summary>
    public string EditLayoutUrl { get; }

    /// <summary>The achievement video, then the mastery video.</summary>
    public IReadOnlyList<AlertVideoOptions> Videos { get; }

    public string BadgePlacement
    {
        get => AlertVideoOptions.Named(_settings.AlertsOverlay.Badge, Placements, "Left");
        set
        {
            // The picker sends null while its list is replaced.
            if (value != null && value != BadgePlacement)
            {
                _settings.AlertsOverlay.Badge = value;
                OnPropertyChanged();
                _changed();
            }
        }
    }

    /// <summary>The panel's place in the OBS source; the layout editor moves it too.</summary>
    public decimal Left
    {
        get => (decimal)_settings.AlertsOverlay.Left;
        set { if (SetProperty((decimal)_settings.AlertsOverlay.Left, value, v => _settings.AlertsOverlay.Left = (double)v)) _changed(); }
    }

    public decimal Top
    {
        get => (decimal)_settings.AlertsOverlay.Top;
        set { if (SetProperty((decimal)_settings.AlertsOverlay.Top, value, v => _settings.AlertsOverlay.Top = (double)v)) _changed(); }
    }

    /// <summary>Shows the settings again: after Reset, or a move in the layout editor.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(BadgePlacement));
        OnPropertyChanged(nameof(Left));
        OnPropertyChanged(nameof(Top));
        foreach (AlertVideoOptions video in Videos)
        {
            video.Refresh();
        }
    }

    [RelayCommand]
    private void TestUnlock() => _hub.PublishTestUnlock();

    [RelayCommand]
    private void TestMastery() => _hub.PublishTestMastery();

    [RelayCommand]
    private void TestSubsetUnlock() => _hub.PublishTestSubsetUnlock();

    [RelayCommand]
    private void TestSubsetMastery() => _hub.PublishTestSubsetMastery();
}

/// <summary>
/// A custom alert video: the file (picked in the window, which sets <see cref="Path"/>), on or off, its place and scale,
/// and when and how the panel comes in and leaves. The WPF app's defaults and directions.
/// </summary>
public sealed partial class AlertVideoOptions : ObservableObject
{
    private readonly Func<AlertVideoSettings> _video;
    private readonly Action _changed;

    public AlertVideoOptions(string name, Func<AlertVideoSettings> video, Action changed)
    {
        Name = name;
        _video = video;
        _changed = changed;
    }

    public static IReadOnlyList<string> Directions { get; } = new[] { "Up", "Down", "Left", "Right", "Static" };

    /// <summary>The kind of alert: Achievement or Mastery.</summary>
    public string Name { get; }

    private AlertVideoSettings V => _video();

    public bool Enabled
    {
        get => V.Enabled;
        set { if (SetProperty(V.Enabled, value, v => V.Enabled = v)) _changed(); }
    }

    /// <summary>The video file; "" for none. Picking one switches it on, and Clear switches it off.</summary>
    public string Path
    {
        get => V.Path;
        set
        {
            value ??= "";
            if (value == V.Path)
            {
                return;
            }
            (V.Path, V.Enabled) = (value, value.Length > 0);
            OnPropertyChanged();
            OnPropertyChanged(nameof(FileName));
            OnPropertyChanged(nameof(Enabled));
            _changed();
        }
    }

    /// <summary>What the page shows of the file: its name, never the folders (the window may be on stream).</summary>
    public string FileName => V.Path.Length == 0 ? "No video: the built-in animation" : System.IO.Path.GetFileName(V.Path);

    public decimal X
    {
        get => (decimal)V.X;
        set { if (SetProperty((decimal)V.X, value, v => V.X = (double)v)) _changed(); }
    }

    public decimal Y
    {
        get => (decimal)V.Y;
        set { if (SetProperty((decimal)V.Y, value, v => V.Y = (double)v)) _changed(); }
    }

    /// <summary>A multiple of the video's own width, 0.05 to 10, as the layout editor's wheel keeps it.</summary>
    public decimal Scale
    {
        get => (decimal)V.Scale;
        set { if (SetProperty((decimal)V.Scale, Math.Clamp(Math.Round(value, 2), 0.05m, 10m), v => V.Scale = (double)v)) _changed(); }
    }

    public decimal InTime
    {
        get => V.InTime;
        set { if (SetProperty(V.InTime, (int)Math.Max(0, value), v => V.InTime = v)) _changed(); }
    }

    public decimal OutTime
    {
        get => V.OutTime;
        set { if (SetProperty(V.OutTime, (int)Math.Max(0, value), v => V.OutTime = v)) _changed(); }
    }

    public decimal InSpeed
    {
        get => V.InSpeed;
        set { if (SetProperty(V.InSpeed, (int)Math.Max(0, value), v => V.InSpeed = v)) _changed(); }
    }

    public decimal OutSpeed
    {
        get => V.OutSpeed;
        set { if (SetProperty(V.OutSpeed, (int)Math.Max(0, value), v => V.OutSpeed = v)) _changed(); }
    }

    /// <summary>The video's own sound in percent; 0 mutes it.</summary>
    public double Volume
    {
        get => V.Volume;
        set { if (SetProperty(V.Volume, (int)Math.Clamp(Math.Round(value), 0, 100), v => V.Volume = v)) _changed(); }
    }

    // A saved direction in the WPF app's old upper case ("STATIC") shows as its name; it is saved anew only when changed.
    public string InDirection
    {
        get => Named(V.InDirection, Directions, "Static");
        set { if (SetProperty(InDirection, value ?? InDirection, v => V.InDirection = v)) _changed(); }
    }

    public string OutDirection
    {
        get => Named(V.OutDirection, Directions, "Up");
        set { if (SetProperty(OutDirection, value ?? OutDirection, v => V.OutDirection = v)) _changed(); }
    }

    [RelayCommand]
    private void Clear() => Path = "";

    public void Refresh()
    {
        foreach (string property in new[] { nameof(Enabled), nameof(Path), nameof(FileName), nameof(X), nameof(Y), nameof(Scale),
            nameof(InTime), nameof(OutTime), nameof(InSpeed), nameof(OutSpeed), nameof(InDirection), nameof(OutDirection), nameof(Volume) })
        {
            OnPropertyChanged(property);
        }
    }

    /// <summary>One of <paramref name="names"/>, whatever the case it was saved in; else <paramref name="fallback"/>.</summary>
    internal static string Named(string? saved, IReadOnlyList<string> names, string fallback) =>
        names.FirstOrDefault(n => n.Equals(saved, StringComparison.OrdinalIgnoreCase)) ?? fallback;
}
