using System.Text.Json.Serialization;

namespace RATracker.WPF.Models;

// Each overlay page's look, as the desktop app's Overlay Settings set it and the host sends it to the pages (its
// "settings" event). A property's camel-cased name is the page's own name for the option, the same as its URL
// parameter, which wins over the setting. Defaults are the WPF app's (its sliders' ranges are in the desktop app).
// The WPF window sizes are left out: OBS sets a Browser source's size.

/// <summary>focus.html. Stored in AppSettings' Focus* keys, which the WPF app reads too.</summary>
public sealed class FocusOverlaySettings
{
    public bool Badge { get; set; } = true;
    public bool Title { get; set; } = true;
    public bool Line { get; set; } = true;
    public bool Points { get; set; } = true;
    public bool Description { get; set; } = true;
    public double TitleSize { get; set; } = 26;
    public double PointsSize { get; set; } = 36;
    public double DescriptionSize { get; set; } = 16;
    public double BadgeSize { get; set; } = 140;
    public double BadgeRadius { get; set; } = 5;
    public double Radius { get; set; } = 8;
    public double Margin { get; set; } = 5;
    public double Spacing { get; set; } = 15;
    public double LineHeight { get; set; } = 4;
    public double LineMargin { get; set; } = 8;
}

/// <summary>user.html.</summary>
public sealed class UserInfoOverlaySettings
{
    public bool Rank { get; set; } = true;
    public bool Points { get; set; } = true;
    public bool TruePoints { get; set; } = true;
    public bool Ratio { get; set; } = true;
    public double LabelSize { get; set; } = 18;
    public double ValueSize { get; set; } = 24;
}

/// <summary>gameinfo.html.</summary>
public sealed class GameInfoOverlaySettings
{
    public bool Badge { get; set; } = true;
    public bool Title { get; set; } = true;
    public bool Console { get; set; } = true;
    public bool Developer { get; set; } = true;
    public bool Publisher { get; set; } = true;
    public bool Genre { get; set; } = true;
    public bool Released { get; set; } = true;
    public double BadgeSize { get; set; } = 96;
    public double LabelSize { get; set; } = 16;
    public double ValueSize { get; set; } = 18;
    public double TitleSize { get; set; } = 22;
}

/// <summary>progress.html.</summary>
public sealed class GameProgressOverlaySettings
{
    public bool Achievements { get; set; } = true;
    public bool Points { get; set; } = true;
    public bool TruePoints { get; set; } = true;
    public bool Ratio { get; set; } = true;
    public bool Completed { get; set; } = true;
    public double LabelSize { get; set; } = 18;
    public double ValueSize { get; set; } = 24;
}

/// <summary>recent.html. Its time zone is in AppSettings' RecentUnlocks*Timezone* keys, which the WPF app reads too.</summary>
public sealed class RecentUnlocksOverlaySettings
{
    public double BadgeSize { get; set; } = 64;
    public double Spacing { get; set; } = 10;
    public double TitleSize { get; set; } = 16;
    public double DateSize { get; set; } = 12;
    public double PointsSize { get; set; } = 18;
}

/// <summary>achievements.html. Its set follows the app's set picker.</summary>
public sealed class AchievementListOverlaySettings
{
    public double Size { get; set; } = 64;
    public double Spacing { get; set; } = 4;
    public bool UnlockedFirst { get; set; } = true;
}

/// <summary>media.html.</summary>
public sealed class RelatedMediaOverlaySettings
{
    public double Radius { get; set; } = 8;
    public double ImageRadius { get; set; } = 5;
}

/// <summary>
/// alerts.html. Stored in AppSettings' Alert*, Custom* and Enable*Alerts keys, the first two of which the WPF app reads
/// too. The WPF window size (AlertsWindowWidth/Height) is left out: OBS sets the source's size.
/// </summary>
public sealed class AlertsOverlaySettings
{
    /// <summary>Achievement unlock alerts; off shows none.</summary>
    public bool Unlocks { get; set; } = true;

    /// <summary>Mastery alerts; off shows none.</summary>
    public bool Masteries { get; set; } = true;

    /// <summary>The panel's place in the OBS source, in px from its top left.</summary>
    public double Left { get; set; } = 20;

    public double Top { get; set; } = 20;

    /// <summary>The panel's width; 0 fits its content.</summary>
    public double Width { get; set; } = 500;

    /// <summary>The panel's height; 0 fits its content.</summary>
    public double Height { get; set; }

    public double Padding { get; set; } = 15;

    public double Radius { get; set; } = 10;

    /// <summary>Where the badge sits: Left, Right, Top, Bottom or Hidden.</summary>
    public string Badge { get; set; } = "Left";

    public double BadgeSize { get; set; } = 96;

    public double BadgeRadius { get; set; } = 5;

    /// <summary>The gap between the badge and the text.</summary>
    public double Spacing { get; set; } = 15;

    public AlertVideoSettings AchievementVideo { get; set; } = new();

    public AlertVideoSettings MasteryVideo { get; set; } = new();

    /// <summary>The container's shape back to the defaults, as the WPF app's Reset: not the place, the switches or the videos.</summary>
    public void ResetShape()
    {
        AlertsOverlaySettings defaults = new();
        (Width, Height, Padding, Radius) = (defaults.Width, defaults.Height, defaults.Padding, defaults.Radius);
        (Badge, BadgeSize, BadgeRadius, Spacing) = (defaults.Badge, defaults.BadgeSize, defaults.BadgeRadius, defaults.Spacing);
    }
}

/// <summary>
/// A custom alert video: it plays behind the panel, which comes in at <see cref="InTime"/> and leaves at
/// <see cref="OutTime"/> on the video's timeline. A direction is Up, Down, Left, Right or Static; the WPF app's older
/// upper-case spellings are kept as saved and read case-insensitively.
/// </summary>
public sealed class AlertVideoSettings
{
    public bool Enabled { get; set; }

    /// <summary>The video file. Never sent to a page: the host serves the file itself at /video/{kind}.</summary>
    [JsonIgnore]
    public string Path { get; set; } = string.Empty;

    /// <summary>The video's place in px; it may be negative, to let a large video run off the source's edges.</summary>
    public double X { get; set; }

    public double Y { get; set; }

    /// <summary>A multiple of the video's own width.</summary>
    public double Scale { get; set; } = 1.0;

    /// <summary>Where on the video's timeline, in ms, the panel comes in.</summary>
    public int InTime { get; set; }

    /// <summary>Where on the video's timeline, in ms, the panel leaves.</summary>
    public int OutTime { get; set; } = 5200;

    /// <summary>How long the panel takes to come in, in ms; 0 snaps it into place.</summary>
    public int InSpeed { get; set; }

    public int OutSpeed { get; set; } = 700;

    public string InDirection { get; set; } = "Static";

    public string OutDirection { get; set; } = "Up";

    /// <summary>The video's own sound, 0 (muted, as in the WPF app) to 100 percent.</summary>
    public int Volume { get; set; }
}
