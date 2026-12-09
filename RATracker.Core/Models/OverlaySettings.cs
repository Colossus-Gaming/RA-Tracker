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
