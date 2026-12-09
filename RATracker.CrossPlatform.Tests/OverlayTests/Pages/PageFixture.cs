using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RATracker.Overlays;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>
/// Overlay pages in headless Chromium (OBS's Browser source is Chromium) against the whole app on a real port:
/// one host and one browser per fixture, a new context and page per test. RetroAchievements media gets a PNG
/// made here; any other request off the host, a dialog or an uncaught page error fails the test.
/// </summary>
public abstract class PageFixture
{
    /// <summary>A title that runs script if a page ever puts text into its HTML.</summary>
    protected const string Evil = "<img src=x onerror=alert(1)>";

    /// <summary>What media.retroachievements.org serves: an 8 x 8 PNG.</summary>
    protected static readonly byte[] Picture = Png(8, 8);

    private readonly int _width;
    private readonly int _height;
    private readonly List<string> _problems = new();
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private LiveHost? _host;

    /// <param name="width">The page's OBS source width.</param>
    /// <param name="height">The page's OBS source height.</param>
    protected PageFixture(int width, int height)
    {
        _width = width;
        _height = height;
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
            _browser = await _playwright.Chromium.LaunchAsync();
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
        _host = await LiveHost.StartAsync();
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
        Context = await _browser!.NewContextAsync(new()
        {
            ViewportSize = new() { Width = _width, Height = _height },
            Locale = "en-US",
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
        lock (_problems)
        {
            Assert.That(_problems, Is.Empty, "the page went off the host, opened a dialog or threw");
        }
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
        return await element.Page.EvaluateAsync<bool>(@"async src => {
            const img = new Image();
            img.src = src;
            await img.decode();
            const canvas = new OffscreenCanvas(img.width, img.height);
            const context = canvas.getContext('2d');
            context.drawImage(img, 0, 0);
            const pixels = context.getImageData(0, 0, img.width, img.height).data;
            return pixels.every((value, i) => value === pixels[i % 4]);
        }", "data:image/png;base64," + Convert.ToBase64String(png));
    }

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
