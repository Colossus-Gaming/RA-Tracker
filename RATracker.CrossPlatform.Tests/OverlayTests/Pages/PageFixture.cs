using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RATracker.Overlays;
using RATracker.WPF.Models;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>
/// Overlay pages in headless Chromium (OBS's Browser source is Chromium) against the whole app on a real port:
/// one host (or one per test) and one browser per fixture, a new context and page per test, in the fixture's language. RetroAchievements media gets a PNG
/// made here; any other request off the host, a dialog or an uncaught page error fails the test.
/// </summary>
public abstract class PageFixture
{
    /// <summary>A title that runs script if a page ever puts text into its HTML.</summary>
    protected const string Evil = "<img src=x onerror=alert(1)>";

    /// <summary>What a page shows for a missing or broken value. It must never reach the stream.</summary>
    protected static readonly Regex Placeholder = new(@"NaN|Infinity|Invalid Date|undefined|null");

    /// <summary>What media.retroachievements.org serves: an 8 x 8 PNG.</summary>
    protected static readonly byte[] Picture = Png(8, 8);

    private readonly int _width;
    private readonly int _height;
    private readonly string _locale;
    private readonly bool _hostPerTest;
    private readonly List<string> _problems = new();
    private bool _pushedSettings;
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private LiveHost? _host;

    /// <param name="width">The page's OBS source width.</param>
    /// <param name="height">The page's OBS source height.</param>
    /// <param name="locale">The browser's language, which the pages' numbers and dates follow.</param>
    /// <param name="hostPerTest">A new host for each test, so each starts before any game, user or focus.</param>
    protected PageFixture(int width, int height, string locale = "en-US", bool hostPerTest = false)
    {
        _width = width;
        _height = height;
        _locale = locale;
        _hostPerTest = hostPerTest;
    }

    protected LiveHost Host => _host!;
    protected OverlayHub Hub => Host.Hub;
    protected IBrowserContext Context { get; private set; } = null!;
    protected IPage Page { get; private set; } = null!;

    /// <summary>http://127.0.0.1:{port}, as location.origin reads it.</summary>
    protected string Origin => Host.Address.GetLeftPart(UriPartial.Authority);

    [OneTimeSetUp]
    public async Task StartHostAndBrowser()
    {
        Assertions.SetDefaultExpectTimeout(10_000);
        _playwright = await Playwright.CreateAsync();
        try
        {
            // As OBS starts its browser: a page may play sound unasked (an alert video at its volume).
            _browser = await _playwright.Chromium.LaunchAsync(new() { Args = new[] { "--autoplay-policy=no-user-gesture-required" } });
        }
        catch (PlaywrightException e) when (e.Message.Contains("Executable doesn't exist"))
        {
            string install = "Chromium for Playwright is not installed. Run: pwsh " + Path.Combine(AppContext.BaseDirectory, "playwright.ps1") + " install chromium";
            if (Environment.GetEnvironmentVariable("RATRACKER_EXPECT_BROWSER") == "1")
            {
                Assert.Fail(install);
            }
            Assert.Ignore(install);
        }
        if (!_hostPerTest) _host = await LiveHost.StartAsync();
    }

    [OneTimeTearDown]
    public async Task StopHostAndBrowser()
    {
        if (_browser != null) await _browser.DisposeAsync();
        _playwright?.Dispose();
        if (_host != null) await _host.DisposeAsync();
    }

    [SetUp]
    public async Task OpenContext()
    {
        _problems.Clear();
        if (_hostPerTest) _host = await LiveHost.StartAsync();
        Context = await _browser!.NewContextAsync(new()
        {
            ViewportSize = new() { Width = _width, Height = _height },
            Locale = _locale,
            // Away from UTC, so a time read as local instead of UTC shows.
            TimezoneId = "Asia/Tokyo",
        });
        string host = Host.Address.ToString();
        await Context.RouteAsync(url => !url.StartsWith(host) && !url.StartsWith(SampleData.Media + "/"), route =>
        {
            Problem("request to " + route.Request.Url);
            return route.AbortAsync();
        });
        await Context.RouteAsync(SampleData.Media + "/**", route => route.FulfillAsync(new() { ContentType = "image/png", BodyBytes = Picture }));
        Page = await NewPageAsync();
    }

    [TearDown]
    public async Task CloseContext()
    {
        await Context.CloseAsync();
        if (_pushedSettings && !_hostPerTest)
        {
            Hub.PublishSettings(new AppSettings()); // the next test's pages start from the defaults
            _pushedSettings = false;
        }
        if (_hostPerTest)
        {
            await _host!.DisposeAsync();
            _host = null;
        }
        lock (_problems)
        {
            Assert.That(_problems, Is.Empty, "the page went off the host, opened a dialog or threw");
        }
    }

    /// <summary>
    /// Pushes overlay settings to the pages, as the app does on every change: the defaults, changed by
    /// <paramref name="change"/>. <paramref name="set"/> is the app's set picker (null: the core set). Returns them:
    /// the alerts layout editor changes them, as it does the app's.
    /// </summary>
    protected AppSettings PushSettings(Action<AppSettings>? change = null, string? set = null)
    {
        AppSettings settings = new();
        change?.Invoke(settings);
        _pushedSettings = true;
        Hub.PublishSettings(settings, set);
        return settings;
    }

    /// <summary>Another page in this test's context, watched like the first.</summary>
    protected async Task<IPage> NewPageAsync()
    {
        IPage page = await Context.NewPageAsync();
        page.PageError += (_, error) => Problem("page error: " + error);
        page.Dialog += (_, dialog) =>
        {
            Problem("dialog: " + dialog.Message);
            _ = dialog.DismissAsync();
        };
        return page;
    }

