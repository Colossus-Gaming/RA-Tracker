namespace RATracker.WPF.Http;

/// <summary>
/// RATRACKER_RA_SERVER sends every v1 (/API/...) and v2 (/v2/...) request to another server, and the desktop app's
/// sign-in and guide pages too: the tests' fake RetroAchievements. Unset, the app talks to retroachievements.org.
/// Only a server on this machine (localhost, 127.0.0.1, ::1) is taken, as the layout manager's RAT_TEST_SERVER: the key
/// and, through the sign-in, the password go there, so a variable set elsewhere mustn't send them off the machine.
/// </summary>
public static class RaServer
{
    public static string? Override => Environment.GetEnvironmentVariable("RATRACKER_RA_SERVER") is { Length: > 0 } url
        && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.IsLoopback && (uri.Scheme == "http" || uri.Scheme == "https")
        ? url.TrimEnd('/')
        : null;

    /// <summary>The website (and the v1 API): https://retroachievements.org, or the override.</summary>
    public static string Site => Override ?? "https://retroachievements.org";
}
