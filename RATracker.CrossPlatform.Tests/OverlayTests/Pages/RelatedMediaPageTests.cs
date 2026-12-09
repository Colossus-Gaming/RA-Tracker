using System.Text.RegularExpressions;
using Microsoft.Playwright;
using RATracker.Models;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>media.html: one picture of the game, fitted to a frame that fills the source; no picture, no frame.</summary>
[TestFixture]
public class RelatedMediaPageTests : PageFixture
{
    private static readonly Regex In = new(@"\bin\b");

    public RelatedMediaPageTests() : base(640, 480) { }

    private ILocator Frame => Page.Locator("#panel");
    private ILocator Art => Page.Locator("#art");

    [TestCase("", "004243")]
    [TestCase("?image=boxArt", "004243")]
    [TestCase("?image=title", "004244")]
    [TestCase("?image=ingame", "004245")]
    [TestCase("?image=icon", "004242")]
    public async Task Media_ShowsTheChosenPicture(string query, string file)
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("media.html" + query);

        await Expect(Art).ToHaveAttributeAsync("src", $"{SampleData.Media}/Images/{file}.png");
        await Expect(Frame).ToHaveClassAsync(In);
        await Expect(Frame).ToHaveCSSAsync("opacity", "1");
        await ShotAsync();
    }

    [Test]
    public async Task Media_FitsThePictureToTheFrame_KeepingItsShape()
    {
        await Context.RouteAsync(SampleData.Media + "/Images/**", route => route.FulfillAsync(new() { ContentType = "image/png", BodyBytes = Png(40, 30) }));
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("media.html");

        // 640 x 480: the frame's inside is 604 x 444, so a 4:3 picture is 592 x 444.
        await Expect(Frame).ToHaveCSSAsync("opacity", "1");
        await Expect(Art).ToHaveCSSAsync("width", "592px");
        await Expect(Art).ToHaveCSSAsync("height", "444px");
        await ShotAsync();

        await Page.SetViewportSizeAsync(800, 300); // the streamer resizes the source: inside 764 x 264

        await Expect(Art).ToHaveCSSAsync("width", "352px");
        await Expect(Art).ToHaveCSSAsync("height", "264px");
        await ShotAsync("resized");
    }

    [TestCase("", "8px", "5px")]
    [TestCase("?radius=0&imageRadius=20", "0px", "20px")]
    public async Task Media_Radius_RoundsTheFrameAndThePicture(string query, string frame, string picture)
    {
        Hub.PublishGame(SampleData.Game());

        await OpenAsync("media.html" + query);

        await Expect(Frame).ToHaveCSSAsync("opacity", "1");
        await Expect(Frame).ToHaveCSSAsync("border-top-left-radius", frame);
        await Expect(Art).ToHaveCSSAsync("border-top-left-radius", picture);
        await ShotAsync();
    }

    [Test]
    public async Task Media_GameWithoutThePicture_ShowsNoFrame()
    {
        UserGameProgress game = SampleData.Game();
        game.ImageBoxArt = "";
        Hub.PublishGame(game);

        await OpenAsync("media.html");
        await Page.WaitForFunctionAsync("() => shown === ''"); // the page has the game: no box art

        await Expect(Art).Not.ToHaveAttributeAsync("src", new Regex("."));
        await Expect(Frame).Not.ToHaveClassAsync(In);
        await Expect(Frame).ToHaveCSSAsync("opacity", "0");
        await ShotAsync();
    }

    [Test]
    public async Task Media_PictureGone_HidesTheFrame()
    {
        Hub.PublishGame(SampleData.Game());
        await OpenAsync("media.html");
        await Expect(Frame).ToHaveCSSAsync("opacity", "1");

        UserGameProgress noBoxArt = SampleData.Game();
        noBoxArt.ImageBoxArt = "";
        Hub.PublishGame(noBoxArt);

        await Expect(Art).Not.ToHaveAttributeAsync("src", new Regex("."));
        await Expect(Frame).ToHaveCSSAsync("opacity", "0");
    }

    [Test]
    public async Task Media_PictureThatFailsToLoad_HidesTheFrame()
    {
        string broken = SampleData.Media + "/Images/000404.png";
        await Context.RouteAsync(broken, route => route.FulfillAsync(new() { Status = 404 }));
        Hub.PublishGame(SampleData.Game());
        await OpenAsync("media.html");
        await Expect(Frame).ToHaveCSSAsync("opacity", "1");

        UserGameProgress next = SampleData.Game();
        next.GameId = 4243;
        next.ImageBoxArt = broken;
        Hub.PublishGame(next);

        await Expect(Art).ToHaveAttributeAsync("src", broken);
        await Expect(Frame).Not.ToHaveClassAsync(In);
        await Expect(Frame).ToHaveCSSAsync("opacity", "0");
        await ShotAsync();
    }

    [Test]
    public async Task Reload_ShowsTheLatestPictureAgain()
    {
        Hub.PublishGame(SampleData.Game());
        await OpenAsync("media.html");
        UserGameProgress next = SampleData.Game();
        next.GameId = 4243;
        next.ImageBoxArt = SampleData.Media + "/Images/005000.png";
        Hub.PublishGame(next);
        await Expect(Art).ToHaveAttributeAsync("src", next.ImageBoxArt);

        await ReloadAsync();

        await Expect(Art).ToHaveAttributeAsync("src", next.ImageBoxArt);
        await Expect(Frame).ToHaveCSSAsync("opacity", "1");
    }
}
