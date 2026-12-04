using System.Text.Json;
using System.Threading.Channels;
using RATracker.Models;
using RATracker.Overlays;
using RATracker.WPF.Services;

// A published build keeps its pages beside the executable. Look there explicitly: started from Finder,
// the working folder is the home folder.
string publishedPages = Path.Combine(AppContext.BaseDirectory, "wwwroot");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    WebRootPath = Directory.Exists(publishedPages) ? publishedPages : null,
});

// OBS on this machine is the only client, so listen on loopback only (--urls overrides the port).
// AllowedHosts turns away DNS-rebinding requests that arrive with a foreign Host header.
builder.WebHost.UseUrls(builder.Configuration["urls"] ?? "http://localhost:4747");
builder.Configuration["AllowedHosts"] = "localhost;127.0.0.1;[::1]";

builder.Services.AddSingleton<OverlayHub>();
builder.Services.AddSingleton<Tracker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Tracker>());

var app = builder.Build();

// A web page in the streamer's browser can POST to localhost. Only this app's own pages may.
app.Use(async (ctx, next) =>
{
    string? origin = ctx.Request.Headers.Origin;
    if (HttpMethods.IsPost(ctx.Request.Method) && origin != null && origin != $"{ctx.Request.Scheme}://{ctx.Request.Host}")
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/events", async (HttpContext ctx, OverlayHub hub) =>
{
    ctx.Response.Headers.ContentType = "text/event-stream";
    ctx.Response.Headers.CacheControl = "no-cache";
    try
    {
        // Subscribe before answering, so nothing published once the page is connected can be missed,
        // and send the headers now rather than with the first event, which may be minutes away.
        ChannelReader<string> events = hub.Subscribe(ctx.RequestAborted);
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        await foreach (string message in events.ReadAllAsync(ctx.RequestAborted))
        {
            await ctx.Response.WriteAsync(message, ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        }
    }
    catch (OperationCanceledException)
    {
        // OBS closed the source or reloaded the page.
    }
});

app.MapGet("/status", (OverlayHub hub) => new { status = hub.Status, user = hub.UserName });

app.MapPost("/test/{kind}", (string kind, OverlayHub hub) => kind switch
{
    "unlock" => Results.Ok(hub.PublishTestUnlock()),
    "mastery" => Results.Ok(hub.PublishTestMastery()),
    _ => Results.NotFound(),
});

// JSON only: a cross-site form post can't send it without a CORS preflight, which this app never answers.
app.MapPost("/settings", (Credentials credentials, Tracker tracker) =>
{
    if (string.IsNullOrWhiteSpace(credentials.Username) || string.IsNullOrWhiteSpace(credentials.ApiKey))
    {
        return Results.BadRequest(new { error = "Enter both your username and your Web API key." });
    }
    SettingsService settings = SettingsService.Instance;
    settings.Settings.Username = credentials.Username.Trim();
    settings.SetApiKey(credentials.ApiKey.Trim());
    settings.SaveSettings();
    tracker.Restart();
    return Results.Ok();
});

app.Run();

// For WebApplicationFactory in the tests.
public partial class Program { }

namespace RATracker.Overlays
{
    public record Credentials(string? Username, string? ApiKey);

    /// <summary>Fans tracker events out to every open overlay page as server-sent events.</summary>
    public sealed class OverlayHub
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private readonly object _gate = new();
        private readonly List<Channel<string>> _clients = new();
        // The latest game and user, replayed to a page when it connects (OBS reloads sources on scene changes).
        private readonly Dictionary<string, string> _latest = new();
        private UserGameProgress? _game;

        public string Status { get; set; } = "Starting";
        public string? UserName { get; set; }

        public ChannelReader<string> Subscribe(CancellationToken cancellationToken)
        {
            Channel<string> client = Channel.CreateUnbounded<string>();
            lock (_gate)
            {
                _clients.Add(client);
                foreach (string message in _latest.Values)
                {
                    client.Writer.TryWrite(message);
                }
            }
            cancellationToken.Register(() =>
            {
                lock (_gate)
                {
                    _clients.Remove(client);
                }
                client.Writer.TryComplete();
            });
            return client.Reader;
        }

        public void Publish(string type, object data, bool replay = false)
        {
            string message = $"event: {type}\ndata: {JsonSerializer.Serialize(data, Json)}\n\n";
            lock (_gate)
            {
                if (replay)
                {
                    _latest[type] = message;
                }
                foreach (Channel<string> client in _clients)
                {
                    client.Writer.TryWrite(message);
                }
            }
        }

        public void PublishGame(UserGameProgress? game)
        {
            _game = game;
            if (game != null)
            {
                Publish("game", new
                {
                    id = game.GameId,
                    title = game.GameTitle,
                    console = game.ConsoleName,
                    icon = game.BadgeUri,
                    earned = game.EarnedAchievements,
                    total = game.TotalAchievements,
                    earnedPoints = game.EarnedPoints,
                    totalPoints = game.TotalPoints,
                    percent = Math.Round(game.CompletionPercentage, 2),
                }, replay: true);
            }
        }

        public void PublishUser(UserSummary user)
        {
            UserName = user.UserName;
            Publish("user", new { name = user.UserName, points = user.TotalPoints, truePoints = user.TotalTruePoints, rank = user.Rank, picture = user.UserPic }, replay: true);
        }

        public object PublishUnlock(Achievement achievement)
        {
            var card = new
            {
                title = achievement.Title,
                description = achievement.Description,
                points = achievement.Points,
                badge = achievement.BadgeUri,
                set = achievement.SetType == AchievementSetType.Core ? null : achievement.SetName,
            };
            Publish("unlock", card);
            return card;
        }

        public object PublishMastery(string? title, string? console, string? icon, int achievements, int points)
        {
            var card = new { title, console, icon, achievements, points };
            Publish("mastery", card);
            return card;
        }

        public object PublishTestUnlock()
        {
            Achievement? sample = _game?.Achievements.FirstOrDefault();
            return PublishUnlock(sample ?? new Achievement { Title = "Test Achievement", Description = "This is what an unlock looks like.", Points = 10 });
        }

        public object PublishTestMastery() => _game == null
            ? PublishMastery("Test Game", "Console", null, 50, 400)
            : PublishMastery(_game.GameTitle, _game.ConsoleName, _game.BadgeUri, _game.TotalAchievements, _game.TotalPoints);
    }

    /// <summary>Polls RetroAchievements every 30 seconds with the core's tracking service.</summary>
    public sealed class Tracker : BackgroundService
    {
        private readonly OverlayHub _hub;
        private CancellationTokenSource? _run;

        public Tracker(OverlayHub hub) => _hub = hub;

        /// <summary>Starts over with the saved credentials (after they change).</summary>
        public void Restart() => _run?.Cancel();

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                using CancellationTokenSource run = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                _run = run;
                try
                {
                    await RunAsync(run.Token);
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                    // Restart() with new credentials.
                }
            }
        }

        private async Task RunAsync(CancellationToken cancellationToken)
        {
            // Environment variables win, as in the WPF app, and are never written to disk.
            string? username = EnvironmentCredentials.GetUsername() ?? NullIfEmpty(SettingsService.Instance.Settings.Username);
            string? apiKey = EnvironmentCredentials.GetApiKey() ?? NullIfEmpty(SettingsService.Instance.GetApiKey());
            if (username == null || apiKey == null)
            {
                _hub.Status = "Enter your RetroAchievements username and Web API key.";
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return;
            }

            using ServiceFactory factory = new ServiceFactory(username, apiKey);
            AchievementTrackingService tracking = factory.GetTrackingService();
            tracking.PollingStatusChanged += (_, e) => _hub.Status = e.Status;
            tracking.AchievementsUnlocked += (_, e) => e.Achievements.ForEach(a => _hub.PublishUnlock(a));
            tracking.GameMastered += (_, e) => _hub.PublishMastery(e.Game.Title, e.Game.ConsoleName, e.Game.BadgeUri,
                tracking.CurrentProgress?.TotalAchievements ?? 0, tracking.CurrentProgress?.TotalPoints ?? 0);

            using PeriodicTimer timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
            do
            {
                try
                {
                    await tracking.PollAsync(cancellationToken);
                    if (tracking.CurrentUser != null)
                    {
                        _hub.PublishUser(tracking.CurrentUser);
                    }
                    _hub.PublishGame(tracking.CurrentProgress);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    _hub.Status = "RetroAchievements error: " + e.Message;
                }
            }
            while (await timer.WaitForNextTickAsync(cancellationToken));
        }

        private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
