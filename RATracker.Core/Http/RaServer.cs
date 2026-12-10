namespace RATracker.WPF.Http;

/// <summary>
/// RATRACKER_RA_SERVER sends every v1 (/API/...) and v2 (/v2/...) request to another server, and the desktop app's
/// sign-in and guide pages too: the tests' fake RetroAchievements. Unset, the app talks to retroachievements.org.
/// </summary>
public static class RaServer
{
    public static string? Override => Environment.GetEnvironmentVariable("RATRACKER_RA_SERVER") is { Length: > 0 } url
        ? url.TrimEnd('/')
        : null;

    /// <summary>The website (and the v1 API): https://retroachievements.org, or the override.</summary>
    public static string Site => Override ?? "https://retroachievements.org";
}
