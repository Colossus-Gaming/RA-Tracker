using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.Net.Http.Headers;
using RATracker.Models;
using RATracker.Overlays;
using RATracker.WPF.Models;
using RATracker.WPF.Services;

OverlayApp.Build(args).Run();

// For WebApplicationFactory in the tests.
public partial class Program { }

namespace RATracker.Overlays
{
    public record Credentials(string? Username, string? ApiKey);

    public record LabelSettings(bool Enabled);

    /// <summary>
    /// A move in the alerts page's layout editor: the panel's place (<c>left</c>, <c>top</c>), or a video's
    /// (<c>video</c>: "achievement" or "mastery"; <c>x</c>, <c>y</c>, <c>scale</c>). What is left out stays.
    /// </summary>
    public record AlertLayout(double? Left, double? Top, string? Video, double? X, double? Y, double? Scale);

    /// <summary>
    /// Builds the whole app. Separate from Program so tests can also start it on a real port, which a
    /// browser (Playwright) or OBS can load; WebApplicationFactory's in-memory server can't be.
    /// </summary>
    public static class OverlayApp
    {
        public static WebApplication Build(string[] args)
        {
            // A published build keeps its pages beside the executable. Look there explicitly: started from
            // Finder, the working folder is the home folder.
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
                    // Subscribe before answering, so nothing published once the page is connected can be
                    // missed, and send the headers now rather than with the first event, which may be minutes away.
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

            app.MapGet("/status", (OverlayHub hub) => new
            {
                status = hub.Status,
                user = hub.UserName,
                // So the page can warn when the API key is not really protected (a Linux desktop without a keyring).
                keyEncrypted = CredentialProtection.Current.IsEncrypted,
                keyStorage = CredentialProtection.Current.Description,
                labels = new { enabled = StreamLabelService.Instance.IsEnabled, folder = StreamLabelService.BasePath },
            });

            // The Focus overlay's achievement, picked on the control page. Only a locked achievement of the
            // current game can be focused.
            app.MapPost("/focus/{id:int}", (int id, OverlayHub hub) => hub.SetFocus(id) ? Results.Ok() : Results.NotFound());

            app.MapPost("/test/{kind}", (string kind, OverlayHub hub) => kind switch
            {
                "unlock" => Results.Ok(hub.PublishTestUnlock()),
                "mastery" => Results.Ok(hub.PublishTestMastery()),
                "subset-unlock" => Results.Ok(hub.PublishTestSubsetUnlock()),
                "subset-mastery" => Results.Ok(hub.PublishTestSubsetMastery()),
                _ => Results.NotFound(),
            });

            // A custom alert video: only the file the settings name for that kind, so nothing else on disk can be
            // reached, and the page never learns its path. Ranges let <video> seek; no-cache with an ETag makes the
            // browser ask again, so a file replaced on disk comes through.
            app.MapGet("/video/{kind}", (string kind, HttpContext ctx, OverlayHub hub) =>
            {
                if (hub.AlertVideoFile(kind) is not { } file)
                {
                    return Results.NotFound();
                }
                ctx.Response.Headers.CacheControl = "no-cache";
                return Results.File(file.FullName, OverlayHub.VideoTypes[file.Extension.ToLowerInvariant()], lastModified: file.LastWriteTimeUtc,
                    entityTag: new EntityTagHeaderValue($"\"{OverlayHub.Version(file)}\""), enableRangeProcessing: true);
            });

            // The layout editor (alerts.html?preview&edit): saved, and sent to OBS at once. JSON only, as below, and
            // from this app's own pages only (the Origin check above).
            app.MapPost("/alerts/layout", (AlertLayout layout, OverlayHub hub) =>
            {
                if (!hub.MoveAlert(layout))
                {
                    return Results.BadRequest();
                }
                SettingsService.Instance.SaveSettings();
                return Results.Ok();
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

            // Stream-label text files for OBS Text sources, as the WPF app writes them. JSON only, as above.
            app.MapPost("/labels", (LabelSettings labels, OverlayHub hub) =>
            {
                SettingsService.Instance.Settings.EnableStreamLabels = labels.Enabled;
                SettingsService.Instance.SaveSettings();
                hub.EnableLabels(labels.Enabled);
                return Results.Ok();
            });

            return app;
        }
    }

    /// <summary>
    /// Fans tracker events out to every open overlay page as server-sent events, and writes the
    /// stream-label files when they are switched on. The tracker's thread, the app's UI thread and web requests
    /// all change it: the game, user and focus change under one lock, so the focus is always one of the game's.
    /// </summary>
    public sealed class OverlayHub
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
        private readonly object _state = new();
        private readonly object _gate = new();
        private readonly List<Channel<string>> _clients = new();
        // The latest game and user, replayed to a page when it connects (OBS reloads sources on scene changes).
        private readonly Dictionary<string, string> _latest = new();
        private readonly StreamLabelService _labels = StreamLabelService.Instance;
        private UserGameProgress? _game;
        private UserSummary? _user;
        private Achievement? _focus;

        /// <summary>Starts with the saved overlay settings, which a page gets as soon as it connects.</summary>
        public OverlayHub()
        {
            _labels.IsEnabled = SettingsService.Instance.Settings.EnableStreamLabels;
            PublishSettings(SettingsService.Instance.Settings);
        }

        public string Status { get => _status; set => SetStatus(ref _status, value); }
        public string? UserName { get; set; }

        // ---- For the desktop app, which runs this hub in its own process ----------------------------------

        private string _status = "Starting";
        private bool _pollFailed;

        /// <summary>
        /// Raised, on the thread that made the change, with the event type: "status" when <see cref="Status"/>
        /// or <see cref="PollFailed"/> changes, and the type of everything published ("game", "user", "focus",
        /// "unlock", "mastery", "settings"). Read the new state from the properties below. Don't wait on another
        /// thread from a handler: it may run while the hub holds its lock.
        /// </summary>
        public event EventHandler<string>? Changed;

        /// <summary>Whether the last poll failed (a refused key, RetroAchievements down).</summary>
        public bool PollFailed { get => _pollFailed; set => SetStatus(ref _pollFailed, value); }

        /// <summary>The game as last published; null before the first poll finds one.</summary>
        public UserGameProgress? Game => _game;

        public UserSummary? User => _user;

        private void SetStatus<T>(ref T field, T value)
        {
            if (!EqualityComparer<T>.Default.Equals(field, value))
            {
                field = value;
                Changed?.Invoke(this, "status");
            }
        }

        // ----------------------------------------------------------------------------------------------------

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

        public void Publish(string type, object? data, bool replay = false)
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
            Changed?.Invoke(this, type);
        }

