using System.Net;
using RATracker.WPF.Services;

namespace RATracker.Tests.OverlayTests;

/// <summary>The host as the desktop app runs it, on a real port: what OBS and the browser tests load.</summary>
[TestFixture]
public class LiveHostTests
{
    [Test]
    public async Task TheRealApp_ServesEveryPage_AndKeepsItsFilesInTheTestDataFolder()
    {
        await using LiveHost host = await LiveHost.StartAsync();
        using HttpClient http = new() { BaseAddress = host.Address };

        foreach (string page in new[] { "alerts.html", "progress.html", "focus.html", "achievements.html", "recent.html", "user.html", "media.html", "overlay.js", "overlay.css" })
        {
            HttpResponseMessage response = await http.GetAsync(page);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), "/" + page);
        }

        Assert.Multiple(() =>
        {
            Assert.That(host.Hub.Status, Does.StartWith("Enter your"), "with no credentials the tracker waits for them");
            Assert.That(StreamLabelService.BasePath, Does.StartWith(TestEnvironment.DataDirectory));
        });
    }
}
