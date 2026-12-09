using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using RATracker.Models;
using RATracker.Overlays;

namespace RATracker.Tests.OverlayTests;

/// <summary>
/// The cross-platform overlay host, run in-process. Its background tracker is removed, so these tests
/// never read real credentials or settings and never call RetroAchievements.
/// </summary>
[TestFixture]
public class OverlayHostTests
{
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            ServiceDescriptor tracker = services.Single(d => d.ServiceType == typeof(IHostedService)
                && d.ImplementationFactory?.Method.DeclaringType?.Assembly == typeof(Tracker).Assembly);
            services.Remove(tracker);
        }));
        _client = _factory.CreateClient();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private OverlayHub Hub => _factory.Services.GetRequiredService<OverlayHub>();

    private static async Task<string> NextEvent(StreamReader reader, string type)
    {
        string? current = null;
        while (await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)) is string line)
        {
            if (line.StartsWith("event: "))
            {
                current = line["event: ".Length..];
            }
            else if (line.StartsWith("data: ") && current == type)
            {
                return line["data: ".Length..];
            }
        }
        throw new EndOfStreamException("The event stream ended before a '" + type + "' event.");
    }

    [Test]
    public async Task APageOpenedLater_GetsTheCurrentGame_ThenLiveAlerts()
    {
        Hub.PublishGame(new UserGameProgress
        {
            GameId = 1,
            GameTitle = "Test Game",
            ConsoleName = "SNES",
            Achievements = { new Achievement { Id = 7, Title = "First Steps", Description = "Take them", Points = 5, DateEarned = DateTime.UtcNow } },
        });

        using HttpResponseMessage events = await _client.GetAsync("/events", HttpCompletionOption.ResponseHeadersRead);
        Assert.That(events.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/event-stream"));
        using StreamReader reader = new StreamReader(await events.Content.ReadAsStreamAsync());

        string game = await NextEvent(reader, "game");
        Assert.That(game, Does.Contain("\"title\":\"Test Game\"").And.Contain("\"earned\":1"));

        Hub.PublishUnlock(new Achievement { Title = "Big Win", Description = "Done", Points = 25, SetType = AchievementSetType.Bonus, SetName = "Bonus" });
        string unlock = await NextEvent(reader, "unlock");
        Assert.That(unlock, Does.Contain("\"points\":25").And.Contain("\"set\":\"Bonus\""));

        Assert.That((await _client.PostAsync("/test/mastery", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await NextEvent(reader, "mastery"), Does.Contain("\"title\":\"Test Game\""), "the test alert uses the current game");
    }

    [Test]
    public async Task CoreUnlocks_HaveNoSetName()
    {
        using HttpResponseMessage events = await _client.GetAsync("/events", HttpCompletionOption.ResponseHeadersRead);
        using StreamReader reader = new StreamReader(await events.Content.ReadAsStreamAsync());

        Hub.PublishUnlock(new Achievement { Title = "Core one", SetType = AchievementSetType.Core, SetName = "Base Set" });

        Assert.That(await NextEvent(reader, "unlock"), Does.Contain("\"set\":null"));
    }

    [Test]
    public async Task APostFromAnotherWebsite_IsRefused()
    {
        HttpRequestMessage foreign = new HttpRequestMessage(HttpMethod.Post, "/test/unlock");
        foreign.Headers.Add("Origin", "https://example.com");
        Assert.That((await _client.SendAsync(foreign)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        HttpRequestMessage own = new HttpRequestMessage(HttpMethod.Post, "/test/unlock");
        own.Headers.Add("Origin", _client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        Assert.That((await _client.SendAsync(own)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task ARequestForAnotherHostName_IsRefused()
    {
        HttpRequestMessage rebound = new HttpRequestMessage(HttpMethod.Get, "/status");
        rebound.Headers.Host = "attacker.example";

        Assert.That((await _client.SendAsync(rebound)).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    [Test]
    public async Task Settings_AcceptOnlyJson_WithBothFields()
    {
        FormUrlEncodedContent form = new FormUrlEncodedContent(new Dictionary<string, string> { ["username"] = "TestUser", ["apiKey"] = "test-api-key" });
        Assert.That((await _client.PostAsync("/settings", form)).StatusCode, Is.EqualTo(HttpStatusCode.UnsupportedMediaType),
            "a cross-site form post can't change the account");

        HttpResponseMessage missingKey = await _client.PostAsJsonAsync("/settings", new { username = "TestUser", apiKey = " " });
        Assert.That(missingKey.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
    }

    private static UserGameProgress GameWith(params Achievement[] achievements)
    {
        UserGameProgress game = new UserGameProgress { GameId = 1, GameTitle = "Test Game", ConsoleName = "SNES", ImageBoxArt = "https://media.example/box.png" };
        game.Achievements.AddRange(achievements);
        return game;
    }

    [Test]
    public async Task TheGameEvent_CarriesTheAchievementListAndImages()
    {
        Hub.PublishGame(GameWith(new Achievement { Id = 7, Title = "First Steps", Points = 5, DateEarned = DateTime.UtcNow }, new Achievement { Id = 8, Title = "Locked" }));

        using HttpResponseMessage events = await _client.GetAsync("/events", HttpCompletionOption.ResponseHeadersRead);
        using StreamReader reader = new StreamReader(await events.Content.ReadAsStreamAsync());

        Assert.That(await NextEvent(reader, "game"), Does.Contain("\"boxArt\":\"https://media.example/box.png\"")
            .And.Contain("\"achievements\":[{\"id\":7,\"title\":\"First Steps\"")
            .And.Contain("\"id\":8,\"title\":\"Locked\"")
            .And.Contain("\"earnedAt\":null"), "only the locked achievement has no earnedAt");
    }

    [Test]
    public async Task Focus_StartsOnTheFirstLockedAchievement_AndOnlyLockedOnesCanBePicked()
    {
        Hub.PublishGame(GameWith(
            new Achievement { Id = 1, Title = "Done", DateEarned = DateTime.UtcNow },
            new Achievement { Id = 2, Title = "Next up" },
            new Achievement { Id = 3, Title = "Later" }));

        using HttpResponseMessage events = await _client.GetAsync("/events", HttpCompletionOption.ResponseHeadersRead);
        using StreamReader reader = new StreamReader(await events.Content.ReadAsStreamAsync());
        Assert.That(await NextEvent(reader, "focus"), Does.Contain("\"id\":2"));

        Assert.That((await _client.PostAsync("/focus/3", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await NextEvent(reader, "focus"), Does.Contain("\"id\":3"));

        Assert.That((await _client.PostAsync("/focus/1", null)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "an unlocked achievement can't be focused");
        Assert.That(Hub.Focus?.Id, Is.EqualTo(3));
    }

    [Test]
    public async Task AnUnlockedFocus_MovesOn_AndAFinishedGameHasNone()
    {
        DateTime now = DateTime.UtcNow;
        Hub.PublishGame(GameWith(new Achievement { Id = 2 }, new Achievement { Id = 3 }));
        Hub.PublishGame(GameWith(new Achievement { Id = 2, DateEarned = now }, new Achievement { Id = 3 }));
        Assert.That(Hub.Focus?.Id, Is.EqualTo(3));

        Hub.PublishGame(GameWith(new Achievement { Id = 2, DateEarned = now }, new Achievement { Id = 3, DateEarned = now }));
        Assert.That(Hub.Focus, Is.Null);

        using HttpResponseMessage events = await _client.GetAsync("/events", HttpCompletionOption.ResponseHeadersRead);
        using StreamReader reader = new StreamReader(await events.Content.ReadAsStreamAsync());
        Assert.That(await NextEvent(reader, "focus"), Is.EqualTo("null"), "a page opened now must hide the focus");
    }

    [Test]
    public async Task TheOverlayPages_AreServed()
    {
        foreach (string page in new[] { "/", "/alerts.html", "/progress.html", "/focus.html", "/achievements.html", "/recent.html", "/user.html", "/media.html", "/overlay.js", "/overlay.css" })
        {
            Assert.That((await _client.GetAsync(page)).StatusCode, Is.EqualTo(HttpStatusCode.OK), page);
        }
    }
}
