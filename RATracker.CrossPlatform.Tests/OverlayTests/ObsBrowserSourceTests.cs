using System.Buffers.Binary;
using System.IO.Compression;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using RATracker.Models;
using RATracker.WPF.Models;
using RATracker.WPF.Services;

namespace RATracker.Tests.OverlayTests;

/// <summary>
/// What a streamer sees: every overlay page in an OBS Browser source, at the size the control page gives,
/// over a green backdrop. Explicit: it needs an OBS (obs-websocket 5) at RAT_OBS_URL with RAT_OBS_PASSWORD,
/// the layout manager's variables, so one private OBS serves both; deliberately not OBS_WEBSOCKET_URL, which
/// can name a shared recorder. It skips an OBS that is streaming, recording, sending the virtual camera or
/// running the replay buffer (or won't say), puts its own scene on air for the run, then puts the old scene
/// back and removes everything it made. Screenshots go to RAT_OBS_OUT (default: the test work folder).
/// </summary>
[TestFixture, Explicit("Needs an OBS to add a scene to"), Category("Obs"), NonParallelizable]
public class ObsBrowserSourceTests
{
    // Each page at its OBS size (as the desktop app lists them), and whether it shows an image.
    private static readonly (string Page, int Width, int Height, bool ShowsImage)[] Pages =
    {
        ("alerts", 800, 200, true),
        ("progress", 600, 120, true),
        ("focus", 1400, 350, true),
        ("achievements", 640, 488, true),
        ("recent", 450, 500, true),
        ("user", 400, 200, false),
        ("media", 640, 480, true),
    };

    // A 16 x 16 magenta square: every image the pages load, easy to find in a screenshot.
    private static readonly byte[] Magenta = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAYAAAAf8/9hAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAAdSURBVDhPY/jP8P8/JZgBXYBUPGrAqAGjBgwWAwDHj/0fguAH8wAAAABJRU5ErkJggg==");