        public void PublishGame(UserGameProgress? game)
        {
            lock (_state)
            {
                PublishGameLocked(game);
            }
        }

        private void PublishGameLocked(UserGameProgress? game)
        {
            bool newGame = game?.GameId != _game?.GameId;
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
                    // Summed from the achievements, as the WPF app's GameInfo does: not every API fills the game's own.
                    earnedTruePoints = game.Achievements.Where(a => a.DateEarned != null).Sum(a => a.TrueRatio),
                    totalTruePoints = game.Achievements.Sum(a => a.TrueRatio),
                    percent = Math.Round(game.CompletionPercentage, 2),
                    publisher = game.Publisher,
                    developer = game.Developer,
                    genre = game.Genre,
                    released = game.Released,
                    images = new { title = game.ImageTitle, ingame = game.ImageIngame, boxArt = game.ImageBoxArt },
                    sets = game.AchievementSets.Select(s => new
                    {
                        name = s.SetName,
                        type = s.SetType.ToString(),
                        earned = s.EarnedAchievements,
                        total = s.TotalAchievements,
                    }),
                    // In the game's display order, as RetroAchievements lists them.
                    achievements = game.Achievements.Select(Card),
                }, replay: true);

                if (newGame && _labels.IsEnabled)
                {
                    _labels.ClearAllLabels(); // as the WPF app does on a game change
                }
                WriteGameLabels();

