using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Web;
using WireMock;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;
using WireMock.Settings;
using WireMock.Types;
using WireMock.Util;

namespace RATracker.Tests.Support;

/// <summary>An achievement on the fake. Locked while <see cref="Softcore"/> is null.</summary>
public sealed class FakeAchievement
{
    public int Id { get; init; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public int Points { get; set; } = 5;
    public int TrueRatio { get; set; } = 10;
    public int DisplayOrder { get; set; }

    /// <summary>When it was unlocked; RA sets this for a hardcore unlock too.</summary>
    public DateTime? Softcore { get; set; }

    /// <summary>When it was unlocked in hardcore; null for a softcore-only unlock.</summary>
    public DateTime? Hardcore { get; set; }
}

/// <summary>
/// An achievement set. A subset is a game of its own (<see cref="GameId"/>) attached to the base game
/// as a bonus, specialty or exclusive set.
/// </summary>
public sealed class FakeSet
{
    public int Id { get; init; }

    /// <summary>Null for a core set, as RA sends it (the app then calls it "Core").</summary>
    public string? Title { get; init; }

    /// <summary>core, bonus, specialty, exclusive or challenge: its role for the base game.</summary>
    public string Type { get; init; } = "core";

    public long GameId { get; init; }
    public List<FakeAchievement> Achievements { get; } = new();
}

/// <summary>A game on the fake: its core set and any subsets.</summary>
public sealed class FakeGame
{
    public long Id { get; init; }
    public string Title { get; init; } = "";
    public int ConsoleId { get; init; } = 3;
    public string ConsoleName { get; init; } = "SNES/Super Famicom";
    public string Publisher { get; init; } = "Test Publisher";
    public string Developer { get; init; } = "Test Developer";
    public string Genre { get; init; } = "Platformer";
    public string Released { get; init; } = "1990-11-21";
    public FakeSet Core { get; init; } = null!;
    public List<FakeSet> Subsets { get; } = new();

    /// <summary>When the user last played it; null if never.</summary>
    public DateTime? LastPlayed { get; set; }

    public string ImageIcon => $"/Images/{Id:D6}.png";
    public string ImageTitle => $"/Images/{Id:D6}-title.png";
    public string ImageIngame => $"/Images/{Id:D6}-ingame.png";
    public string ImageBoxArt => $"/Images/{Id:D6}-box.png";

    public IEnumerable<FakeSet> Sets => Subsets.Prepend(Core);
    public IEnumerable<FakeAchievement> All => Sets.SelectMany(s => s.Achievements);
}

/// <summary>
/// A stand-in for RetroAchievements on a loopback port: one user and their games, served with the v1 and
/// v2 shapes RATracker.Core reads (Http/V1/V1ApiModels.cs, Services/V2ProgressService.cs, docs/v1, docs/v2).
/// Tests change the state (add a game, play it, unlock) and every endpoint agrees, or make it fail
/// (<see cref="Fail"/>, <see cref="GoDown"/>). A request the fake doesn't know is answered 404 and listed in
/// <see cref="Unrecognised"/>, which every test should find empty. It also serves the bit of the website the desktop
/// app's sign-in uses: /login and /settings.
/// </summary>
public sealed class FakeRa : IDisposable
{
    public const string UserName = "TestUser";
    public const string ApiKey = "test-api-key";
    public const string Ulid = "01JTESTUSER0000000000000AA";
    public const string Media = "https://media.retroachievements.org";

    private WireMockServer _server;
    private readonly object _state = new();
    private readonly ConcurrentDictionary<string, (int Status, string Body, int? RetryAfter)> _faults = new();
    private readonly ConcurrentQueue<(DateTime At, string Call)> _calls = new();
    private readonly ConcurrentQueue<string> _unrecognised = new();
    private readonly Dictionary<long, FakeGame> _games = new();
    private int _nextAchievementId = 1000;
    private int _nextSetId = 500;

    public FakeRa()
    {
        _server = Listen("http://127.0.0.1:" + FreePort());
        Url = _server.Url!;
    }

    private WireMockServer Listen(string url)
    {
        WireMockServer server = WireMockServer.Start(new WireMockServerSettings { Urls = new[] { url } });
        server.Given(Request.Create().WithPath("/*").UsingAnyMethod()).RespondWith(Response.Create().WithCallback(Handle));
        return server;
    }

    /// <summary>The value for RATRACKER_RA_SERVER.</summary>
    public string Url { get; }

    /// <summary>Hardcore points: v1's TotalPoints.</summary>
    public int Points { get; set; } = 1000;
    public int SoftcorePoints { get; set; } = 30;
    public int TruePoints { get; set; } = 2500;

    /// <summary>Null for an unranked user, as v1 sends it.</summary>
    public int? Rank { get; set; } = 42;
    public string Motto { get; set; } = "Test motto";
    public string RichPresence { get; set; } = "Playing";

