using Microsoft.Playwright;
using RATracker.Models;
using static Microsoft.Playwright.Assertions;

namespace RATracker.Tests.OverlayTests.Pages;

/// <summary>user.html: rank, points, true points and ratio in a box that fills the source.</summary>
[TestFixture]
public class UserInfoPageTests : PageFixture
{
    private static readonly string[] Rows = { "rank", "points", "truePoints", "ratio" };

    public UserInfoPageTests() : base(400, 200) { }

    private async Task ExpectRowsAsync(params string[] values)
    {
        await Expect(Page.Locator("#box .row .label")).ToHaveTextAsync(new[] { "Rank:", "Points:", "True Points:", "Ratio:" });
        await Expect(Page.Locator("#box .row .value")).ToHaveTextAsync(values);
    }

    [Test]
    public async Task User_ShowsRankPointsTruePointsAndRatio()
    {
        Hub.PublishUser(SampleData.User());

        await OpenAsync("user.html");

        await ExpectRowsAsync("#678", "12,345", "23,456", "1.90");
        await ShotAsync();
    }

    [Test]
    public async Task User_FollowsTheNextUserEvent()
    {
        Hub.PublishUser(SampleData.User());
        await OpenAsync("user.html");
        await ExpectRowsAsync("#678", "12,345", "23,456", "1.90");

        UserSummary newPlayer = SampleData.User();
        newPlayer.Rank = 1234567;
        newPlayer.TotalPoints = 0;
        newPlayer.TotalTruePoints = 0;
        Hub.PublishUser(newPlayer);

        await ExpectRowsAsync("#1,234,567", "0", "0", "0.00");
    }

    // The app carries an unranked user's missing rank as 0; the stream label says "No Rank" (StreamLabelService).
    [Test]
    public async Task User_Unranked_ShowsNoRank()
    {
        UserSummary unranked = SampleData.User();
        unranked.Rank = 0;
        Hub.PublishUser(unranked);

        await OpenAsync("user.html");

        await ExpectRowsAsync("No Rank", "12,345", "23,456", "1.90");
        await ShotAsync();
    }

    [TestCase("rank")]
    [TestCase("points")]
    [TestCase("truePoints")]
    [TestCase("ratio")]
    public async Task User_RowSwitch_HidesThatRow(string row)
    {
        Hub.PublishUser(SampleData.User());

        await OpenAsync("user.html?" + row + "=0");

        await Expect(Page.Locator("#box")).ToBeVisibleAsync();
        await Expect(Page.Locator("#" + row)).ToHaveCountAsync(0);
        foreach (string other in Rows.Where(r => r != row))
        {
            await Expect(Page.Locator("#" + other + " .value")).Not.ToBeEmptyAsync();
            await Expect(Page.Locator("#" + other)).ToBeVisibleAsync();
        }
        await ShotAsync();
    }

    [TestCase("", 18, 24)]
    [TestCase("?labelSize=12&valueSize=40", 12, 40)]
    public async Task User_FontSizes_FollowTheUrl(string query, int label, int value)
    {
        Hub.PublishUser(SampleData.User());

        await OpenAsync("user.html" + query);

        await Expect(Page.Locator("#rank .value")).ToHaveTextAsync("#678");
        foreach (string row in Rows)
        {
            await Expect(Page.Locator("#" + row + " .label")).ToHaveCSSAsync("font-size", label + "px");
            await Expect(Page.Locator("#" + row + " .value")).ToHaveCSSAsync("font-size", value + "px");
        }
        await ShotAsync();
    }

    [TestCase(400, 200)]
    [TestCase(800, 300)]
    public async Task User_Box_FillsTheSource(int width, int height)
    {
        await Page.SetViewportSizeAsync(width, height);
        Hub.PublishUser(SampleData.User());

        await OpenAsync("user.html");

        await Expect(Page.Locator("#box")).ToBeVisibleAsync();
        LocatorBoundingBoxResult? box = await Page.Locator("#box").BoundingBoxAsync();
        Assert.That(new[] { box!.X, box.Y, box.Width, box.Height }, Is.EqualTo(new double[] { 5, 5, width - 10, height - 10 }));
        await ShotAsync();
    }

    [Test]
    public async Task Reload_ShowsTheLatestUserAgain()
    {
        Hub.PublishUser(SampleData.User());
        await OpenAsync("user.html");
        UserSummary later = SampleData.User();
        later.Rank = 600;
        later.TotalPoints = 13000;
        Hub.PublishUser(later);
        await ExpectRowsAsync("#600", "13,000", "23,456", "1.80");

        await ReloadAsync();

        await ExpectRowsAsync("#600", "13,000", "23,456", "1.80");
    }
}