    private void Problem(string problem)
    {
        lock (_problems)
        {
            _problems.Add(problem);
        }
    }

    /// <summary>
    /// Opens a page of the host, such as "focus.html?hide=line", in <paramref name="page"/> (default: Page), and
    /// returns once it listens to /events: an alert published before then never reaches it.
    /// </summary>
    protected Task OpenAsync(string pathAndQuery, IPage? page = null)
    {
        page ??= Page;
        return ListeningAfterAsync(page, () => page.GotoAsync(Host.Page(pathAndQuery).ToString()));
    }

    /// <summary>Reloads the page, as OBS does on a scene change, and returns once it listens again.</summary>
    protected Task ReloadAsync(IPage? page = null)
    {
        page ??= Page;
        return ListeningAfterAsync(page, () => page.ReloadAsync());
    }

    // The host subscribes a page before it answers /events, so the answer means the page is listening.
    private Task ListeningAfterAsync(IPage page, Func<Task> action) =>
        page.RunAndWaitForResponseAsync(action, response => response.Url == Host.Page("events").ToString());

    /// <summary>
    /// Saves what the viewer sees to {work directory}/playwright/{test name}[-{state}].png and attaches it.
    /// Animations are finished first, so the picture is the state the page settles in.
    /// </summary>
    protected async Task ShotAsync(string? state = null, IPage? page = null)
    {
        string name = Regex.Replace(TestContext.CurrentContext.Test.Name, @"[^\w.,=()-]+", "_") + (state == null ? "" : "-" + state);
        string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "playwright", name + ".png");
        await (page ?? Page).ScreenshotAsync(new() { Path = path, OmitBackground = true, Animations = ScreenshotAnimations.Disabled });
        TestContext.AddTestAttachment(path);
    }

    /// <summary>Pauses the page's timers at a fixed time; Context.Clock.RunForAsync moves them on. Call before OpenAsync.</summary>
    protected async Task PauseClockAsync()
    {
        DateTime start = new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc);
        await Context.Clock.InstallAsync(new() { TimeDate = start });
        await Context.Clock.PauseAtAsync(start.AddSeconds(1));
    }

    /// <summary>A computed style of the first element <paramref name="selector"/> matches.</summary>
    protected static Task<string> StyleAsync(IPage page, string selector, string property) =>
        page.Locator(selector).First.EvaluateAsync<string>("(e, p) => getComputedStyle(e)[p]", property);

    /// <summary>
    /// Whether the element's area on screen is one flat colour: nothing drawn there, not even Chromium's
    /// broken-image icon.
    /// </summary>
    protected static async Task<bool> IsBlankAsync(ILocator element)
    {
        // The page's pixels where the element is laid out: an element screenshot would wait for it to be visible.
        LocatorBoundingBoxResult box = (await element.BoundingBoxAsync())!;
        byte[] png = await element.Page.ScreenshotAsync(new()
        {
            Clip = new() { X = box.X, Y = box.Y, Width = box.Width, Height = box.Height },
            Animations = ScreenshotAnimations.Disabled,
        });
        return await PixelsAsync(element.Page, png, "flat");
    }

    /// <summary>Whether the page draws nothing at all: every pixel see-through, as OBS gets it.</summary>
    protected static async Task<bool> IsClearAsync(IPage page)
    {
        byte[] png = await page.ScreenshotAsync(new() { OmitBackground = true, Animations = ScreenshotAnimations.Disabled });
        return await PixelsAsync(page, png, "clear");
    }

    // Decodes the PNG in the page: "flat" if every pixel is the first one's colour, "clear" if every one is see-through.
    private static Task<bool> PixelsAsync(IPage page, byte[] png, string test) =>
        page.EvaluateAsync<bool>(@"async ([src, test]) => {
            const img = new Image();
            img.src = src;
            await img.decode();
            const canvas = new OffscreenCanvas(img.width, img.height);
            const context = canvas.getContext('2d');
            context.drawImage(img, 0, 0);
            const pixels = context.getImageData(0, 0, img.width, img.height).data;
            return test === 'flat' ? pixels.every((value, i) => value === pixels[i % 4]) : pixels.every((value, i) => i % 4 !== 3 || value === 0);
        }", new[] { "data:image/png;base64," + Convert.ToBase64String(png), test });

    /// <summary>The page's text, hidden parts included (they show once data arrives), scripts left out.</summary>
    protected static Task<string> TextAsync(IPage page) => page.EvaluateAsync<string>(@"() => {
        const body = document.body.cloneNode(true);
        body.querySelectorAll('script, style').forEach(e => e.remove());
        return body.textContent;
    }");

    /// <summary>A solid blue PNG of the given size, so the pages get real pictures without the network.</summary>
    protected static byte[] Png(int width, int height)
    {
        byte[] row = new byte[1 + width * 4]; // filter type 0, then RGBA
        for (int x = 0; x < width; x++)
        {
            row[1 + x * 4] = 0x3b;
            row[2 + x * 4] = 0x82;
            row[3 + x * 4] = 0xf6;
            row[4 + x * 4] = 0xff;
        }
        using MemoryStream pixels = new();
        using (ZLibStream zlib = new(pixels, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (int y = 0; y < height; y++) zlib.Write(row);
        }
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bits per channel
        header[9] = 6; // RGBA
        using MemoryStream png = new();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        Chunk(png, "IHDR", header);
        Chunk(png, "IDAT", pixels.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        byte[] typeAndData = [.. Encoding.ASCII.GetBytes(type), .. data];
        byte[] number = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        png.Write(typeAndData);
        uint crc = 0xFFFFFFFF;
        foreach (byte b in typeAndData)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320u & (0u - (crc & 1)));
        }
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        png.Write(number);
    }
}