    [Test]
    public async Task EveryPage_DrawsOverATransparentBackground_InABrowserSource()
    {
        if (Environment.GetEnvironmentVariable("RAT_OBS_URL") is not { Length: > 0 } url)
        {
            Assert.Ignore("Set RAT_OBS_URL (and RAT_OBS_PASSWORD) to an OBS this test may add a scene to.");
            return;
        }
        string outDir = Environment.GetEnvironmentVariable("RAT_OBS_OUT") ?? TestContext.CurrentContext.WorkDirectory;
        Directory.CreateDirectory(outDir);
        string scene = "RAT overlays " + Guid.NewGuid().ToString("N")[..6];
        List<Result> results = new();

        using Obs obs = await Obs.Connect(url, Environment.GetEnvironmentVariable("RAT_OBS_PASSWORD"));

        // OBS loads the images itself and can't be routed as a browser test can, so a copy of the sample data
        // points them at this loopback server, which answers every path with the magenta square.
        await using WebApplication images = WebApplication.Create(new[] { "--urls", "http://127.0.0.1:0" });
        images.MapGet("/{**path}", () => Results.Bytes(Magenta, "image/png"));
        await images.StartAsync();
        string server = images.Urls.Single().TrimEnd('/');
        string Local(string image) => image.Replace(SampleData.Media, server);

        UserGameProgress game = SampleData.Game();
        game.BadgeUri = Local(game.BadgeUri);
        game.ImageBoxArt = Local(game.ImageBoxArt);
        game.ImageTitle = Local(game.ImageTitle);
        game.ImageIngame = Local(game.ImageIngame);
        game.Achievements.ForEach(a => a.BadgeUri = Local(a.BadgeUri));
        UserSummary user = SampleData.User();
        user.UserPic = Local(user.UserPic);

        await using LiveHost host = await LiveHost.StartAsync();
        host.Hub.PublishUser(user);
        host.Hub.PublishGame(game); // also focuses the first locked achievement
        Achievement unlock = host.Hub.Focus!;

        string? previous = await ProgramSceneIfNotLive(obs);

        await obs.Call("CreateScene", new { sceneName = scene });
        try
        {
            // On air, as on stream: a browser source may stop drawing while nothing shows it.
            await obs.Call("SetCurrentProgramScene", new { sceneName = scene });
            await obs.Call("CreateInput", new
            {
                sceneName = scene, inputName = scene + " backdrop", inputKind = "color_source_v3",
                inputSettings = new { color = 0xFF00FF00u, width = 1920, height = 1080 }, // ABGR: green
            });
            foreach ((string page, int width, int height, bool showsImage) in Pages)
            {
                string input = scene + " " + page;
                await obs.Call("CreateInput", new
                {
                    sceneName = scene, inputName = input, inputKind = "browser_source",
                    inputSettings = new { url = host.Page(page + ".html").ToString(), width, height },
                });
                // An alert shows only an unlock that arrives while the page is connected (it isn't replayed).
                Action? poke = page == "alerts" ? () => host.Hub.PublishUnlock(unlock) : null;
                Png source = Save(await Settled(obs, input, poke), Path.Combine(outDir, $"overlay-{page}-source.png"));
                Png backdrop = Save(await Screenshot(obs, scene), Path.Combine(outDir, $"overlay-{page}-scene.png"));
                results.Add(Measure(page, showsImage, source, backdrop));
                await obs.Call("RemoveInput", new { inputName = input });
            }
        }
        finally
        {
            await obs.TryCall("SetCurrentProgramScene", new { sceneName = previous });
            await obs.TryCall("RemoveScene", new { sceneName = scene });
            await obs.TryCall("RemoveInput", new { inputName = scene + " backdrop" });
            foreach (var page in Pages)
            {
                await obs.TryCall("RemoveInput", new { inputName = scene + " " + page.Page });
            }
        }

        Assert.Multiple(() =>
        {
            foreach (Result r in results)
            {
                Assert.That(r.Drawn, Is.GreaterThan(0.01), r.Page + ": the page draws something");
                if (r.ShowsImage)
                    Assert.That(r.Image, Is.GreaterThan(1000), r.Page + ": its image loads (magenta pixels)");
                // A panel that fills the source leaves only its box shadow in the margin, so no edge pixel is fully clear.
                Assert.That(r.EdgeAlpha, Is.LessThan(128), r.Page + ": at most a faint shadow along the source's edges (not an opaque background, or content clipped at this size)");
                Assert.That(r.EdgeGreen, Is.EqualTo(1), r.Page + ": the scene shows green all along the source's edges");
                Assert.That(r.ClearNotGreen, Is.Zero, r.Page + ": the scene shows the green backdrop through every fully transparent pixel");
            }
        });
    }

    /// <summary>
    /// How a page came out: the share of the source it drew (alpha 128 and up), its magenta image pixels, the most
    /// opaque pixel along its edges, the share of those edge pixels that are green in the scene, the source's fully
    /// transparent share, and how many of those pixels the scene doesn't show as the backdrop's green.
    /// </summary>
    // Last thing before a test switches scenes, and failing closed: an output OBS won't report on may be live. Only
    // the replay buffer may be missing (it needs setting up), and then it isn't running. The scene to put back.
    private static async Task<string?> ProgramSceneIfNotLive(Obs obs)
    {
        foreach (string output in new[] { "GetStreamStatus", "GetRecordStatus", "GetVirtualCamStatus", "GetReplayBufferStatus" })
        {
            JsonObject? status = await obs.TryCall(output, new { });
            if (status == null && output == "GetReplayBufferStatus")
                continue;
            if ((bool?)status?["outputActive"] != false)
                Assert.Ignore("That OBS is live or won't say (" + output + "), so the test won't switch its scene.");
        }
        JsonObject program = await obs.Call("GetCurrentProgramScene", new { });
        return (string?)(program["sceneName"] ?? program["currentProgramSceneName"]);
    }