    /// <summary>
    /// The bad-key switch: while set, every request is refused as one with a wrong key (a key the user
    /// regenerated on the site, say).
    /// </summary>
    public bool RejectKey { get; set; }

    /// <summary>The account's password on the website (<see cref="Website"/>).</summary>
    public string Password { get; set; } = "test-password";

    /// <summary>Whether /settings has the Web API key in it; off, as if the site moved it.</summary>
    public bool KeyOnSettingsPage { get; set; } = true;

    // ---- State ----------------------------------------------------------------------------------------

    /// <summary>
    /// A game with <paramref name="core"/> core achievements and the given subsets. The first game added
    /// is the one being played. Achievement ids rise in display order; set DisplayOrder to shuffle them.
    /// </summary>
    public FakeGame AddGame(long id, string title, int core, params (string Type, string Title, int Count)[] subsets)
    {
        lock (_state)
        {
            FakeGame game = new FakeGame { Id = id, Title = title, Core = NewSet(id, "core", null, title, core) };
            long subsetGameId = id * 10;
            foreach ((string type, string subsetTitle, int count) in subsets)
            {
                game.Subsets.Add(NewSet(++subsetGameId, type, subsetTitle, subsetTitle, count));
            }
            _games[id] = game;
            if (_games.Count == 1)
            {
                Play(game);
            }
            return game;
        }
    }

    private FakeSet NewSet(long gameId, string type, string? title, string name, int count)
    {
        FakeSet set = new FakeSet { Id = ++_nextSetId, Type = type, Title = title, GameId = gameId };
        for (int i = 0; i < count; i++)
        {
            int achievementId = ++_nextAchievementId;
            set.Achievements.Add(new FakeAchievement
            {
                Id = achievementId,
                Title = $"{name} {i + 1}",
                Description = $"Do thing {i + 1} in {name}",
                Points = 5 + i,
                TrueRatio = 10 + i,
                DisplayOrder = i + 1,
            });
        }
        return set;
    }

    /// <summary>The user starts playing the game: it heads the recently played list and is their last game.</summary>
    public void Play(FakeGame game)
    {
        lock (_state)
        {
            // Strictly later than any other, even within the same second.
            DateTime latest = _games.Values.Max(g => g.LastPlayed) ?? DateTime.MinValue;
            DateTime now = Truncate(DateTime.UtcNow);
            game.LastPlayed = now > latest ? now : latest.AddSeconds(1);
        }
    }

    /// <summary>Unlocks an achievement, by default in hardcore and now. A hardcore unlock sets both dates.</summary>
    public void Unlock(FakeAchievement achievement, bool hardcore = true, DateTime? atUtc = null)
    {
        lock (_state)
        {
            DateTime at = Truncate(atUtc ?? DateTime.UtcNow);
            achievement.Softcore ??= at;
            if (hardcore)
            {
                achievement.Hardcore = at;
            }
        }
    }

    /// <summary>Applies several changes at once, so no request sees only some of them.</summary>
    public void Change(Action change)
    {
        lock (_state)
        {
            change();
        }
    }

    // ---- Trouble --------------------------------------------------------------------------------------

    /// <summary>
    /// Answers every request whose path starts with <paramref name="path"/> ("/v2/", "/API/", or one endpoint)
    /// with this status and body instead, plus a Retry-After header when given, until <see cref="Recover"/>.
    /// Status 200 with a broken body is a malformed answer. The requests are still logged.
    /// </summary>
    public void Fail(string path, int status, string body = "", int? retryAfter = null) => _faults[path] = (status, body, retryAfter);

    /// <summary>How long every answer takes, as when RetroAchievements is slow.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>Answers every request normally again.</summary>
    public void Recover() => _faults.Clear();

    /// <summary>Stops listening, so every request is refused, as when RetroAchievements is down.</summary>
    public void GoDown() => _server.Stop();

    /// <summary>Listens again on the same port.</summary>
    public void ComeBack() => _server = Listen(Url);

    // ---- Request log ----------------------------------------------------------------------------------

    /// <summary>Every request so far, as path?query with the query decoded.</summary>
    public IReadOnlyList<string> Calls => _calls.Select(c => c.Call).ToList();

    public int CallsTo(string fragment) => _calls.Count(c => c.Call.Contains(fragment, StringComparison.Ordinal));

    /// <summary>When each request containing <paramref name="fragment"/> arrived (UTC).</summary>
    public IReadOnlyList<DateTime> TimesOf(string fragment) =>
        _calls.Where(c => c.Call.Contains(fragment, StringComparison.Ordinal)).Select(c => c.At).ToList();

    /// <summary>Requests the fake doesn't know, with the reason. Assert it is empty after each test.</summary>
    public IReadOnlyList<string> Unrecognised => _unrecognised.ToList();

    public void Dispose() => _server.Stop();

    // ---- Routing --------------------------------------------------------------------------------------

