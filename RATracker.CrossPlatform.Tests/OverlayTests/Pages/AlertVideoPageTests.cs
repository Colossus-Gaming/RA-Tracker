using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RATracker.Models;
using RATracker.WPF.Models;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>
/// alerts.html with a custom video, as the host serves it, and the layout editor (?preview&amp;edit). The video is a
/// short VP8 WebM the browser records here (canvas + MediaRecorder), since Playwright's Chromium, like OBS's, plays
/// WebM; nothing big is committed. The page's own clock runs: a video's timeline can't be paused from outside, so the
/// tests wait on the page's alertcue events instead.
/// </summary>
[TestFixture]
public class AlertVideoPageTests : PageFixture
{
    private const int VideoMilliseconds = 1600;
    private static byte[]? _webm;

    public AlertVideoPageTests() : base(800, 200) { }

    private ILocator Cards => Page.Locator("#stage .card");

    private static Achievement Achievement(int id) => SampleData.Game().Achievements.Single(a => a.Id == id);

    // Records what the page shows at each of its alert cues (in, out, end) and when its video starts playing.
    private const string Watch = @"() => {
        window.alertLog = [];
        const look = () => {
            const card = document.querySelector('#stage .card'), video = document.getElementById('video');
            const box = video.getBoundingClientRect(), frames = card?.getAnimations().at(-1)?.effect.getKeyframes();
            return { cardIn: card ? card.classList.contains('in') : null, opacity: card ? getComputedStyle(card).opacity : null,
                     videoOn: video.classList.contains('on'), muted: video.muted, volume: video.volume, left: box.left, top: box.top, width: box.width, videoWidth: video.videoWidth,
                     from: frames ? String(frames[0].transform) : null, to: frames ? String(frames[1].transform) : null };
        };
        document.addEventListener('alertcue', e => window.alertLog.push({ ...e.detail, ...look() }));
        document.addEventListener('playing', () => window.alertLog.push({ cue: 'playing', ...look() }), true);
    }";

    /// <summary>A video file of its own (the shared recording), in the test's data folder.</summary>
    private async Task<string> VideoFileAsync(string name = "alert.webm")
    {
        _webm ??= Convert.FromBase64String(await Page.EvaluateAsync<string>(@"async ms => {
            const canvas = Object.assign(document.createElement('canvas'), { width: 160, height: 90 });
            const context = canvas.getContext('2d');
            const recorder = new MediaRecorder(canvas.captureStream(30), { mimeType: 'video/webm;codecs=vp8' });
            const chunks = [];
            recorder.ondataavailable = e => chunks.push(e.data);
            const stopped = new Promise(resolve => recorder.onstop = resolve);
            recorder.start();
            const start = performance.now();
            await new Promise(resolve => {
                const draw = () => {
                    const t = performance.now() - start;
                    context.fillStyle = `hsl(${t / 4}, 70%, 50%)`;
                    context.fillRect(0, 0, 160, 90);
                    if (t < ms) requestAnimationFrame(draw); else resolve();
                };
                draw();
            });
            recorder.stop();
            await stopped;
            const bytes = new Uint8Array(await new Blob(chunks).arrayBuffer());
            let text = '';
            for (const b of bytes) text += String.fromCharCode(b);
            return btoa(text);
        }", VideoMilliseconds));
        string folder = Directory.CreateDirectory(Path.Combine(TestEnvironment.DataDirectory, "alert-video-" + Guid.NewGuid().ToString("N")[..8])).FullName;
        string file = Path.Combine(folder, name);
        await File.WriteAllBytesAsync(file, _webm);
        return file;
    }

    private static void UseVideo(AlertVideoSettings video, string file, Action<AlertVideoSettings>? change = null)
    {
        (video.Enabled, video.Path) = (true, file);
        change?.Invoke(video);
    }

    private async Task<JsonElement[]> LogAsync(IPage? page = null) =>
        (await (page ?? Page).EvaluateAsync<JsonElement>("() => window.alertLog")).EnumerateArray().ToArray();

    // A video that stalls for a moment (a slow CI runner) fires 'playing' again when it goes on; the page starts it once
    // per alert, so only an alert's first 'playing' counts.
    private static string[] Cues(IEnumerable<JsonElement> log)
    {
        List<string> cues = new();
        foreach (string cue in log.Select(e => e.GetProperty("cue").GetString()!))
        {
            if (cue != "playing" || cues.LastIndexOf("playing") <= cues.LastIndexOf("end"))
            {
                cues.Add(cue);
            }
        }
        return cues.ToArray();
    }

    private static JsonElement Cue(IEnumerable<JsonElement> log, string cue) => log.First(e => e.GetProperty("cue").GetString() == cue);

    private Task UntilCuesAsync(string cue, int count, IPage? page = null) =>
        (page ?? Page).WaitForFunctionAsync("([cue, count]) => window.alertLog.filter(e => e.cue === cue).length >= count", new object[] { cue, count });

    [Test]
    public async Task AVideoAlert_PlaysTheVideo_AndThePanelComesAndGoes_AtItsInAndOutTimes()
    {
        string file = await VideoFileAsync();
        PushSettings(s => UseVideo(s.AlertsOverlay.AchievementVideo, file, v =>
        {
            (v.X, v.Y, v.Scale) = (30, -10, 1.5);
            (v.InTime, v.OutTime, v.InSpeed, v.OutSpeed) = (400, 1000, 0, 0);
        }));
        await Page.AddInitScriptAsync("(" + Watch + ")()");
        await OpenAsync("alerts.html");

        Hub.PublishUnlock(Achievement(104));
        await UntilCuesAsync("end", 1);
        JsonElement[] log = await LogAsync();

        Assert.That(Cues(log), Is.EqualTo(new[] { "playing", "in", "out", "end" }), "the panel comes in, then leaves, then the alert ends");
        JsonElement playing = Cue(log, "playing"), @in = Cue(log, "in"), @out = Cue(log, "out");
        Assert.Multiple(() =>
        {
            Assert.That((playing.GetProperty("cardIn").GetBoolean(), playing.GetProperty("opacity").GetString()), Is.EqualTo((false, "0")), "hidden while the video starts");
            Assert.That(@in.GetProperty("time").GetDouble(), Is.InRange(400, 400 + 250), "in at the video's In time");
            Assert.That(@out.GetProperty("time").GetDouble(), Is.InRange(1000, 1000 + 250), "out at the video's Out time");
            Assert.That(@in.GetProperty("videoOn").GetBoolean(), Is.True, "the video shows");
            Assert.That((@in.GetProperty("left").GetDouble(), @in.GetProperty("top").GetDouble()), Is.EqualTo((30.0, -10.0)), "at its X and Y");
            Assert.That(@in.GetProperty("width").GetDouble(), Is.EqualTo(@in.GetProperty("videoWidth").GetDouble() * 1.5).Within(0.5), "1.5 times its own width");
            Assert.That(@in.GetProperty("videoWidth").GetDouble(), Is.EqualTo(160));
        });
        await Expect(Cards).ToHaveCountAsync(0);
        Assert.That(await Page.EvaluateAsync<bool>("() => document.getElementById('video').classList.contains('on')"), Is.False, "the video goes when the alert ends");
    }

    [Test]
    public void APlayingAgainAfterAStall_CountsOnce_ButTheNextAlertsCounts()
    {
        JsonElement[] log = JsonSerializer.Deserialize<JsonElement[]>("""
            [{"cue":"playing"},{"cue":"in"},{"cue":"out"},{"cue":"playing"},{"cue":"end"},{"cue":"playing"},{"cue":"in"}]
            """)!;

        Assert.That(Cues(log), Is.EqualTo(new[] { "playing", "in", "out", "end", "playing", "in" }));
    }

    // OBS lets a page play sound unasked (as this browser does); a browser that won't plays the video muted all the same.
    [TestCase(0, false, true, 0.0)]
    [TestCase(50, false, false, 0.5)]
    [TestCase(80, true, true, 0.8)]
    public async Task AVideo_PlaysAtItsVolume_OrMutedWhereSoundIsBlocked(int volume, bool blocked, bool muted, double level)
    {
        string file = await VideoFileAsync();
        PushSettings(s => UseVideo(s.AlertsOverlay.AchievementVideo, file, v =>
        {
            (v.InTime, v.OutTime, v.InSpeed, v.OutSpeed, v.Volume) = (200, 600, 0, 0, volume);
        }));
        if (blocked)
        {
            await Page.AddInitScriptAsync(@"(() => {
                const play = HTMLMediaElement.prototype.play;
                HTMLMediaElement.prototype.play = function () {
                    return this.muted ? play.call(this) : Promise.reject(new DOMException('no sound unasked', 'NotAllowedError'));
                };
            })()");
        }
        await Page.AddInitScriptAsync("(" + Watch + ")()");
        await OpenAsync("alerts.html");

        Hub.PublishUnlock(Achievement(104));
        await UntilCuesAsync("end", 1);
        JsonElement[] log = await LogAsync();

        Assert.That(Cues(log), Is.EqualTo(new[] { "playing", "in", "out", "end" }), "the video carries the alert, not the built-in animation");
        JsonElement @in = Cue(log, "in");
        Assert.That((@in.GetProperty("muted").GetBoolean(), @in.GetProperty("volume").GetDouble()), Is.EqualTo((muted, level)));
    }

    [TestCase("Left", "translate(200px, 0px)", "Down", "translate(0px, 200px)")]
    [TestCase("Up", "translate(0px, 200px)", "Right", "translate(200px, 0px)")]
    [TestCase("STATIC", "none", "UP", "translate(0px, -200px)")] // the WPF app's old upper-case spellings
    public async Task TheCues_MoveThePanel_InTheirDirections(string inDirection, string from, string outDirection, string to)
    {
        string file = await VideoFileAsync();
        PushSettings(s => UseVideo(s.AlertsOverlay.MasteryVideo, file, v =>
        {
            (v.InTime, v.OutTime, v.InSpeed, v.OutSpeed) = (200, 900, 300, 300);
            (v.InDirection, v.OutDirection) = (inDirection, outDirection);
        }));
        await Page.AddInitScriptAsync("(" + Watch + ")()");
        await OpenAsync("alerts.html");

        Hub.PublishTestMastery();
        await UntilCuesAsync("end", 1);
        JsonElement[] log = await LogAsync();

        Assert.That((Cue(log, "in").GetProperty("from").GetString(), Cue(log, "in").GetProperty("to").GetString()), Is.EqualTo((from, "none")));
        Assert.That((Cue(log, "out").GetProperty("from").GetString(), Cue(log, "out").GetProperty("to").GetString()), Is.EqualTo(("none", to)));
        Assert.That(Cue(log, "in").GetProperty("kind").GetString(), Is.EqualTo("mastery"));
    }

    [Test]
    public async Task AVideoShorterThanItsOutTime_StillTakesThePanelAway()
    {
        string file = await VideoFileAsync();
        PushSettings(s => UseVideo(s.AlertsOverlay.AchievementVideo, file, v => v.OutTime = 60_000));
        await Page.AddInitScriptAsync("(" + Watch + ")()");
        await OpenAsync("alerts.html");

        Hub.PublishUnlock(Achievement(104));
        await UntilCuesAsync("end", 1);

        JsonElement[] log = await LogAsync();
        Assert.That(Cues(log), Is.EqualTo(new[] { "playing", "in", "out", "end" }));
        Assert.That(Cue(log, "out").GetProperty("time").GetDouble(), Is.LessThan(VideoMilliseconds + 300), "when the video ended");
    }

    [Test]
    public async Task AQueuedAlert_WaitsForTheVideoAlertBeforeIt()
    {
        string file = await VideoFileAsync();
        PushSettings(s => UseVideo(s.AlertsOverlay.AchievementVideo, file, v => (v.InTime, v.OutTime) = (100, 600)));
        await Page.AddInitScriptAsync("(" + Watch + ")()");
        await OpenAsync("alerts.html");

        Hub.PublishUnlock(Achievement(104));
        Hub.PublishUnlock(Achievement(105));
        await UntilCuesAsync("end", 2);

        JsonElement[] log = (await LogAsync()).Where(e => e.GetProperty("cue").GetString() != "playing").ToArray();
        Assert.That(Cues(log), Is.EqualTo(new[] { "in", "out", "end", "in", "out", "end" }), "one alert at a time");
    }

    [TestCase("missing")]
    [TestCase("broken")]
    public async Task AVideoThatCantPlay_FallsBackToTheBuiltInAnimation(string trouble)
    {
        string file = await VideoFileAsync();
        PushSettings(s => UseVideo(s.AlertsOverlay.AchievementVideo, file));
        // After the settings were sent: the page has a URL for the video, which no longer gives one.
        if (trouble == "missing") File.Delete(file);
        else await File.WriteAllBytesAsync(file, new byte[] { 0x1a, 0x45, 0xdf, 0xa3, 1, 2, 3, 4, 5, 6, 7, 8 });
        await Page.AddInitScriptAsync("(" + Watch + ")()");
        await OpenAsync("alerts.html?seconds=1");

        Hub.PublishUnlock(Achievement(104));

        await Expect(Cards).ToHaveClassAsync(new Regex(@"\bin\b"));
        await Expect(Cards.Locator(".title")).ToHaveTextAsync("Castle Crasher");
        await UntilCuesAsync("end", 1);
        JsonElement[] log = await LogAsync();
        Assert.That(Cues(log), Is.EqualTo(new[] { "end" }), "no video played; the panel came and went on its own");
        await Expect(Cards).ToHaveCountAsync(0);
    }

    // ---- The layout editor ------------------------------------------------------------------------------------

    [Test]
    public async Task TheLayoutEditor_IsThereOnlyInThePreview()
    {
        await OpenAsync("alerts.html?edit");
        await Page.WaitForFunctionAsync("() => Object.keys(pushed).length > 0");
        await Expect(Page.Locator("#editor")).ToHaveCountAsync(0);
        Assert.That(await IsClearAsync(Page), Is.True, "the live page draws nothing");

        await OpenAsync("alerts.html?preview&edit");
        await Expect(Page.Locator("#editor")).ToBeVisibleAsync();
        await Expect(Cards).ToHaveCountAsync(1);
        await Expect(Cards).ToHaveCSSAsync("opacity", "1"); // pinned
        await Expect(Page.Locator("#readout")).ToContainTextAsync("OBS source  800 × 200");
    }

    [Test]
    public async Task DraggingThePanel_SavesItsPlace_AndOBSGetsItLive()
    {
        AppSettings settings = PushSettings();
        await Page.SetViewportSizeAsync(1000, 500);
        IPage obs = await NewPageAsync();
        await OpenAsync("alerts.html", obs);
        await OpenAsync("alerts.html?preview&edit");
        await Expect(Cards).ToHaveCSSAsync("left", "20px");

        LocatorBoundingBoxResult box = (await Cards.BoundingBoxAsync())!;
        await DragAsync(box.X + 200, box.Y + 40, 60, 25);

        await obs.WaitForFunctionAsync("() => pushed.left === 80 && pushed.top === 45");
        Assert.That((settings.AlertsOverlay.Left, settings.AlertsOverlay.Top), Is.EqualTo((80.0, 45.0)), "saved");
        await Expect(Cards).ToHaveCSSAsync("left", "80px");
        await Expect(Page.Locator("#readout")).ToContainTextAsync("panel  80, 45");
        await ShotAsync();

        // OBS's next alert is there.
        Hub.PublishUnlock(Achievement(104));
        await Expect(obs.Locator("#stage .card")).ToHaveCSSAsync("left", "80px");
        await Expect(obs.Locator("#stage .card")).ToHaveCSSAsync("top", "45px");
    }

    [Test]
    public async Task DraggingAndScalingAVideo_SavesIt_ForTheChosenKind()
    {
        string achievement = await VideoFileAsync("unlock.webm"), mastery = await VideoFileAsync("mastered.webm");
        AppSettings settings = PushSettings(s =>
        {
            UseVideo(s.AlertsOverlay.AchievementVideo, achievement, v => (v.X, v.Y) = (600, 20));
            UseVideo(s.AlertsOverlay.MasteryVideo, mastery, v => (v.X, v.Y) = (600, 200));
        });
        await Page.SetViewportSizeAsync(1000, 500);
        IPage obs = await NewPageAsync();
        await OpenAsync("alerts.html", obs);
        await OpenAsync("alerts.html?preview&edit");
        ILocator video = Page.Locator("#video");
        await Page.WaitForFunctionAsync("() => document.getElementById('video').videoWidth > 0 && !document.getElementById('video').paused");
        await Expect(video).ToHaveCSSAsync("left", "600px");

        await DragAsync(680, 60, -40, 30); // on the video, away from the panel
        await obs.WaitForFunctionAsync("() => pushed.achievementVideo.x === 560 && pushed.achievementVideo.y === 50");

        await Page.Mouse.MoveAsync(600, 90);
        await Page.Mouse.WheelAsync(0, -100);
        await obs.WaitForFunctionAsync("() => pushed.achievementVideo.scale === 1.05");
        await Expect(video).ToHaveCSSAsync("width", "168px");
        await Expect(Page.Locator("#readout")).ToContainTextAsync("video  560, 50  × 1.05");
        await ShotAsync("achievement");

        await Page.Locator("#kind").SelectOptionAsync("mastery");
        await Page.WaitForFunctionAsync("() => document.getElementById('video').videoWidth > 0 && /mastery/.test(document.getElementById('video').src)");
        await Expect(video).ToHaveCSSAsync("top", "200px");
        await Expect(Cards).ToHaveClassAsync(new Regex(@"\bmastery\b"));
        await DragAsync(680, 240, 20, -100);
        await obs.WaitForFunctionAsync("() => pushed.masteryVideo.x === 620 && pushed.masteryVideo.y === 100");
        await ShotAsync("mastery");

        Assert.Multiple(() =>
        {
            Assert.That((settings.AlertsOverlay.AchievementVideo.X, settings.AlertsOverlay.AchievementVideo.Y, settings.AlertsOverlay.AchievementVideo.Scale),
                Is.EqualTo((560.0, 50.0, 1.05)));
            Assert.That((settings.AlertsOverlay.MasteryVideo.X, settings.AlertsOverlay.MasteryVideo.Y, settings.AlertsOverlay.MasteryVideo.Scale),
                Is.EqualTo((620.0, 100.0, 1.0)));
            Assert.That((settings.AlertsOverlay.Left, settings.AlertsOverlay.Top), Is.EqualTo((20.0, 20.0)), "the panel stayed");
        });
    }

    private async Task DragAsync(double x, double y, double dx, double dy)
    {
        await Page.Mouse.MoveAsync((float)x, (float)y);
        await Page.Mouse.DownAsync();
        await Page.Mouse.MoveAsync((float)(x + dx), (float)(y + dy), new() { Steps = 5 });
        await Page.Mouse.UpAsync();
    }
}
