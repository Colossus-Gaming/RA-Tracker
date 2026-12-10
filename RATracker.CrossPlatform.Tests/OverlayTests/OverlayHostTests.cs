using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using RATracker.Models;
using RATracker.Overlays;
using RATracker.WPF.Models;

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

    // ---- Alerts: the custom videos, the layout editor, the subset test alerts --------------------------------

    // A video file of its own in the test's data folder. The bytes needn't be a real video: the host only serves them.
    private static string VideoFile(string name, byte[] bytes)
    {
        string folder = Directory.CreateDirectory(Path.Combine(TestEnvironment.DataDirectory, "video-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        string file = Path.Combine(folder, name);
        File.WriteAllBytes(file, bytes);
        return file;
    }

    private static byte[] Bytes(int count, byte seed) => Enumerable.Range(0, count).Select(i => (byte)(i * 7 + seed)).ToArray();

    // Publishes settings with this achievement video, as the app does when one is picked.
    private AppSettings PublishVideo(string path, bool enabled = true)
    {
        AppSettings settings = new();
        settings.AlertsOverlay.AchievementVideo.Path = path;
        settings.AlertsOverlay.AchievementVideo.Enabled = enabled;
        Hub.PublishSettings(settings);
        return settings;
    }

    [Test]
    public async Task TheAlertVideo_IsServed_WithRanges_AndARevalidatingETag()
    {
        byte[] bytes = Bytes(5000, 1);
        string file = VideoFile("alert.webm", bytes);
        PublishVideo(file);

        HttpResponseMessage whole = await _client.GetAsync("/video/achievement?v=anything");
        Assert.Multiple(() =>
        {
            Assert.That(whole.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(whole.Content.Headers.ContentType?.MediaType, Is.EqualTo("video/webm"));
            Assert.That(whole.Headers.AcceptRanges, Does.Contain("bytes"));
            Assert.That(whole.Headers.CacheControl?.NoCache, Is.True, "the browser asks again, so a replaced file comes through");
        });
        Assert.That(await whole.Content.ReadAsByteArrayAsync(), Is.EqualTo(bytes));

        HttpRequestMessage part = new(HttpMethod.Get, "/video/achievement");
        part.Headers.Range = new RangeHeaderValue(1000, 1099);
        HttpResponseMessage range = await _client.SendAsync(part);
        Assert.That(range.StatusCode, Is.EqualTo(HttpStatusCode.PartialContent), "<video> seeks with ranges");
        Assert.That(range.Content.Headers.ContentRange?.ToString(), Is.EqualTo("bytes 1000-1099/5000"));
        Assert.That(await range.Content.ReadAsByteArrayAsync(), Is.EqualTo(bytes[1000..1100]));

        HttpRequestMessage again = new(HttpMethod.Get, "/video/achievement");
        again.Headers.IfNoneMatch.Add(whole.Headers.ETag!);
        Assert.That((await _client.SendAsync(again)).StatusCode, Is.EqualTo(HttpStatusCode.NotModified));

        // The streamer renders the video again, into the same file.
        byte[] replaced = Bytes(6000, 2);
        File.WriteAllBytes(file, replaced);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
        HttpRequestMessage changed = new(HttpMethod.Get, "/video/achievement");
        changed.Headers.IfNoneMatch.Add(whole.Headers.ETag!);
        HttpResponseMessage fresh = await _client.SendAsync(changed);
        Assert.That(fresh.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await fresh.Content.ReadAsByteArrayAsync(), Is.EqualTo(replaced));
    }

    [Test]
    public async Task TheMasteryVideo_IsServed_AsAnMp4()
    {
        AppSettings settings = new();
        (settings.AlertsOverlay.MasteryVideo.Path, settings.AlertsOverlay.MasteryVideo.Enabled) = (VideoFile("mastered.MP4", Bytes(300, 3)), true);
        Hub.PublishSettings(settings);

        HttpResponseMessage response = await _client.GetAsync("/video/mastery");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("video/mp4"));
        Assert.That((await _client.GetAsync("/video/achievement")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "no achievement video");
    }

    [Test]
    public async Task NoAlertVideo_IsServed_WithoutOne_OrSwitchedOff_OrMissing_OrNotAVideo()
    {
        Hub.PublishSettings(new AppSettings());
        Assert.That((await _client.GetAsync("/video/achievement")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "none chosen");

        string file = VideoFile("alert.webm", Bytes(100, 4));
        PublishVideo(file, enabled: false);
        Assert.That((await _client.GetAsync("/video/achievement")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "switched off");

        PublishVideo(Path.Combine(Path.GetDirectoryName(file)!, "gone.webm"));
        Assert.That((await _client.GetAsync("/video/achievement")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "missing");

        PublishVideo(VideoFile("notes.txt", Bytes(100, 5)));
        Assert.That((await _client.GetAsync("/video/achievement")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "not a video file");

        PublishVideo("alert.webm");
        Assert.That((await _client.GetAsync("/video/achievement")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound), "a relative path");
    }

    [Test]
    public async Task OnlyTheChosenFile_CanBeReached_WhateverTheUrlSays()
    {
        byte[] bytes = Bytes(100, 6);
        string file = VideoFile("alert.webm", bytes);
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(file)!, "secret.webm"), "secret");
        PublishVideo(file);

        foreach (string url in new[]
        {
            "/video/other", "/video/Achievement", "/video/achievement.webm", "/video/secret.webm",
            "/video/..%2Fsettings.json", "/video/%2e%2e%2f%2e%2e%2fsettings.json", "/video/achievement%2F..%2Fsecret.webm",
            "/video/achievement%5C..%5Csecret.webm", "/video/" + Uri.EscapeDataString(file), "/video/achievement/secret.webm",
            "/video/achievement/../../settings.json", "/video", "/video/",
        })
        {
            HttpResponseMessage response = await _client.GetAsync(url);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound), url);
        }

        // Anything in the query is ignored: it is still the chosen file.
        HttpResponseMessage queried = await _client.GetAsync("/video/achievement?path=" + Uri.EscapeDataString(Path.Combine(Path.GetDirectoryName(file)!, "secret.webm")));
        Assert.That(await queried.Content.ReadAsByteArrayAsync(), Is.EqualTo(bytes));
    }

    [Test]
    public async Task ThePagesGetAVideoUrl_ThatChangesWithTheFile_NeverItsPath()
    {
        string file = VideoFile("alert.webm", Bytes(100, 7));
        PublishVideo(file);

        using HttpResponseMessage events = await _client.GetAsync("/events", HttpCompletionOption.ResponseHeadersRead);
        using StreamReader reader = new(await events.Content.ReadAsStreamAsync());
        string first = await NextEvent(reader, "settings");
        JsonElement alerts = JsonDocument.Parse(first).RootElement.GetProperty("alerts");
        string src = alerts.GetProperty("achievementVideo").GetProperty("src").GetString()!;

        Assert.That(src, Does.StartWith("/video/achievement?v="));
        Assert.That(alerts.GetProperty("masteryVideo").GetProperty("src").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(first, Does.Not.Contain(Path.GetFileName(Path.GetDirectoryName(file)!)).And.Not.Contain("alert.webm")
            .And.Not.Contain(JsonSerializer.Serialize(file).Trim('"')), "no path, nor any part of it");
        Assert.That((await _client.GetAsync(src)).StatusCode, Is.EqualTo(HttpStatusCode.OK));

        File.WriteAllBytes(file, Bytes(200, 8));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
        PublishVideo(file);
        string second = JsonDocument.Parse(await NextEvent(reader, "settings")).RootElement
            .GetProperty("alerts").GetProperty("achievementVideo").GetProperty("src").GetString()!;
        Assert.That(second, Is.Not.EqualTo(src), "a new URL, so the page loads the new file");
    }

    private HttpRequestMessage Layout(object change, string? origin = "own")
    {
        HttpRequestMessage request = new(HttpMethod.Post, "/alerts/layout") { Content = JsonContent.Create(change) };
        if (origin != null)
        {
            request.Headers.Add("Origin", origin == "own" ? _client.BaseAddress!.GetLeftPart(UriPartial.Authority) : origin);
        }
        return request;
    }

    [Test]
    public async Task TheLayoutEditor_MovesThePanelAndTheVideos_AndThePagesGetItLive()
    {
        AppSettings settings = new();
        Hub.PublishSettings(settings, "Bonus");
        using HttpResponseMessage events = await _client.GetAsync("/events", HttpCompletionOption.ResponseHeadersRead);
        using StreamReader reader = new(await events.Content.ReadAsStreamAsync());
        await NextEvent(reader, "settings");

        Assert.That((await _client.SendAsync(Layout(new { left = 60, top = -5 }))).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        JsonElement moved = JsonDocument.Parse(await NextEvent(reader, "settings")).RootElement;
        Assert.That((moved.GetProperty("alerts").GetProperty("left").GetDouble(), moved.GetProperty("alerts").GetProperty("top").GetDouble()), Is.EqualTo((60.0, -5.0)));
        Assert.That(moved.GetProperty("achievements").GetProperty("set").GetString(), Is.EqualTo("Bonus"), "the Achievement List keeps its set");

        Assert.That((await _client.SendAsync(Layout(new { video = "mastery", x = -120.5, y = 30, scale = 2.3333 }))).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        await NextEvent(reader, "settings");
        Assert.That((settings.AlertsOverlay.MasteryVideo.X, settings.AlertsOverlay.MasteryVideo.Y, settings.AlertsOverlay.MasteryVideo.Scale), Is.EqualTo((-120.5, 30.0, 2.33)));
        Assert.That((settings.AlertsOverlay.Left, settings.AlertsOverlay.AchievementVideo.X), Is.EqualTo((60.0, 0.0)), "the rest stays");

        await _client.SendAsync(Layout(new { video = "achievement", scale = 50 }));
        await _client.SendAsync(Layout(new { video = "achievement", scale = 0 }));
        Assert.That(settings.AlertsOverlay.AchievementVideo.Scale, Is.EqualTo(0.05), "kept within 0.05 and 10");
    }

    [Test]
    public async Task TheLayoutEditor_TakesJsonFromThisAppsPagesOnly_AndNoNonsense()
    {
        AppSettings settings = new();
        Hub.PublishSettings(settings);

        Assert.That((await _client.SendAsync(Layout(new { left = 99 }, "https://example.com"))).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "another website");
        Assert.That((await _client.SendAsync(Layout(new { left = 99 }, "null"))).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "a sandboxed page");
        HttpRequestMessage form = new(HttpMethod.Post, "/alerts/layout") { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["left"] = "99" }) };
        Assert.That((await _client.SendAsync(form)).StatusCode, Is.EqualTo(HttpStatusCode.UnsupportedMediaType), "a cross-site form post");
        HttpRequestMessage text = new(HttpMethod.Post, "/alerts/layout") { Content = new StringContent("{\"left\":99}", Encoding.UTF8, "text/plain") };
        Assert.That((await _client.SendAsync(text)).StatusCode, Is.EqualTo(HttpStatusCode.UnsupportedMediaType), "a cross-site no-cors post");

        foreach (object nonsense in new object[] { new { video = "other", x = 5 }, new { x = 5 }, new { left = 1e9 }, new { video = "mastery", scale = -1e300 } })
        {
            Assert.That((await _client.SendAsync(Layout(nonsense))).StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), JsonSerializer.Serialize(nonsense));
        }
        Assert.That((settings.AlertsOverlay.Left, settings.AlertsOverlay.MasteryVideo.Scale), Is.EqualTo((20.0, 1.0)), "nothing changed");
    }

    [Test]
    public async Task TheSubsetTestAlerts_CarryTheirSetAndItsType()
    {
        using HttpResponseMessage events = await _client.GetAsync("/events", HttpCompletionOption.ResponseHeadersRead);
        using StreamReader reader = new(await events.Content.ReadAsStreamAsync());

        Assert.That((await _client.PostAsync("/test/subset-unlock", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        JsonElement unlock = JsonDocument.Parse(await NextEvent(reader, "unlock")).RootElement;
        Assert.That((unlock.GetProperty("set").GetString(), unlock.GetProperty("setType").GetString()), Is.EqualTo(("Bonus", "Bonus")));

        // No game yet: a sample Bonus set.
        Assert.That((await _client.PostAsync("/test/subset-mastery", null)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        JsonElement sample = JsonDocument.Parse(await NextEvent(reader, "mastery")).RootElement;
        Assert.That((sample.GetProperty("set").GetString(), sample.GetProperty("setType").GetString()), Is.EqualTo(("Bonus", "Bonus")));

        // The current game's first subset, with its own count and points.
        UserGameProgress game = GameWith(
            new Achievement { Id = 1, Points = 5, SetId = 10, SetType = AchievementSetType.Core },
            new Achievement { Id = 2, Points = 10, SetId = 11, SetName = "Speedrun Showcase", SetType = AchievementSetType.Challenge },
            new Achievement { Id = 3, Points = 25, SetId = 11, SetName = "Speedrun Showcase", SetType = AchievementSetType.Challenge });
        game.AchievementSets.Add(new AchievementSetProgress { SetId = 10, SetName = "Core", SetType = AchievementSetType.Core, TotalAchievements = 1 });
        game.AchievementSets.Add(new AchievementSetProgress { SetId = 11, SetName = "Speedrun Showcase", SetType = AchievementSetType.Challenge, TotalAchievements = 2 });
        Hub.PublishGame(game);
        await _client.PostAsync("/test/subset-mastery", null);
        JsonElement mastery = JsonDocument.Parse(await NextEvent(reader, "mastery")).RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(mastery.GetProperty("title").GetString(), Is.EqualTo("Test Game"));
            Assert.That((mastery.GetProperty("set").GetString(), mastery.GetProperty("setType").GetString()), Is.EqualTo(("Speedrun Showcase", "Challenge")));
            Assert.That((mastery.GetProperty("achievements").GetInt32(), mastery.GetProperty("points").GetInt32()), Is.EqualTo((2, 35)));
        });

        // A real mastery is the core set's.
        await _client.PostAsync("/test/mastery", null);
        JsonElement core = JsonDocument.Parse(await NextEvent(reader, "mastery")).RootElement;
        Assert.That((core.GetProperty("set").ValueKind, core.GetProperty("setType").GetString()), Is.EqualTo((JsonValueKind.Null, "Core")));
    }
}