    private sealed class UnrecognisedException : Exception
    {
        public UnrecognisedException(string reason) : base(reason) { }
    }

    private ResponseMessage Handle(IRequestMessage request)
    {
        string rawQuery = (request.RawQuery ?? "").TrimStart('?');
        string call = request.Path + (rawQuery.Length == 0 ? "" : "?" + Uri.UnescapeDataString(rawQuery));
        _calls.Enqueue((DateTime.UtcNow, call));
        if (Delay > TimeSpan.Zero) Thread.Sleep(Delay);
        NameValueCollection query = HttpUtility.ParseQueryString(rawQuery);
        foreach ((string path, (int status, string body, int? retryAfter)) in _faults)
        {
            if (request.Path.StartsWith(path, StringComparison.Ordinal))
            {
                ResponseMessage fault = Text(status, body, "application/json");
                if (retryAfter != null) fault.AddHeader("Retry-After", retryAfter.Value.ToString(CultureInfo.InvariantCulture));
                return fault;
            }
        }
        try
        {
            if (Website(request) is { } page)
            {
                return page;
            }
            if (request.Method != "GET")
            {
                throw new UnrecognisedException("only GET is served");
            }
            lock (_state)
            {
                return Route(request, query);
            }
        }
        catch (UnrecognisedException e)
        {
            _unrecognised.Enqueue($"{request.Method} {call}: {e.Message}");
            return Text(404, "{\"message\":\"not faked: " + e.Message + "\"}", "application/json");
        }
    }

    private ResponseMessage Route(IRequestMessage request, NameValueCollection q)
    {
        string path = request.Path;
        const string user = "/v2/users/" + UserName;
        switch (path)
        {
            case "/API/API_GetUserSummary.php":
                return V1(q, new[] { "g", "a" }, UserSummary, RejectKey);
            case "/API/API_GetUserRecentlyPlayedGames.php":
                return V1(q, new[] { "c", "o" }, () => RecentlyPlayed(q), RejectKey);
            case "/API/API_GetUserRecentAchievements.php":
                // The app also sends c=, which this endpoint doesn't take (docs/v1): RA ignores it.
                return V1(q, new[] { "m", "c" }, () => RecentAchievements(q), RejectKey);
            case "/API/API_GetGameInfoAndUserProgress.php":
                return V1(q, new[] { "g", "a" }, () => GameInfoAndUserProgress(Game(q["g"])), RejectKey);
            case user:
                return V2(request, q, new string[0], () => UserResource());
            case user + "/player-games" when q["filter[gameId]"] != null:
                // The v2 per-game progress, tried only when the v1 game call fails (V2ProgressService).
                Require(q, "include", "game,achievementSets,playerAchievementSets");
                return V2(request, q, new[] { "include", "filter[gameId]" }, () => PlayerGame(Game(q["filter[gameId]"])));
            case user + "/player-games":
                Require(q, "include", "game");
                Require(q, "sort", null, "-lastPlayedAt");
                return V2(request, q, new[] { "include", "sort", "page[size]", "page[number]" }, () => PlayerGames(q));
            case user + "/player-achievements":
                Require(q, "include", null, "achievement");
                return V2(request, q, new[] { "include", "filter[gameId]", "filter[achievementSetId]", "page[size]", "page[number]" }, () => PlayerAchievements(q));
            case user + "/player-achievement-sets":
                Require(q, "include", "achievementSet");
                return V2(request, q, new[] { "include", "filter[gameId]" }, () => PlayerAchievementSets(Game(q["filter[gameId]"])));
            case "/v2/systems":
                // Only the desktop app's "Test V2 connection" asks (V2Client.TestConnectivityAsync), for one.
                Require(q, "page[size]", "1");
                return V2(request, q, new[] { "page[size]" }, () => new
                {
                    data = new[] { new { type = "systems", id = "3", attributes = new { name = "SNES/Super Famicom", nameShort = "SNES" } } },
                });
            case "/v2/achievements":
                Require(q, "include", "achievementSet");
                return V2(request, q, new[] { "include", "filter[gameId]", "page[size]", "page[number]" }, () => Achievements(Game(q["filter[gameId]"]), q));
        }
        if (path.StartsWith("/v2/games/", StringComparison.Ordinal))
        {
            Require(q, "include", "achievementSets");
            return V2(request, q, new[] { "include" }, () => GameWithSets(Game(path["/v2/games/".Length..])));
        }
        throw new UnrecognisedException("no such endpoint");
    }

    private static void Require(NameValueCollection q, string key, params string?[] allowed)
    {
        if (!allowed.Contains(q[key]))
        {
            throw new UnrecognisedException($"{key}={q[key] ?? "(none)"} is not one of {string.Join(", ", allowed.Select(a => a ?? "(none)"))}");
        }
    }

