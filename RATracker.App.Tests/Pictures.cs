using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using RATracker.App;
using RATracker.Tests.Support;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using WireMock.Settings;

namespace RATracker.Tests;

/// <summary>
/// The app's pictures (badges, avatars) come from media.retroachievements.org. For the tests they come from a
/// loopback server instead, which answers every path with a small blue PNG. A request for any other site is
/// refused and listed in <see cref="Refused"/>.
/// </summary>
[SetUpFixture]
public sealed class Pictures
{
    /// <summary>A 1 x 1 blue PNG.</summary>
    public static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGOwbvr2HwAFYgKzn+LXXwAAAABJRU5ErkJggg==");

    private WireMockServer? _server;

    /// <summary>The path of every picture asked for.</summary>
    public static ConcurrentQueue<string> Requested { get; } = new();

    /// <summary>Pictures asked for from anywhere but RetroAchievements' media server.</summary>
    public static ConcurrentQueue<string> Refused { get; } = new();

    [OneTimeSetUp]
    public void RouteToLoopback()
    {
        TcpListener probe = new(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        _server = WireMockServer.Start(new WireMockServerSettings { Urls = new[] { "http://127.0.0.1:" + port } });
        _server.Given(Request.Create().WithPath("/*").UsingGet())
            .RespondWith(Response.Create().WithHeader("Content-Type", "image/png").WithBody(Png));
        RemoteImage.Http = new HttpClient(new ToLoopback(new Uri(_server.Url!)));
    }

    [OneTimeTearDown]
    public void Stop() => _server?.Dispose();

    private sealed class ToLoopback : DelegatingHandler
    {
        private readonly Uri _server;

        public ToLoopback(Uri server) : base(new HttpClientHandler()) => _server = server;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri url = request.RequestUri!;
            if (url.GetLeftPart(UriPartial.Authority) != FakeRa.Media)
            {
                Refused.Enqueue(url.ToString());
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }
            Requested.Enqueue(url.AbsolutePath);
            request.RequestUri = new Uri(_server, url.PathAndQuery);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