    // ---- Custom alert videos ------------------------------------------------------------------------------

    // In the 800 x 200 alerts source: the panel at the left, the 320 x 180 video at the right, not overlapping.
    private const int VideoLeft = 460, VideoTop = 10, VideoWidth = 320, VideoHeight = 180;

    /// <summary>
    /// A custom alert video with an alpha channel in a real Browser source: fully clear around what the video
    /// draws, the panel in at the video's In time (0.8 s) and out at its Out time (2.8 s), nothing left once the
    /// video ends, and its sound in OBS at the volume set (the source's "Control audio via OBS" on). Explicit as
    /// above, plus RAT_OBS_ALPHA_VIDEO: a 4 s, 320 x 180 VP9 WebM with alpha that draws a magenta disc of radius 60
    /// in its middle on a clear background, with a tone. ffmpeg makes one:
    ///   ffmpeg -f lavfi -i "color=c=black@0.0:s=320x180:d=4:r=30,format=rgba,geq=r='255':g='0':b='255':a='if(lt(hypot(X-160\,Y-90)\,60)\,255\,0)'" -f lavfi -i sine=frequency=440:duration=4 -c:v libvpx-vp9 -pix_fmt yuva420p -auto-alt-ref 0 -c:a libopus alpha.webm
    /// </summary>
    [Test]
    public async Task AnAlertVideoWithAlpha_IsClearAroundWhatItDraws_AndCuesThePanel()
    {
        (List<Frame> frames, double loudest) = await PlayAnAlert(VideoOrIgnore("RAT_OBS_ALPHA_VIDEO"), "alpha", volume: 50);
        bool Disc(Frame f) => f.Disc > 2000;
        int firstPanel = frames.FindIndex(f => f.Panel), lastPanel = frames.FindLastIndex(f => f.Panel);
        Assert.Multiple(() =>
        {
            Assert.That(frames.Any(Disc), Is.True, "the video plays: its magenta disc shows");
            Assert.That(frames.Where(Disc).Select(f => f.CornerAlpha), Has.All.EqualTo(0),
                "fully clear around the disc while it plays: the video's alpha channel reaches OBS");
            Assert.That(firstPanel, Is.GreaterThan(0), "the panel comes in");
            Assert.That(frames.Take(Math.Max(firstPanel, 0)).Any(Disc), Is.True, "the video starts before the panel comes in");
            Assert.That(frames.Skip(lastPanel + 1).Any(Disc), Is.True, "the panel leaves before the video ends");
            Assert.That(frames[^1].Drawn, Is.False, "nothing is left once the video has ended");
            Assert.That(loudest, Is.GreaterThan(0.01), "its sound reaches OBS: the source's meter moves");
        });
    }

    /// <summary>
    /// Whether OBS's browser plays an H.264 MP4 alert video at all: RAT_OBS_MP4_VIDEO, any 320 x 180 MP4 of about
    /// 4 s with no clear pixels (ffmpeg -f lavfi -i testsrc=s=320x180:d=4 -c:v libx264 -pix_fmt yuv420p plain.mp4).
    /// The page falls back to its built-in animation for a video it can't play, which draws only the panel.
    /// </summary>
    [Test]
    public async Task AnMp4AlertVideo_Plays()
    {
        (List<Frame> frames, _) = await PlayAnAlert(VideoOrIgnore("RAT_OBS_MP4_VIDEO"), "mp4");
        Assert.That(frames.Max(f => f.VideoCover), Is.GreaterThan(0.9), "the video covers its place in some frame: it plays");
    }