    private static void OnlyKeys(NameValueCollection q, IEnumerable<string> allowed)
    {
        foreach (string? key in q.AllKeys)
        {
            if (key == null || !allowed.Contains(key))
            {
                throw new UnrecognisedException($"unexpected parameter '{key}'");
            }
        }
    }

    private FakeGame Game(string? id) =>
        long.TryParse(id, out long gameId) && _games.TryGetValue(gameId, out FakeGame? game)
            ? game
            : throw new UnrecognisedException($"no game {id ?? "(none)"} on the fake");

    // v1 authenticates with the y= query parameter. The repo's code says a wrong or missing key gets a 401
    // (V1ApiClient); the docs don't give the body, and the app never reads it.
    private static ResponseMessage V1(NameValueCollection q, string[] keys, Func<object> body, bool rejectKey)
    {
        OnlyKeys(q, keys.Concat(new[] { "y", "z", "u" }));
        foreach (string who in new[] { "u", "z" })
        {
            if (q[who] != null && q[who] != UserName)
            {
                throw new UnrecognisedException($"{who}={q[who]} is not the fake's user");
            }
        }
        return q["y"] == ApiKey && !rejectKey
            ? Json(body(), "application/json")
            : Text(401, "{\"message\":\"Unauthenticated.\"}", "application/json");
    }

    // v2 authenticates with the X-API-Key header and answers a wrong one with a JSON 401
    // (docs/guides/v2-status.md). The error body below is the JSON:API form; its exact text isn't documented.
    private ResponseMessage V2(IRequestMessage request, NameValueCollection q, string[] keys, Func<object> body)
    {
        OnlyKeys(q, keys);
        string? key = request.Headers?.FirstOrDefault(h => string.Equals(h.Key, "X-API-Key", StringComparison.OrdinalIgnoreCase)).Value?.FirstOrDefault();
        return key == ApiKey && !RejectKey
            ? Json(body(), "application/vnd.api+json")
            : Text(401, "{\"errors\":[{\"status\":\"401\",\"title\":\"Unauthenticated.\"}]}", "application/vnd.api+json");
    }

    // ---- The website -------------------------------------------------------------------------------------

    private const string SessionCookie = "retroachievements_session";

    /// <summary>
    /// The pages the sign-in (RATracker.Core/Http/RaSignIn.cs) works on: a sign-in form whose fields only count what
    /// input events report, as React's do, and the settings page as the site's Inertia 3 renders it, the page JSON in
    /// <c>&lt;script data-page="app" type="application/json"&gt;</c> before an empty <c>#app</c>, escaped as Inertia's
    /// buildSSRBody does. Signing in sets the session cookie /settings asks for. Null for the API.
    /// </summary>
    private ResponseMessage? Website(IRequestMessage request)
    {
        bool signedIn = request.Cookies?.TryGetValue(SessionCookie, out string? session) == true && session == "signed-in";
        switch (request.Method, request.Path)
        {
            case ("GET", "/"):
                return Html("<h1>RetroAchievements</h1><p>" + (signedIn ? "Signed in as " + UserName : "Not signed in") + "</p>");
            case ("GET", "/login"):
                return signedIn ? Redirect("/") : Html(LoginPage);
            case ("POST", "/login"):
                NameValueCollection form = HttpUtility.ParseQueryString(request.Body ?? "");
                if (!string.Equals(form["username"], UserName, StringComparison.OrdinalIgnoreCase) || form["password"] != Password)
                {
                    return Redirect("/login"); // as Laravel: back to the form, with an error
                }
                ResponseMessage home = Redirect("/");
                home.AddHeader("Set-Cookie", SessionCookie + "=signed-in; Path=/; HttpOnly");
                return home;
            case ("GET", "/settings"):
                if (!signedIn)
                {
                    return Redirect("/login");
                }
                string props = JsonSerializer.Serialize(new
                {
                    component = "settings",
                    // auth.user is shared on every page (the site's HandleInertiaRequests); userSettings is the page's own.
                    props = new
                    {
                        auth = new { user = new { displayName = UserName, username = UserName } },
                        userSettings = new { displayName = UserName, apiKey = KeyOnSettingsPage ? ApiKey : null },
                    },
                    url = "/settings",
                });
                string json = props.Replace("/", @"\/").Replace("<", @"\u003c");
                return Html($"<script data-page=\"app\" type=\"application/json\">{json}</script><div id=\"app\"></div>");
        }
        return null;
    }

