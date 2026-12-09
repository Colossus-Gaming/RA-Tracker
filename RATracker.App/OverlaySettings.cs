using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
        _changed();
    }

    /// <summary>Every overlay's page, in the order of the tabs.</summary>
    public static IReadOnlyList<OverlaySettingsPage> All(AppSettings s, Func<string, OverlayPage> page, Action changed) => new[]
    {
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