                // Keep the focus on a locked achievement of this game. As in the WPF app, a new game
                // (or a focus that got unlocked without a Refocus) starts at the first locked one.
                if (_focus == null || !IsLocked(_focus.Id))
                {
                    PublishFocus(game.Achievements.FirstOrDefault(a => a.DateEarned == null));
                }
            }
        }

        /// <summary>
        /// One achievement as the pages see it. <c>earnedAt</c> is null while locked; <c>set</c> is
        /// null for the core set.
        /// </summary>
        public static object Card(Achievement a) => new
        {
            id = a.Id,
            title = a.Title,
            description = a.Description,
            points = a.Points,
            trueRatio = a.TrueRatio,
            badge = a.BadgeUri,
            earnedAt = a.DateEarned,
            set = SetName(a),
            setType = a.SetType.ToString(),
        };

        private static string? SetName(Achievement a) => a.SetType == AchievementSetType.Core ? null : a.SetName;

        // The labels name the set, core included, only when the game has more than one, as the WPF app does.
        private string? LabelSet(Achievement? a) => _game?.AchievementSets.Count > 1 ? a?.SetName : null;

        /// <summary>The focused achievement; null when the game has nothing left to unlock.</summary>
        public Achievement? Focus => _focus;

        /// <summary>Focuses a locked achievement of the current game; false when there is no such one.</summary>
        public bool SetFocus(int id)
        {
            lock (_state)
            {
                Achievement? achievement = _game?.Achievements.FirstOrDefault(a => a.Id == id && a.DateEarned == null);
                if (achievement != null)
                {
                    PublishFocus(achievement);
                }
                return achievement != null;
            }
        }

        /// <summary>
        /// Moves the focus after the focused achievement was unlocked, to the one the user's refocus
        /// setting picks (AchievementTrackingService.FindNextFocus).
        /// </summary>
        public void Refocus(Achievement? next)
        {
            lock (_state)
            {
                PublishFocus(next);
            }
        }

        private bool IsLocked(int id) => _game?.Achievements.Any(a => a.Id == id && a.DateEarned == null) == true;

        // A page that connects later gets the focus too, including "nothing to focus" (data: null).
        private void PublishFocus(Achievement? achievement)
        {
            _focus = achievement;
            Publish("focus", achievement == null ? null : Card(achievement), replay: true);
            _labels.WriteFocusLabels(achievement, LabelSet(achievement));
        }

        public void PublishUser(UserSummary user)
        {
            lock (_state)
            {
                _user = user;
                UserName = user.UserName;
                Publish("user", new { name = user.UserName, points = user.TotalPoints, truePoints = user.TotalTruePoints, rank = user.Rank, motto = user.Motto, picture = user.UserPic }, replay: true);
                _labels.WriteUserInfoLabels(user);
            }
        }

        /// <summary>A real unlock: the alert, and the alert labels.</summary>
        public object PublishUnlock(Achievement achievement)
        {
            lock (_state)
            {
                object card = Card(achievement);
                Publish("unlock", card);
                _labels.WriteAlertLabels(achievement, LabelSet(achievement));
                return card;
            }
        }

        /// <summary>A real mastery: the alert, and the alert labels.</summary>
        public object PublishMastery(GameInfo game, int achievements, int points)
        {
            lock (_state)
            {
                object card = MasteryCard(game, achievements, points);
                Publish("mastery", card);
                _labels.WriteAlertLabels(game);
                return card;
            }
        }

        /// <summary>
        /// A mastery as the pages see it. <c>set</c> is null for the game's core set; a subset's mastery names it, and
        /// <c>setType</c> gives it the set's colours, as an unlock's card does.
        /// </summary>
        private static object MasteryCard(GameInfo game, int achievements, int points, string? set = null, AchievementSetType setType = AchievementSetType.Core) =>
            new { title = game.Title, console = game.ConsoleName, icon = game.BadgeUri, achievements, points, set, setType = setType.ToString() };

        /// <summary>
        /// Previews an unlock, as the WPF app's Test button does: the focused achievement, else the most
        /// recently earned one. A test never writes the alert labels.
        /// </summary>
        public object PublishTestUnlock()
        {
            lock (_state)
            {
                return PublishTestUnlockLocked();
            }
        }

        private object PublishTestUnlockLocked()
        {
            Achievement sample = _focus
                ?? _game?.Achievements.Where(a => a.DateEarned != null).OrderByDescending(a => a.DateEarned).FirstOrDefault()
                ?? new Achievement { Title = "Test Achievement", Description = "This is what an unlock looks like.", Points = 10 };
            object card = Card(sample);
            Publish("unlock", card);
            return card;
        }

        public object PublishTestMastery()
        {
            lock (_state)
            {
                object card = _game == null
                    ? MasteryCard(new GameInfo { Title = "Test Game", ConsoleName = "Console" }, 50, 400)
                    : MasteryCard(AchievementTrackingService.CreateGameInfoFromProgress(_game), _game.TotalAchievements, _game.TotalPoints);
                Publish("mastery", card);
                return card;
            }
        }

        /// <summary>Previews a subset unlock: the WPF app's sample Bonus achievement.</summary>
        public object PublishTestSubsetUnlock()
        {
            lock (_state)
            {
                object card = Card(new Achievement
                {
                    Title = "Bonus Challenge Complete!",
                    Description = "This is what a subset unlock looks like.",
                    Points = 25,
                    BadgeUri = "https://media.retroachievements.org/Badge/652178.png",
                    SetType = AchievementSetType.Bonus,
                    SetName = "Bonus",
                });
                Publish("unlock", card);
                return card;
            }
        }

        /// <summary>
        /// Previews a subset mastery: the current game's first subset (Bonus, Specialty, Exclusive or Challenge), else a
        /// sample Bonus set. The WPF app's test only renamed the core mastery, so it looked like one.
        /// </summary>
        public object PublishTestSubsetMastery()
        {
            lock (_state)
            {
                AchievementSetProgress? set = _game?.AchievementSets.FirstOrDefault(s => s.SetType is not (AchievementSetType.Core or AchievementSetType.Unknown));
                object card = _game == null || set == null
                    ? MasteryCard(_game == null ? new GameInfo { Title = "Test Game", ConsoleName = "Console" } : AchievementTrackingService.CreateGameInfoFromProgress(_game),
                        12, 150, "Bonus", AchievementSetType.Bonus)
                    : MasteryCard(AchievementTrackingService.CreateGameInfoFromProgress(_game), set.TotalAchievements,
                        _game.Achievements.Where(a => a.SetId == set.SetId).Sum(a => a.Points), set.SetName, set.SetType);
                Publish("mastery", card);
                return card;
            }
        }

        /// <summary>Switches the stream-label files on or off; on writes everything now.</summary>
        public void EnableLabels(bool enabled)
        {
            lock (_state)
            {
                _labels.IsEnabled = enabled;
                if (enabled)
                {
                    if (_user != null) _labels.WriteUserInfoLabels(_user);
                    WriteGameLabels();
                    _labels.WriteFocusLabels(_focus, LabelSet(_focus));
                }
            }
        }

        /// <summary>Empties the stream-label files (while they are on), as the WPF app's Stop does.</summary>
        public void ClearLabels()
        {
            lock (_state)
            {
                _labels.ClearAllLabels();
            }
        }

        /// <summary>
        /// Sends the overlay pages their settings; a page that connects later gets the latest. <paramref name="set"/>
        /// is the set the Achievement List shows, the app's set picker: a set's name, or null for the core set.
        /// </summary>
        public void PublishSettings(AppSettings settings, string? set = null)
        {
            lock (_state)
            {
                _settings = settings;
                _listSet = set;
                JsonObject recent = JsonSerializer.SerializeToNode(settings.RecentUnlocksOverlay, Json)!.AsObject();
                recent["timeZone"] = settings.RecentUnlocksAutoDetectTimezone ? null : IanaTimeZone(settings.RecentUnlocksTimezoneId);
                JsonObject achievements = JsonSerializer.SerializeToNode(settings.AchievementListOverlay, Json)!.AsObject();
                achievements["set"] = set;
                // A video's path stays here: the page gets the host's URL for it, which changes with the file.
                JsonObject alerts = JsonSerializer.SerializeToNode(settings.AlertsOverlay, Json)!.AsObject();
                foreach (string kind in VideoKinds)
                {
                    alerts[kind + "Video"]!["src"] = VideoFile(Video(settings, kind)) is { } file ? $"/video/{kind}?v={Version(file)}" : null;
                }
                Publish("settings", new
                {
                    focus = settings.FocusOverlay,
                    user = settings.UserInfoOverlay,
                    gameinfo = settings.GameInfoOverlay,
                    progress = settings.GameProgressOverlay,
                    recent,
                    achievements,
                    media = settings.RelatedMediaOverlay,
                    alerts,
                }, replay: true);
            }
        }

        // ---- Alert videos and the alerts layout editor --------------------------------------------------------

        private static readonly string[] VideoKinds = { "achievement", "mastery" };

        /// <summary>The video files the host serves, and their types. Alpha needs VP8 or VP9 WebM.</summary>
        public static readonly IReadOnlyDictionary<string, string> VideoTypes = new Dictionary<string, string>
        {
            [".webm"] = "video/webm",
            [".mp4"] = "video/mp4",
        };

        // The settings last published, which the videos and the layout editor go by, and the Achievement List's set.
        private AppSettings _settings = new();
        private string? _listSet;

        /// <summary>
        /// The file /video/{kind} serves: the settings' video for "achievement" or "mastery", if it is switched on and is a
        /// .webm or .mp4 file that exists; else null.
        /// </summary>
        public FileInfo? AlertVideoFile(string kind)
        {
            lock (_state)
            {
                return VideoFile(Video(_settings, kind));
            }
        }

        /// <summary>Changes as the file does: what a page's video URL and the ETag carry.</summary>
        public static string Version(FileInfo file) => $"{file.LastWriteTimeUtc.Ticks:x}-{file.Length:x}";

        private static AlertVideoSettings? Video(AppSettings settings, string kind) => kind switch
        {
            "achievement" => settings.AlertsOverlay.AchievementVideo,
            "mastery" => settings.AlertsOverlay.MasteryVideo,
            _ => null,
        };

        private static FileInfo? VideoFile(AlertVideoSettings? video)
        {
            if (video is not { Enabled: true, Path: { Length: > 0 } path } || !Path.IsPathFullyQualified(path)
                || !VideoTypes.ContainsKey(Path.GetExtension(path).ToLowerInvariant()))
            {
                return null;
            }
            FileInfo file = new(path);
            return file.Exists ? file : null;
        }

        /// <summary>
        /// A move from the alerts layout editor: the panel's place, or a video's place and scale (kept within 0.05 and
        /// 10). It changes the settings last published and publishes them again. False, changing nothing, for a video
        /// other than "achievement" or "mastery", or a number that isn't one.
        /// </summary>
        public bool MoveAlert(AlertLayout layout)
        {
            if (new[] { layout.Left, layout.Top, layout.X, layout.Y, layout.Scale }.Any(n => n is { } v && !(Math.Abs(v) <= 100_000)))
            {
                return false;
            }
            lock (_state)
            {
                AlertVideoSettings? video = layout.Video == null ? null : Video(_settings, layout.Video);
                if ((layout.Video != null || layout.X != null || layout.Y != null || layout.Scale != null) && video == null)
                {
                    return false;
                }
                AlertsOverlaySettings alerts = _settings.AlertsOverlay;
                (alerts.Left, alerts.Top) = (layout.Left ?? alerts.Left, layout.Top ?? alerts.Top);
                if (video != null)
                {
                    (video.X, video.Y) = (layout.X ?? video.X, layout.Y ?? video.Y);
                    video.Scale = layout.Scale is { } scale ? Math.Clamp(Math.Round(scale, 2), 0.05, 10) : video.Scale;
                }
                PublishSettings(_settings, _listSet);
                return true;
            }
        }

        /// <summary>
        /// The browser's (Intl) name for a saved time zone: Windows saves its own ids ("Tokyo Standard Time"),
        /// macOS and Linux IANA ones already. Null for none.
        /// </summary>
        public static string? IanaTimeZone(string? id) =>
            string.IsNullOrWhiteSpace(id) ? null : TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out string? iana) ? iana : id;

        // Game info, progress and the recent unlocks (newest first), as MainViewModel.WriteAllStreamLabels.
        // StreamLabelService does nothing while labels are off.
        private void WriteGameLabels()
        {
            if (_game == null || !_labels.IsEnabled) return;
            GameInfo info = AchievementTrackingService.CreateGameInfoFromProgress(_game);
            _labels.WriteGameInfoLabels(info, info.HasMultipleSets ? info.ActiveSet?.Name : null);
            _labels.WriteGameProgressLabels(info);
            _labels.WriteRecentUnlocksLabels(_game.Achievements.Where(a => a.DateEarned != null).OrderByDescending(a => a.DateEarned).ToList());
        }
    }

    /// <summary>Polls RetroAchievements (every 30 seconds by default) with the core's tracking service.</summary>
    public sealed class Tracker : BackgroundService
    {
        private readonly OverlayHub _hub;
        private CancellationTokenSource? _run;

        public Tracker(OverlayHub hub) => _hub = hub;

        /// <summary>
        /// Seconds between polls. RATRACKER_POLL_SECONDS shortens it for the end-to-end tests, as
        /// RAT_POLL_SECONDS does in the layout manager.
        /// </summary>
        public static TimeSpan PollInterval =>
            TimeSpan.FromSeconds(int.TryParse(Environment.GetEnvironmentVariable("RATRACKER_POLL_SECONDS"), out int seconds) && seconds > 0 ? seconds : 30);

        /// <summary>Starts over with the saved credentials (after they change).</summary>
        public void Restart() => Switch(null);

        // ---- Start and Stop, for the desktop app ----------------------------------------------------------

        private readonly object _switch = new();
        private bool _enabled = true;

        /// <summary>
        /// Polls again after <see cref="Stop"/>, starting over with the saved credentials. The standalone host
        /// polls from the start; the desktop app stops the tracker before starting the host and starts it when
        /// the user presses Start.
        /// </summary>
        public void Start() => Switch(true);

        /// <summary>Stops polling until <see cref="Start"/>. The hub keeps the last game, user and focus.</summary>
        public void Stop() => Switch(false);

        // CancelAsync: the tracker starts over on the thread pool, never on the caller's (the app's UI) thread.
        private void Switch(bool? enabled)
        {
            lock (_switch)
            {
                _enabled = enabled ?? _enabled;
                _run?.CancelAsync();
            }
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                CancellationTokenSource run = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                bool enabled;
                lock (_switch)
                {
                    _run = run;
                    enabled = _enabled;
                }
                try
                {
                    if (enabled)
                    {
                        await RunAsync(run.Token);
                    }
                    else
                    {
                        // Once the last poll has finished, so none writes them again.
                        _hub.ClearLabels();
                        _hub.PollFailed = false;
                        _hub.Status = "Stopped.";
                        await Task.Delay(Timeout.Infinite, run.Token);
                    }
                }
                catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                {
                    // Restart() with new credentials, or Start() or Stop().
                }
                finally
                {
                    lock (_switch)
                    {
                        _run = null;
                    }
                    run.Dispose();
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

            // The "API request logging" setting, as the WPF app's Start read it: every request in logs/diag-*.log.
            bool logging = SettingsService.Instance.Settings.EnableApiLogging;
            using ServiceFactory factory = new ServiceFactory(username, apiKey, new FeatureFlagService(enableApiLogging: logging), logging);
            AchievementTrackingService tracking = factory.GetTrackingService();
            string? pollingStatus = null;
            tracking.PollingStatusChanged += (_, e) => _hub.Status = pollingStatus = e.Status;
            tracking.AchievementsUnlocked += (_, e) =>
            {
                e.Achievements.ForEach(a => _hub.PublishUnlock(a));
                if (_hub.Focus is { } focus && e.Achievements.Any(a => a.Id == focus.Id))
                {
                    _hub.Refocus(tracking.FindNextFocus(focus, RefocusBehavior()));
                }
            };
            tracking.GameMastered += (_, e) => _hub.PublishMastery(e.Game,
                tracking.CurrentProgress?.TotalAchievements ?? 0, tracking.CurrentProgress?.TotalPoints ?? 0);

            // A full rest after each poll, as the WPF app's countdown gave: on a fixed schedule a slow
            // RetroAchievements would get the next poll straight after the last one.
            while (true)
            {
                try
                {
                    // A failed poll (a refused key, RA down) comes back in the result, not as an exception.
                    // Once polls work again the status goes back to the tracker's own.
                    PollingResult result = await tracking.PollAsync(cancellationToken);
                    _hub.PollFailed = !result.Success;
                    _hub.Status = result.Success
                        ? result.ErrorMessage ?? pollingStatus ?? _hub.Status
                        : "RetroAchievements error: " + result.ErrorMessage;
                    if (tracking.CurrentUser != null)
                    {
                        _hub.PublishUser(tracking.CurrentUser);
                    }
                    _hub.PublishGame(tracking.CurrentProgress);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    _hub.PollFailed = true;
                    _hub.Status = "RetroAchievements error: " + e.Message;
                }
                await Task.Delay(PollInterval, cancellationToken);
            }
        }

        private static RefocusBehaviorEnum RefocusBehavior() =>
            Enum.TryParse(SettingsService.Instance.Settings.RefocusBehavior, out RefocusBehaviorEnum behavior)
                ? behavior
                : RefocusBehaviorEnum.GO_TO_NEXT;

        private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