    // React keeps what was typed in its own state, from input events, and ignores a value set through the field
    // itself (it tracks those, to tell them from typing): this page does the same, and sends what it kept.
    private const string LoginPage = """
        <form id="login" method="post" action="/login">
          <input name="username" type="text" autocomplete="username">
          <input name="password" type="password" autocomplete="current-password">
          <button type="submit">Sign in</button>
        </form>
        <script>
          var proto = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value');
          var state = {};
          document.querySelectorAll('#login input').forEach(function (input) {
            var tracked = '';
            Object.defineProperty(input, 'value', {
              get: function () { return proto.get.call(input); },
              set: function (v) { tracked = String(v); proto.set.call(input, v); },
            });
            input.addEventListener('input', function () {
              var now = proto.get.call(input);
              if (now !== tracked) { tracked = now; state[input.name] = now; }
            });
          });
          document.getElementById('login').addEventListener('submit', function (e) {
            e.preventDefault();
            document.querySelectorAll('#login input').forEach(function (input) { proto.set.call(input, state[input.name] || ''); });
            e.target.submit();
          });
        </script>
        """;

    private static ResponseMessage Html(string body) =>
        Text(200, "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>RetroAchievements</title></head><body>" + body + "</body></html>", "text/html; charset=utf-8");

    private static ResponseMessage Redirect(string path)
    {
        ResponseMessage response = Text(302, "", "text/html");
        response.AddHeader("Location", path);
        return response;
    }

    // ---- v1 responses (docs/v1, Http/V1/V1ApiModels.cs) ---------------------------------------------------

    private IEnumerable<FakeGame> Played => _games.Values.Where(g => g.LastPlayed != null).OrderByDescending(g => g.LastPlayed);

    private object UserSummary() => new
    {
        User = UserName,
        ULID = Ulid,
        MemberSince = "2020-01-01 00:00:00",
        RichPresenceMsg = RichPresence,
        LastGameID = Played.FirstOrDefault()?.Id ?? 0,
        TotalPoints = Points,
        TotalSoftcorePoints = SoftcorePoints,
        TotalTruePoints = TruePoints,
        Motto,
        Rank,
        UserPic = "/UserPic/" + UserName + ".png",
        Status = "Online",
    };

    private object RecentlyPlayed(NameValueCollection q)
    {
        int count = Math.Min(int.Parse(q["c"] ?? "10", CultureInfo.InvariantCulture), 50);
        int offset = int.Parse(q["o"] ?? "0", CultureInfo.InvariantCulture);
        return Played.Skip(offset).Take(count).Select(g => new
        {
            GameID = g.Id,
            ConsoleID = g.ConsoleId,
            g.ConsoleName,
            g.Title,
            g.ImageIcon,
            g.ImageTitle,
            g.ImageIngame,
            g.ImageBoxArt,
            LastPlayed = V1Date(g.LastPlayed!.Value),
            AchievementsTotal = g.Core.Achievements.Count,
            NumPossibleAchievements = g.Core.Achievements.Count,
            PossibleScore = g.Core.Achievements.Sum(a => a.Points),
            NumAchieved = g.Core.Achievements.Count(a => a.Softcore != null),
            ScoreAchieved = g.Core.Achievements.Where(a => a.Softcore != null).Sum(a => a.Points),
            NumAchievedHardcore = g.Core.Achievements.Count(a => a.Hardcore != null),
            ScoreAchievedHardcore = g.Core.Achievements.Where(a => a.Hardcore != null).Sum(a => a.Points),
        }).ToArray();
    }

    // Unlocks in the last m minutes (default 60), newest first, across every game. A subset's unlock
    // reports the subset's own game, as RA names it: "Base [Subset - Name]".
    private object RecentAchievements(NameValueCollection q)
    {
        DateTime since = DateTime.UtcNow.AddMinutes(-int.Parse(q["m"] ?? "60", CultureInfo.InvariantCulture));
        return _games.Values
            .SelectMany(g => g.Sets.SelectMany(s => s.Achievements.Select(a => (Game: g, Set: s, Achievement: a))))
            .Where(x => x.Achievement.Softcore != null && (x.Achievement.Hardcore ?? x.Achievement.Softcore) >= since)
            .OrderByDescending(x => x.Achievement.Hardcore ?? x.Achievement.Softcore)
            .Select(x => new
            {
                Date = V1Date((x.Achievement.Hardcore ?? x.Achievement.Softcore)!.Value),
                HardcoreMode = x.Achievement.Hardcore != null ? 1 : 0,
                AchievementID = x.Achievement.Id,
                x.Achievement.Title,
                x.Achievement.Description,
                BadgeName = Badge(x.Achievement),
                x.Achievement.Points,
                x.Achievement.TrueRatio,
                Type = (string?)null,
                GameTitle = x.Set == x.Game.Core ? x.Game.Title : $"{x.Game.Title} [Subset - {x.Set.Title}]",
                GameIcon = x.Game.ImageIcon,
                GameID = x.Set.GameId,
                x.Game.ConsoleName,
                BadgeURL = "/Badge/" + Badge(x.Achievement) + ".png",
                GameURL = "/game/" + x.Set.GameId,
            })
            .ToArray();
    }

