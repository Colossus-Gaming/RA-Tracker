using System.Net;
using System.Text.Json;

namespace RATracker.Tests.OverlayTests;

/// <summary>The app as Program runs it, on a real port: what OBS and the browser tests load.</summary>
[TestFixture]
public class LiveHostTests
{
    [Test]
    public async Task TheRealApp_ServesEveryPage_AndKeepsItsFilesInTheTestDataFolder()
    {
        await using LiveHost host = await LiveHost.StartAsync();
        using HttpClient http = new() { BaseAddress = host.Address };

        foreach (string page in new[] { "", "alerts.html", "progress.html", "focus.html", "achievements.html", "recent.html", "user.html", "media.html", "overlay.js", "overlay.css" })
        {
            HttpResponseMessage response = await http.GetAsync(page);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), "/" + page);
        }

        using JsonDocument status = JsonDocument.Parse(await http.GetStringAsync("status"));
        Assert.Multiple(() =>
        {
            Assert.That(status.RootElement.GetProperty("status").GetString(), Does.StartWith("Enter your"),
                "with no credentials the tracker waits for them");
            Assert.That(status.RootElement.GetProperty("labels").GetProperty("folder").GetString(),
                Does.StartWith(TestEnvironment.DataDirectory));
        });
    }
}
