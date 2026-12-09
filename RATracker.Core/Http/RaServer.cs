namespace RATracker.WPF.Http;

/// <summary>
/// RATRACKER_RA_SERVER sends every v1 (/API/...) and v2 (/v2/...) request to another server: the
/// tests' fake RetroAchievements. Unset, the app talks to retroachievements.org.
/// </summary>
internal static class RaServer
{
    public static string? Override => Environment.GetEnvironmentVariable("RATRACKER_RA_SERVER") is { Length: > 0 } url
        ? url.TrimEnd('/')
        : null;
}