    // The core set only: v1 has no subsets. DateEarned/DateEarnedHardcore are present only when earned.
    private object GameInfoAndUserProgress(FakeGame game)
    {
        List<FakeAchievement> core = game.Core.Achievements;
        Dictionary<string, object> achievements = core.ToDictionary(a => a.Id.ToString(CultureInfo.InvariantCulture), a =>
        {
            Dictionary<string, object?> fields = new()
            {
                ["ID"] = a.Id,
                ["NumAwarded"] = 100,
                ["NumAwardedHardcore"] = 50,
                ["Title"] = a.Title,
                ["Description"] = a.Description,
                ["Points"] = a.Points,
                ["TrueRatio"] = a.TrueRatio,
                ["Author"] = "TestAuthor",
                ["DateModified"] = "2020-01-01 00:00:00",
                ["DateCreated"] = "2020-01-01 00:00:00",
                ["BadgeName"] = Badge(a),
                ["DisplayOrder"] = a.DisplayOrder,
                ["MemAddr"] = "0123456789abcdef0123456789abcdef",
                ["type"] = null,
            };
            if (a.Softcore != null) fields["DateEarned"] = V1Date(a.Softcore.Value);
            if (a.Hardcore != null) fields["DateEarnedHardcore"] = V1Date(a.Hardcore.Value);
            return (object)fields;
        });
        int earned = core.Count(a => a.Softcore != null), earnedHardcore = core.Count(a => a.Hardcore != null);
        return new
        {
            ID = game.Id,
            game.Title,
            ConsoleID = game.ConsoleId,
            ForumTopicID = 1,
            Flags = 0,
            game.ImageIcon,
            game.ImageTitle,
            game.ImageIngame,
            game.ImageBoxArt,
            game.Publisher,
            game.Developer,
            game.Genre,
            game.Released,
            ReleasedAtGranularity = "day",
            IsFinal = false,
            game.ConsoleName,
            ParentGameID = (long?)null,
            NumDistinctPlayers = 100,
            NumAchievements = core.Count,
            Achievements = achievements,
            NumAwardedToUser = earned,
            NumAwardedToUserHardcore = earnedHardcore,
            UserCompletion = Percent(earned, core.Count),
            UserCompletionHardcore = Percent(earnedHardcore, core.Count),
        };
    }

    // ---- v2 responses (docs/v2, Services/V2ProgressService.cs) --------------------------------------------

    private object UserResource() => new
    {
        data = new
        {
            type = "users",
            id = Ulid,
            attributes = new
            {
                displayName = UserName,
                avatarUrl = Media + "/UserPic/" + UserName + ".png",
                motto = Motto,
                points = SoftcorePoints,
                pointsHardcore = Points,
                pointsWeighted = TruePoints,
                isUnranked = Rank == null,
                richPresence = RichPresence,
            },
        },
    };

    // Most recently played first (the default sort, -lastPlayedAt), with each game included.
    private object PlayerGames(NameValueCollection q)
    {
        List<FakeGame> played = Played.ToList();
        return Page(played, q, g => new
        {
            type = "player-games",
            id = Str(3_000_000 + g.Id),
            attributes = PlayerGameAttributes(g),
            relationships = new { game = new { data = Ref("games", g.Id) } },
        }, page => page.Select(GameResource).ToArray());
    }

    private static object PlayerGameAttributes(FakeGame g) => new
    {
        lastPlayedAt = V2Date(g.LastPlayed!.Value),
        firstUnlockAt = V2Date(g.All.Min(a => a.Softcore)),
        lastUnlockAt = V2Date(g.All.Max(a => a.Softcore)),
        lastUnlockHardcoreAt = V2Date(g.All.Max(a => a.Hardcore)),
        beatenAt = (string?)null,
        beatenHardcoreAt = (string?)null,
        playtimeTotalSeconds = 600,
    };

    // One game's record (filter[gameId]), with the game, its sets and the user's progress per set. The sets
    // list no achievements: player-games carries no per-achievement list (docs/guides/v2-status.md).
    private object PlayerGame(FakeGame game)
    {
        if (game.LastPlayed == null)
        {
            return new { data = Array.Empty<object>() };
        }
        List<FakeSet> engaged = Engaged(game);
        return new
        {
            data = new[]
            {
                new
                {
                    type = "player-games",
                    id = Str(3_000_000 + game.Id),
                    attributes = PlayerGameAttributes(game),
                    relationships = new
                    {
                        game = new { data = Ref("games", game.Id) },
                        achievementSets = new { data = game.Sets.Select(s => Ref("achievement-sets", s.Id)).ToArray() },
                        playerAchievementSets = new { data = engaged.Select(s => Ref("player-achievement-sets", 2_000_000 + s.Id)).ToArray() },
                    },
                },
            },
            included = game.Sets.Select(s => SetResource(game, s))
                .Prepend(GameResource(game))
                .Concat(engaged.Select(s => PlayerSetResource(game, s)))
                .ToArray(),
        };
    }

    private static object GameResource(FakeGame g) => new { type = "games", id = Str(g.Id), attributes = GameAttributes(g) };

