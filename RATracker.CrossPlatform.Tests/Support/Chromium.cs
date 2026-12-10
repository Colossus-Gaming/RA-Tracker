using Microsoft.Playwright;

namespace RATracker.Tests.Support;

public static class Chromium
{
    /// <summary>
    /// Headless Chromium. Without it the test is ignored, or fails with RATRACKER_EXPECT_BROWSER=1 (CI), saying how to
    /// install it.
    /// </summary>
    public static async Task<IBrowser> LaunchAsync(IPlaywright playwright, BrowserTypeLaunchOptions? options = null)
    {
        try
        {
            return await playwright.Chromium.LaunchAsync(options);
        }
        catch (PlaywrightException e) when (e.Message.Contains("Executable doesn't exist"))
        {
            string install = "Chromium for Playwright is not installed. Run: pwsh " + Path.Combine(AppContext.BaseDirectory, "playwright.ps1") + " install chromium";
            if (Environment.GetEnvironmentVariable("RATRACKER_EXPECT_BROWSER") == "1")
            {
                Assert.Fail(install);
            }
            Assert.Ignore(install);
            throw;
        }
    }
}
