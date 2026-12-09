namespace RATracker.Tests;

/// <summary>
/// Runs before any test in the assembly. Every test gets a throwaway data folder (settings, the key file,
/// stream labels, logs), so none touches the real ones, and no RA_* credentials, so an overlay host's
/// tracker only polls when a test hands it the fake RetroAchievements server and fake credentials.
/// </summary>
[SetUpFixture]
public class TestEnvironment
{
    public static readonly string DataDirectory = Path.Combine(Path.GetTempPath(), "RATracker.Tests-" + Guid.NewGuid().ToString("N")[..8]);

    [OneTimeSetUp]
    public void Isolate()
    {
        Environment.SetEnvironmentVariable("RATRACKER_DATA_DIR", DataDirectory);
        foreach (string variable in new[] { "RA_USERNAME", "RA_API_KEY", "RA_PASSWORD", "RATRACKER_RA_SERVER", "RATRACKER_POLL_SECONDS" })
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
        Assert.That(RATracker.WPF.Services.SettingsService.DataDirectory, Is.EqualTo(DataDirectory),
            "something read the data folder before the tests could move it");
    }

    [OneTimeTearDown]
    public void CleanUp()
    {
        try
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // A file still open; the temp folder is cleaned up eventually.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