    private static object GameAttributes(FakeGame g) => new
    {
        title = g.Title,
        sortTitle = g.Title.ToLowerInvariant(),
        badgeUrl = Media + g.ImageIcon,
        imageBoxArtUrl = Media + g.ImageBoxArt,
        imageTitleUrl = Media + g.ImageTitle,
        imageIngameUrl = Media + g.ImageIngame,
        releasedAt = g.Released + "T00:00:00.000000Z",
        releasedAtGranularity = "day",
        achievementsPublished = g.Core.Achievements.Count,
        pointsTotal = g.Core.Achievements.Sum(a => a.Points),
        pointsWeighted = g.Core.Achievements.Sum(a => a.TrueRatio),
    };

    // Newest first (-unlockedAt). Filtered by game, only that game's own (core) unlocks come back: a
    // subset's achievements belong to the subset's game (docs/v2/player-achievements.md); a subset's
    // unlocks come by achievementSetId.
    private object PlayerAchievements(NameValueCollection q)
    {
        IEnumerable<(FakeSet Set, FakeAchievement Achievement)> all = _games.Values
            .SelectMany(g => g.Sets)
            .SelectMany(s => s.Achievements.Select(a => (s, a)));
        if (q["filter[gameId]"] is string gameId)
        {
            long id = Game(gameId).Id;
            all = all.Where(x => x.Set.GameId == id);
        }
        if (q["filter[achievementSetId]"] is string setId)
        {
            all = all.Where(x => x.Set.Id.ToString(CultureInfo.InvariantCulture) == setId);
            if (!all.Any() && !_games.Values.SelectMany(g => g.Sets).Any(s => s.Id.ToString(CultureInfo.InvariantCulture) == setId))
            {
                throw new UnrecognisedException($"no set {setId} on the fake");
            }
        }
        List<FakeAchievement> unlocks = all.Select(x => x.Achievement)
            .Where(a => a.Softcore != null)
            .OrderByDescending(a => a.Softcore)
            .ToList();
        bool withAchievement = q["include"] == "achievement";
        return Page(unlocks, q, a => new
        {
            type = "player-achievements",
            id = Str(1_000_000 + a.Id),
            attributes = new { unlockedAt = V2Date(a.Softcore), unlockedHardcoreAt = V2Date(a.Hardcore) },
            relationships = new { achievement = new { data = Ref("achievements", a.Id) } },
        }, page => withAchievement ? page.Select(a => AchievementResource(a, null)).ToArray() : null);
    }

    // The user's progress per set of the game, for the sets they have unlocked something in.
    private object PlayerAchievementSets(FakeGame game)
    {
        List<FakeSet> engaged = Engaged(game);
        return new
        {
            data = engaged.Select(s => PlayerSetResource(game, s)).ToArray(),
            included = engaged.Select(s => SetResource(game, s)).ToArray(),
        };
    }

    private static List<FakeSet> Engaged(FakeGame game) => game.Sets.Where(s => s.Achievements.Any(a => a.Softcore != null)).ToList();

    private static object PlayerSetResource(FakeGame game, FakeSet s)
    {
        List<FakeAchievement> soft = s.Achievements.Where(a => a.Softcore != null).ToList();
        List<FakeAchievement> hard = s.Achievements.Where(a => a.Hardcore != null).ToList();
        return new
        {
            type = "player-achievement-sets",
            id = Str(2_000_000 + s.Id),
            attributes = new
            {
                achievementsUnlocked = soft.Count,
                achievementsUnlockedHardcore = hard.Count,
                points = soft.Sum(a => a.Points),
                pointsHardcore = hard.Sum(a => a.Points),
                pointsWeighted = hard.Sum(a => a.TrueRatio),
                completionPercentage = Fraction(soft.Count, s.Achievements.Count),
                completionPercentageHardcore = Fraction(hard.Count, s.Achievements.Count),
                lastUnlockAt = V2Date(soft.Max(a => a.Softcore)),
                lastUnlockHardcoreAt = V2Date(hard.Max(a => a.Hardcore)),
                completedAt = soft.Count == s.Achievements.Count ? V2Date(soft.Max(a => a.Softcore)) : null,
                completedHardcoreAt = hard.Count == s.Achievements.Count ? V2Date(hard.Max(a => a.Hardcore)) : null,
                setContext = new[] { new { achievementSetId = s.Id, gameId = game.Id, type = s.Type } },
            },
            relationships = new { achievementSet = new { data = Ref("achievement-sets", s.Id) } },
        };
    }

    private object GameWithSets(FakeGame game) => new
    {
        data = new
        {
            type = "games",
            id = Str(game.Id),
            attributes = GameAttributes(game),
            relationships = new { achievementSets = new { data = game.Sets.Select(s => Ref("achievement-sets", s.Id)).ToArray() } },
        },
        included = game.Sets.Select(s => SetResource(game, s)).ToArray(),
    };