    private static string VideoOrIgnore(string variable)
    {
        if (Environment.GetEnvironmentVariable("RAT_OBS_URL") is not { Length: > 0 })
            Assert.Ignore("Set RAT_OBS_URL (and RAT_OBS_PASSWORD) to an OBS this test may add a scene to.");
        if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 } video || !File.Exists(video))
            Assert.Ignore($"Set {variable} to the video file to try.");
        return Environment.GetEnvironmentVariable(variable)!;
    }

    /// <summary>What one screenshot of the alerts source shows.</summary>
    private sealed record Frame(double Seconds, bool Drawn, bool Panel, int Disc, int CornerAlpha, double VideoCover);

    // An unlock in an alerts source playing this video, watched from the first thing it draws until 6 s later; and
    // the loudest the source's audio meter read meanwhile (0 to 1).
    private static async Task<(List<Frame>, double)> PlayAnAlert(string video, string label, int volume = 0)
    {
        string outDir = Environment.GetEnvironmentVariable("RAT_OBS_OUT") ?? TestContext.CurrentContext.WorkDirectory;
        Directory.CreateDirectory(outDir);
        AppSettings settings = SettingsService.Instance.Settings;
        AlertsOverlaySettings saved = settings.AlertsOverlay;
        settings.AlertsOverlay = new AlertsOverlaySettings
        {
            Left = 20, Top = 20, Width = 400, Badge = "Hidden",
            AchievementVideo = new AlertVideoSettings
            {
                Enabled = true, Path = video, X = VideoLeft, Y = VideoTop, Scale = 1,
                InTime = 800, OutTime = 2800, InSpeed = 0, OutSpeed = 300, InDirection = "Static", OutDirection = "Up", Volume = volume,
            },
        };
        string scene = "RAT alert video " + Guid.NewGuid().ToString("N")[..6];
        string input = scene + " alerts";
        List<Frame> frames = new();
        List<JsonNode> events = new();
        try
        {
            await using LiveHost host = await LiveHost.StartAsync(); // sends these settings to the page
            using Obs obs = await Obs.Connect(Environment.GetEnvironmentVariable("RAT_OBS_URL")!, Environment.GetEnvironmentVariable("RAT_OBS_PASSWORD"),
                events: 1 << 16); // InputVolumeMeters
            string? previous = await ProgramSceneIfNotLive(obs);
            await obs.Call("CreateScene", new { sceneName = scene });
            try
            {
                await obs.Call("SetCurrentProgramScene", new { sceneName = scene });
                await obs.Call("CreateInput", new
                {
                    sceneName = scene, inputName = scene + " backdrop", inputKind = "color_source_v3",
                    inputSettings = new { color = 0xFF00FF00u, width = 1920, height = 1080 }, // ABGR: green
                });
                await obs.Call("CreateInput", new
                {
                    sceneName = scene, inputName = input, inputKind = "browser_source",
                    inputSettings = new { url = host.Page("alerts.html").ToString(), width = 800, height = 200, reroute_audio = true },
                });

                // An alert shows only an unlock that arrives while the page is connected, and OBS says nothing about
                // loading it: give it time, then send one unlock (a second could queue behind the first). Its badge
                // points at this host, so OBS fetches nothing from the internet.
                await Task.Delay(TimeSpan.FromSeconds(4));
                Achievement unlock = SampleData.Game().Achievements.First(a => a.DateEarned == null);
                unlock.BadgeUri = host.Page("no-badge.png").ToString();
                host.Hub.PublishUnlock(unlock);

                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                DateTime? start = null;
                while (DateTime.UtcNow < deadline && (start == null || DateTime.UtcNow - start < TimeSpan.FromSeconds(6)))
                {
                    byte[] png = await Screenshot(obs, input);
                    Frame frame = Look(Png.Decode(png), start == null ? 0 : (DateTime.UtcNow - start.Value).TotalSeconds);
                    if (frame.Drawn && start == null)
                    {
                        start = DateTime.UtcNow;
                    }
                    if (start != null)
                    {
                        frames.Add(frame);
                        if (frames.Count % 5 == 1)
                            Save(png, Path.Combine(outDir, $"alert-video-{label}-{frame.Seconds:0.0}s.png"));
                    }
                    await Task.Delay(100);
                }
                Assert.That(frames, Is.Not.Empty, "the alert drew something within 10 s of the unlock");
                TestContext.WriteLine(string.Join("\n", frames.Select(f => $"{f.Seconds:0.00}s drawn={f.Drawn} panel={f.Panel} disc={f.Disc} corners={f.CornerAlpha} cover={f.VideoCover:0.00}")));
            }
            finally
            {
                await obs.TryCall("SetCurrentProgramScene", new { sceneName = previous });
                await obs.TryCall("RemoveScene", new { sceneName = scene });
                await obs.TryCall("RemoveInput", new { inputName = scene + " backdrop" });
                await obs.TryCall("RemoveInput", new { inputName = input });
                events.AddRange(obs.Events);
            }
        }
        finally
        {
            settings.AlertsOverlay = saved;
        }
        return (frames, Loudest(input, events));
    }

    // The highest level obs-websocket's InputVolumeMeters events gave the input, on any channel.
    private static double Loudest(string input, IEnumerable<JsonNode> events) => events
        .Where(e => (string?)e["eventType"] == "InputVolumeMeters")
        .SelectMany(e => e["eventData"]!["inputs"]!.AsArray())
        .Where(i => (string?)i!["inputName"] == input)
        .SelectMany(i => i!["inputLevelsMul"]!.AsArray().SelectMany(channel => channel!.AsArray()))
        .Select(level => (double)level!)
        .DefaultIfEmpty(0)
        .Max();

    private static Frame Look(Png shot, double seconds)
    {
        bool drawn = false;
        int panel = 0, disc = 0, cover = 0;
        for (int y = 0; y < shot.Height; y++)
        {
            for (int x = 0; x < shot.Width; x++)
            {
                ReadOnlySpan<byte> p = shot[x, y];
                drawn |= p[3] > 0;
                bool inVideo = x >= VideoLeft && x < VideoLeft + VideoWidth && y >= VideoTop && y < VideoTop + VideoHeight;
                if (x >= 30 && x < 410 && y >= 30 && y < 60 && p[3] > 100) panel++; // its background is partly see-through
                if (inVideo && p[3] > 200) cover++;
                if (inVideo && p[3] > 200 && p[0] > 200 && p[1] < 80 && p[2] > 200) disc++;
            }
        }
        // 10 px in from each corner of the video, well outside its disc.
        int corners = new[] { (10, 10), (VideoWidth - 11, 10), (10, VideoHeight - 11), (VideoWidth - 11, VideoHeight - 11) }
            .Max(c => (int)shot[VideoLeft + c.Item1, VideoTop + c.Item2][3]);
        return new Frame(seconds, drawn, panel > 1000, disc, corners, cover / (double)(VideoWidth * VideoHeight));
    }

    private sealed record Result(string Page, bool ShowsImage, double Drawn, int Image, int EdgeAlpha, double EdgeGreen, double Clear, int ClearNotGreen);

    private static Result Measure(string page, bool showsImage, Png source, Png scene)
    {
        int drawn = 0, image = 0, edges = 0, edgeAlpha = 0, edgeGreen = 0, clear = 0, clearNotGreen = 0;
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                ReadOnlySpan<byte> p = source[x, y];
                ReadOnlySpan<byte> behind = scene[x, y]; // the source sits at the scene's top left, unscaled
                if (p[3] >= 128) drawn++;
                if (p[3] == 255 && p[0] >= 200 && p[1] <= 60 && p[2] >= 200) image++;
                if (x == 0 || y == 0 || x == source.Width - 1 || y == source.Height - 1)
                {
                    edges++;
                    edgeAlpha = Math.Max(edgeAlpha, p[3]);
                    if (behind[0] < 64 && behind[1] >= 128 && behind[2] < 64) edgeGreen++;
                }
                if (p[3] == 0)
                {
                    clear++;
                    if (behind[0] > 5 || behind[1] < 250 || behind[2] > 5) clearNotGreen++;
                }
            }
        }
        double total = source.Width * source.Height;
        Result result = new(page, showsImage, drawn / total, image, edgeAlpha, edgeGreen / (double)edges, clear / total, clearNotGreen);
        TestContext.Progress.WriteLine("{0}: {1}x{2}, {3:P0} drawn, {4} image pixels, edge alpha up to {5}, {6:P1} of the edges green in the scene, {7:P0} transparent ({8} not green in the scene)",
            page, source.Width, source.Height, result.Drawn, image, edgeAlpha, result.EdgeGreen, result.Clear, clearNotGreen);
        return result;
    }

    // Shots a second apart until two match with something drawn: the events have arrived, the images have
    // loaded and the animations have ended. After 20 seconds the last shot is taken as it is.
    private static async Task<byte[]> Settled(Obs obs, string source, Action? poke)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(20);
        byte[] last = await Screenshot(obs, source);
        while (true)
        {
            bool drawn = Png.Decode(last).Rgba.Where((_, i) => i % 4 == 3).Any(a => a > 0);
            if (!drawn) poke?.Invoke();
            await Task.Delay(1000);
            byte[] png = await Screenshot(obs, source);
            if ((drawn && png.AsSpan().SequenceEqual(last)) || DateTime.UtcNow > deadline)
                return png;
            last = png;
        }
    }

    // A new source may have nothing to show for a moment.
    private static async Task<byte[]> Screenshot(Obs obs, string source)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            try
            {
                JsonObject shot = await obs.Call("GetSourceScreenshot", new { sourceName = source, imageFormat = "png" });
                string data = (string)shot["imageData"]!;
                return Convert.FromBase64String(data[(data.IndexOf(',') + 1)..]);
            }
            catch (InvalidOperationException) when (DateTime.UtcNow < deadline)
            {
                await Task.Delay(500);
            }
        }
    }

    private static Png Save(byte[] png, string path)
    {
        File.WriteAllBytes(path, png);
        TestContext.AddTestAttachment(path);
        return Png.Decode(png);
    }

    /// <summary>An 8-bit RGB or RGBA PNG, as OBS saves its screenshots, unpacked to RGBA.</summary>
    private sealed record Png(int Width, int Height, byte[] Rgba)
    {
        /// <summary>One pixel: red, green, blue, alpha.</summary>
        public ReadOnlySpan<byte> this[int x, int y] => Rgba.AsSpan((y * Width + x) * 4, 4);

        public static Png Decode(byte[] file)
        {
            int width = 0, height = 0, channels = 0;
            using MemoryStream compressed = new();
            for (int at = 8; at < file.Length;)
            {
                int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
                ReadOnlySpan<byte> chunk = file.AsSpan(at + 8, length);
                switch (Encoding.ASCII.GetString(file, at + 4, 4))
                {
                    case "IHDR":
                        width = BinaryPrimitives.ReadInt32BigEndian(chunk);
                        height = BinaryPrimitives.ReadInt32BigEndian(chunk[4..]);
                        channels = chunk[9] switch { 2 => 3, 6 => 4, _ => 0 };
                        if (chunk[8] != 8 || channels == 0 || chunk[12] != 0)
                            throw new NotSupportedException($"PNG bit depth {chunk[8]}, colour type {chunk[9]}, interlace {chunk[12]}");
                        break;
                    case "IDAT":
                        compressed.Write(chunk);
                        break;
                }
                at += length + 12; // length, type, data, CRC
            }

            compressed.Position = 0;
            using ZLibStream zlib = new(compressed, CompressionMode.Decompress);
            int stride = width * channels;
            byte[] line = new byte[stride], above = new byte[stride], rgba = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                int filter = zlib.ReadByte();
                zlib.ReadExactly(line);
                for (int i = 0; i < stride; i++)
                {
                    int left = i < channels ? 0 : line[i - channels], up = above[i], corner = i < channels ? 0 : above[i - channels];
                    line[i] += (byte)(filter switch
                    {
                        0 => 0,
                        1 => left,
                        2 => up,
                        3 => (left + up) / 2,
                        4 => Paeth(left, up, corner),
                        _ => throw new InvalidDataException("PNG filter " + filter),
                    });
                }
                for (int x = 0; x < width; x++)
                {
                    line.AsSpan(x * channels, channels).CopyTo(rgba.AsSpan((y * width + x) * 4));
                    if (channels == 3) rgba[(y * width + x) * 4 + 3] = 255;
                }
                (line, above) = (above, line);
            }
            return new Png(width, height, rgba);
        }

        // The PNG predictor: whichever of left, up and corner is closest to left + up - corner.
        private static int Paeth(int left, int up, int corner)
        {
            int p = left + up - corner, pl = Math.Abs(p - left), pu = Math.Abs(p - up), pc = Math.Abs(p - corner);
            return pl <= pu && pl <= pc ? left : pu <= pc ? up : corner;
        }
    }

    /// <summary>Just enough of obs-websocket 5: identify (answering its challenge), then one request at a time.</summary>
    private sealed class Obs : IDisposable
    {
        private readonly ClientWebSocket _socket = new();
        private int _lastId;

        /// <summary>The events OBS sent while a call waited for its answer: those of <c>events</c> at Connect.</summary>
        public List<JsonNode> Events { get; } = new();

        /// <param name="events">obs-websocket's event subscription bits, such as 1 &lt;&lt; 16 for InputVolumeMeters.</param>
        public static async Task<Obs> Connect(string url, string? password, int events = 0)
        {
            Obs obs = new();
            await obs._socket.ConnectAsync(new Uri(url), CancellationToken.None);
            JsonNode? auth = (await obs.Receive())["d"]?["authentication"];
            JsonObject identify = new() { ["rpcVersion"] = 1, ["eventSubscriptions"] = events };
            if (auth != null)
                identify["authentication"] = Hash(Hash(password + (string?)auth["salt"]) + (string?)auth["challenge"]);
            await obs.Send(new JsonObject { ["op"] = 1, ["d"] = identify });
            JsonNode identified = await obs.Receive();
            if ((int?)identified["op"] != 2)
                throw new InvalidOperationException("OBS refused to identify: " + identified.ToJsonString());
            return obs;
        }

        private static string Hash(string text) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        public async Task<JsonObject> Call(string requestType, object data)
        {
            string id = (++_lastId).ToString();
            await Send(new JsonObject
            {
                ["op"] = 6,
                ["d"] = new JsonObject { ["requestType"] = requestType, ["requestId"] = id, ["requestData"] = JsonSerializer.SerializeToNode(data) },
            });
            while (true)
            {
                JsonNode message = await Receive();
                if ((int?)message["op"] == 5)
                    Events.Add(message["d"]!);
                if ((int?)message["op"] != 7 || (string?)message["d"]?["requestId"] != id)
                    continue;
                JsonNode status = message["d"]!["requestStatus"]!;
                if (!(bool)status["result"]!)
                    throw new InvalidOperationException($"{requestType} failed: {status["code"]} {status["comment"]}");
                return message["d"]!["responseData"] as JsonObject ?? new JsonObject();
            }
        }

        public async Task<JsonObject?> TryCall(string requestType, object data)
        {
            try { return await Call(requestType, data); } catch (InvalidOperationException) { return null; }
        }

        private Task Send(JsonObject message) =>
            _socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(message.ToJsonString())), WebSocketMessageType.Text, true, CancellationToken.None);

        private async Task<JsonNode> Receive()
        {
            using MemoryStream message = new();
            byte[] buffer = new byte[64 * 1024];
            WebSocketReceiveResult result;
            do
            {
                result = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close)
                    throw new InvalidOperationException($"OBS closed the connection: {result.CloseStatus} {result.CloseStatusDescription}");
                message.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);
            return JsonNode.Parse(message.ToArray())!;
        }

        public void Dispose() => _socket.Dispose();
    }
}
