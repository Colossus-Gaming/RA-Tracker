using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using RATracker.Overlays;

namespace RATracker.Tests.OverlayTests;

/// <summary>
/// The whole overlay app (OverlayApp.Build, as Program runs it) on a free loopback port, for a browser or
/// OBS to load. Its tracker idles unless the test has set RATRACKER_RA_SERVER and RA_USERNAME/RA_API_KEY
/// (the fake RetroAchievements and its credentials) before starting it.
/// </summary>
public sealed class LiveHost : IAsyncDisposable
{
    private LiveHost(WebApplication app, Uri address)
    {
        App = app;
        Address = address;
    }

    public WebApplication App { get; }

    /// <summary>http://127.0.0.1:{port}/</summary>
    public Uri Address { get; }

    public OverlayHub Hub => App.Services.GetRequiredService<OverlayHub>();

    public Uri Page(string pathAndQuery) => new(Address, pathAndQuery);

    public static async Task<LiveHost> StartAsync()
    {
        WebApplication app = OverlayApp.Build(new[] { "--urls", "http://127.0.0.1:0" });
        await app.StartAsync();
        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new LiveHost(app, new Uri(address.TrimEnd('/') + "/"));
    }

    public async ValueTask DisposeAsync()
    {
        await App.StopAsync();
        await App.DisposeAsync();
    }
}