    // Every achievement of the game, all its sets, each tagged with its set. In id order: the docs name
    // no default sort for this index, so the app can't count on display order.
    private object Achievements(FakeGame game, NameValueCollection q)
    {
        List<(FakeSet Set, FakeAchievement Achievement)> all = game.Sets
            .SelectMany(s => s.Achievements.Select(a => (s, a)))
            .OrderBy(x => x.a.Id)
            .ToList();
        return Page(all, q, x => AchievementResource(x.Achievement, x.Set),
            page => page.Select(x => x.Set).Distinct().Select(s => SetResource(game, s)).ToArray());
    }

    private static object AchievementResource(FakeAchievement a, FakeSet? set)
    {
        object attributes = new
        {
            title = a.Title,
            description = a.Description,
            points = a.Points,
            pointsWeighted = a.TrueRatio,
            badgeUrl = Media + "/Badge/" + Badge(a) + ".png",
            badgeLockedUrl = Media + "/Badge/" + Badge(a) + "_lock.png",
            type = (string?)null,
            state = "promoted",
            orderColumn = a.DisplayOrder,
        };
        // The set relationship's data comes with include=achievementSet only.
        return set == null
            ? new { type = "achievements", id = Str(a.Id), attributes }
            : new { type = "achievements", id = Str(a.Id), attributes, relationships = new { achievementSet = new { data = Ref("achievement-sets", set.Id) } } };
    }

    // The set as the game sees it: types[] pairs each game it is attached to with its role there. A
    // subset is its own game's core set and the base game's bonus (or specialty...) set.
    private static object SetResource(FakeGame game, FakeSet set) => new
    {
        type = "achievement-sets",
        id = Str(set.Id),
        attributes = new
        {
            title = set.Title,
            pointsTotal = set.Achievements.Sum(a => a.Points),
            pointsWeighted = set.Achievements.Sum(a => a.TrueRatio),
            achievementsPublished = set.Achievements.Count,
            achievementsUnpublished = 0,
            badgeUrl = Media + "/Images/set-" + set.Id + ".png",
            types = set == game.Core
                ? new object[] { new { gameId = game.Id, type = "core" } }
                : new object[] { new { gameId = set.GameId, type = "core" }, new { gameId = game.Id, type = set.Type } },
        },
    };

    // page[size] defaults to 50, at most 100 (docs/v2/README.md); meta.page is what the app reads for paging.
    private static object Page<T>(List<T> items, NameValueCollection q, Func<T, object> resource, Func<List<T>, object[]?> included)
    {
        int size = Math.Min(int.Parse(q["page[size]"] ?? "50", CultureInfo.InvariantCulture), 100);
        int number = int.Parse(q["page[number]"] ?? "1", CultureInfo.InvariantCulture);
        List<T> page = items.Skip((number - 1) * size).Take(size).ToList();
        Dictionary<string, object?> document = new()
        {
            ["data"] = page.Select(resource).ToArray(),
            ["meta"] = new { page = new { currentPage = number, lastPage = Math.Max(1, (items.Count + size - 1) / size), perPage = size, total = items.Count } },
        };
        if (included(page) is object[] sideLoaded)
        {
            document["included"] = sideLoaded;
        }
        return document;
    }

    // ---- Encoding -------------------------------------------------------------------------------------

    private static string Badge(FakeAchievement a) => a.Id.ToString("D5", CultureInfo.InvariantCulture);
    private static string Str(long id) => id.ToString(CultureInfo.InvariantCulture);
    private static object Ref(string type, long id) => new { type, id = Str(id) };
    private static string Percent(int earned, int total) => (total == 0 ? 0 : 100.0 * earned / total).ToString("0.00", CultureInfo.InvariantCulture) + "%";
    private static string Fraction(int earned, int total) => (total == 0 ? 0 : (double)earned / total).ToString("0.000000000", CultureInfo.InvariantCulture);

    /// <summary>v1 dates: UTC, "yyyy-MM-dd HH:mm:ss".</summary>
    public static string V1Date(DateTime utc) => utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    /// <summary>v2 dates: ISO 8601 UTC with Z.</summary>
    public static string? V2Date(DateTime? utc) => utc?.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);

    /// <summary>Whole seconds, as v1 reports them.</summary>
    public static DateTime Truncate(DateTime utc) => new(utc.Ticks - utc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);

    private static ResponseMessage Json(object body, string contentType) => Text(200, JsonSerializer.Serialize(body), contentType);

    private static ResponseMessage Text(int status, string body, string contentType)
    {
        ResponseMessage response = new()
        {
            StatusCode = status,
            BodyData = new BodyData { BodyAsString = body, DetectedBodyType = BodyType.String, Encoding = Encoding.UTF8 },
        };
        response.AddHeader("Content-Type", contentType);
        return response;
    }

    private static int FreePort()
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
