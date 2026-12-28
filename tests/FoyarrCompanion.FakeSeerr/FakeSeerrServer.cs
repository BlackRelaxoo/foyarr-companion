using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FoyarrCompanion.FakeSeerr;

/// <summary>
/// Behaves like Seerr where the plugin depends on it: sign-in by key and user number, refusals and their texts,
/// the strict check of parameters, and what older versions do not know. Written after reading Seerr 3.0.0 to 3.5.2;
/// that something works here does not prove that it works with a real Seerr.
/// </summary>
public sealed class FakeSeerrServer : IAsyncDisposable
{
    public const string Key = "fake-key-that-must-stay-secret";

    private readonly WebApplication _app;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private int _nextRequestId = 41;

    private FakeSeerrServer(WebApplication app, TimeProvider time)
    {
        _app = app;
        _time = time;
    }

    public Uri Address { get; private set; } = null!;

    public Version Version { get; set; } = new(3, 5, 2);

    /// <summary>Before 3.2 "updatedAt" stays at the time something was made (seen with a real 3.0.0).</summary>
    private bool KeepsTimes => Version >= new Version(3, 2);

    public bool CacheImages { get; set; } = true;

    public bool PartialRequestsEnabled { get; set; } = true;

    public bool EnableSpecialEpisodes { get; set; }

    public bool Initialized { get; set; } = true;

    public string StreamingRegion { get; set; } = "DE";

    public int MediaServerType { get; set; } = 2;

    /// <summary>Before every answer.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>If set, decides about a call before Seerr does. <c>null</c> lets the call through.</summary>
    public Func<HttpContext, IResult?>? Trouble { get; set; }

    public List<FakeUser> Users { get; } = [];

    public List<FakeTitle> Titles { get; } = [];

    public List<FakeMedia> Media { get; } = [];

    public List<FakeRequest> Requests { get; } = [];

    /// <summary>Titles in the order of trends, search results and rows, by number of the page. People are "null".</summary>
    public Dictionary<int, List<FakeTitle?>> Pages { get; } = [];

    public ConcurrentQueue<SeenCall> Calls { get; } = [];

    public static async Task<FakeSeerrServer> StartAsync(TimeProvider? time = null, string url = "http://127.0.0.1:0")
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls(url);
        builder.Logging.ClearProviders();
        var app = builder.Build();
        var server = new FakeSeerrServer(app, time ?? TimeProvider.System);
        app.Run(server.AnswerAsync);
        await app.StartAsync();
        server.Address = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First() + "/");
        return server;
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    public FakeUser AddUser(Guid? jellyfinUserId, int permissions = 32)
    {
        var user = new FakeUser { Id = Users.Count + 1, JellyfinUserId = jellyfinUserId, Permissions = permissions };
        Users.Add(user);
        return user;
    }

    public FakeTitle AddTitle(FakeTitle title)
    {
        Titles.Add(title);
        return title;
    }

    public FakeMedia MediaOf(FakeTitle title)
    {
        var media = Media.FirstOrDefault(m => m.Title == title);
        if (media is null)
        {
            media = new FakeMedia { Title = title };
            Media.Add(media);
        }

        return media;
    }

    /// <summary>A request as if it had been made earlier. Seasons are numbers; none for a film.</summary>
    public FakeRequest AddRequest(FakeUser by, FakeTitle title, int status, bool is4k = false, params int[] seasons)
    {
        var now = _time.GetUtcNow();
        var media = MediaOf(title);
        var request = new FakeRequest
        {
            Id = ++_nextRequestId,
            Media = media,
            By = by,
            Is4k = is4k,
            Status = status,
            CreatedAt = now,
            UpdatedAt = now,
        };
        request.Seasons.AddRange(seasons.Select(n => new FakeRequestSeason { Number = n, Status = status, UpdatedAt = now }));
        Requests.Add(request);
        var mediaStatus = status switch { 1 => 2, 2 or 4 => 3, _ => 1 };
        if (is4k)
        {
            media.Status4k = mediaStatus;
        }
        else if (media.Status is 1 or 7)
        {
            media.Status = mediaStatus;
        }

        foreach (var number in seasons)
        {
            var season = SeasonOf(media, number);
            if (is4k)
            {
                season.Status4k = mediaStatus;
            }
            else
            {
                season.Status = mediaStatus;
            }
        }

        return request;
    }

    /// <summary>Seerr's scan has found a film.</summary>
    public void Arrive(FakeTitle title)
    {
        var now = _time.GetUtcNow();
        var media = MediaOf(title);
        media.Status = 5;
        media.AddedAt = now;
        media.Downloads.Clear();
        foreach (var request in Requests.Where(r => r.Media == media && !r.Is4k && r.Status is 2 or 4))
        {
            request.Status = 5;
            request.UpdatedAt = KeepsTimes ? now : request.UpdatedAt;
        }
    }

    /// <summary>Seerr's scan has found episodes of a season: 4 some of them, 5 all of them.</summary>
    public void ArriveSeason(FakeTitle title, int number, int status)
    {
        var now = _time.GetUtcNow();
        var media = MediaOf(title);
        var season = SeasonOf(media, number);
        if (season.Status != status)
        {
            season.Status = status;
            season.UpdatedAt = KeepsTimes || season.UpdatedAt == default ? now : season.UpdatedAt;
            media.LastSeasonChange = status == 5 ? now : media.LastSeasonChange;
        }

        foreach (var request in Requests.Where(r => r.Media == media && !r.Is4k))
        {
            foreach (var asked in request.Seasons.Where(s => s.Number == number && status == 5 && s.Status == 2))
            {
                asked.Status = 5;
                asked.UpdatedAt = KeepsTimes ? now : asked.UpdatedAt;
            }

            if (request.Seasons.Count > 0 && request.Seasons.All(s => s.Status == 5) && request.Status == 2)
            {
                request.Status = 5;
                request.UpdatedAt = KeepsTimes ? now : request.UpdatedAt;
            }
        }

        var regular = title.Seasons.Where(s => s.Number != 0).ToList();
        media.Status = regular.All(s => media.Seasons.Any(m => m.Number == s.Number && m.Status == 5)) ? 5 : 4;
    }

    public static FakeMediaSeason SeasonOf(FakeMedia media, int number)
    {
        var season = media.Seasons.FirstOrDefault(s => s.Number == number);
        if (season is null)
        {
            season = new FakeMediaSeason { Number = number };
            media.Seasons.Add(season);
        }

        return season;
    }

    private static IResult Refused() => Results.Json(
        new { status = 403, error = "You do not have permission to access this endpoint" }, statusCode: 403);

    private static IResult Error(int status, string message) => Results.Json(new { message }, statusCode: status);

    private async Task AnswerAsync(HttpContext context)
    {
        string? body = null;
        if (context.Request.Method == "POST")
        {
            using var reader = new StreamReader(context.Request.Body);
            body = await reader.ReadToEndAsync(context.RequestAborted);
        }

        var headers = context.Request.Headers;
        Calls.Enqueue(new(
            context.Request.Method,
            context.Request.Path,
            context.Request.QueryString.Value ?? string.Empty,
            headers["X-Api-Key"],
            headers["X-Api-User"],
            headers.Cookie,
            body));
        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, context.RequestAborted);
        }

        context.Response.Headers.Date = _time.GetUtcNow().ToString("R", CultureInfo.InvariantCulture);

        // Seerr starts a session for every caller. A client that kept it would mix up people.
        context.Response.Headers.SetCookie = $"connect.sid={Guid.NewGuid():N}; Path=/; HttpOnly";
        IResult answer;
        lock (_lock)
        {
            answer = Trouble?.Invoke(context) ?? Route(context, body);
        }

        await answer.ExecuteAsync(context);
    }

    private IResult Route(HttpContext context, string? body)
    {
        var path = context.Request.Path.Value!.Trim('/').Split('/');
        if (path is ["imageproxy", "tmdb", "t", "p", var size, var file])
        {
            return !CacheImages ? Results.Text("Image caching is disabled.", statusCode: 404)
                : file == "missing.jpg" ? Results.StatusCode(500)
                : Results.Bytes(System.Text.Encoding.ASCII.GetBytes($"{size}/{file}"), "image/jpg");
        }

        if (path is not ["api", "v1", ..])
        {
            return Results.Content("<!DOCTYPE html><html><body>Seerr</body></html>", "text/html");
        }

        var route = path[2..];
        var query = context.Request.Query;
        switch (route)
        {
            case ["status"]:
                return Results.Json(new { version = Version.ToString(), commitTag = "fake", updateAvailable = false });
            case ["settings", "public"]:
                return Results.Json(new
                {
                    initialized = Initialized,
                    cacheImages = CacheImages,
                    partialRequestsEnabled = PartialRequestsEnabled,
                    enableSpecialEpisodes = EnableSpecialEpisodes,
                    discoverRegion = string.Empty,
                    streamingRegion = StreamingRegion,
                    mediaServerType = MediaServerType,
                    locale = "en",
                });
        }

        // Without a valid key nobody is signed in; with one it is user 1 or the one named.
        FakeUser? user = null;
        if (context.Request.Headers["X-Api-Key"] == Key)
        {
            var named = context.Request.Headers["X-Api-User"].ToString();
            var id = named.Length == 0 ? 1 : int.Parse(named, CultureInfo.InvariantCulture);
            user = Users.FirstOrDefault(u => u.Id == id);
        }

        if (user is null)
        {
            return Refused();
        }

        string[] allowed = route switch
        {
            ["user"] => ["take", "skip", "sort", "q", "includeIds"],
            ["user", _, "requests"] => ["take", "skip"],
            ["search"] => ["query", "page", "language"],
            ["movie" or "tv", _] => ["language"],
            ["discover", "trending"] => Version >= new Version(3, 2) ? ["page", "language", "mediaType", "timeWindow"] : ["page", "language"],
            ["discover", "movies" or "tv", "upcoming"] => ["page", "language"],
            ["discover", "movies" or "tv"] => ["page", "language", "sortBy", "watchRegion", "watchProviders", "genre"],
            ["watchproviders", _] => ["watchRegion"],
            _ => [],
        };
        foreach (var name in query.Keys.Where(k => !allowed.Contains(k)))
        {
            return Error(400, $"Unknown query parameter '{name}'");
        }

        var page = query.TryGetValue("page", out var p) ? int.Parse(p!, CultureInfo.InvariantCulture) : 1;
        return route switch
        {
            ["auth", "me"] => Results.Json(User(user)),
            ["user"] => Results.Json(Paged(Users, query, User)),
            ["user", "jellyfin", var id] when Version >= new Version(3, 3) => Lookup(id),
            ["user", var id, "quota"] => Results.Json(Quota(Users.First(u => u.Id == int.Parse(id, CultureInfo.InvariantCulture)))),
            ["user", var id, "requests"] => RequestsOf(int.Parse(id, CultureInfo.InvariantCulture), user, query),
            ["request"] when context.Request.Method == "POST" => NewRequest(user, JsonDocument.Parse(body!).RootElement),
            ["search"] => Results.Json(List(page, _ => true)),
            ["movie", var id] => Detail(id, true),
            ["tv", var id] => Detail(id, false),
            ["discover", "trending"] => Results.Json(List(page, t => query["mediaType"].ToString() switch
            {
                "movie" => t?.IsMovie == true,
                "tv" => t?.IsMovie == false,
                _ => true,
            })),
            ["discover", "movies", ..] => Results.Json(List(page, t => t?.IsMovie == true)),
            ["discover", "tv", ..] => Results.Json(List(page, t => t?.IsMovie == false)),
            ["watchproviders", _] => Results.Json(new object[]
            {
                new { displayPriority = 9, logoPath = "/second.jpg", id = 9, name = "Second" },
                new { displayPriority = 1, logoPath = "/first.jpg", id = 8, name = "First" },
            }),
            _ => Error(404, "not found"),
        };
    }

    private static object Paged<T>(IReadOnlyCollection<T> all, IQueryCollection query, Func<T, object> show)
    {
        var take = query.TryGetValue("take", out var t) ? int.Parse(t!, CultureInfo.InvariantCulture) : 10;
        var skip = query.TryGetValue("skip", out var s) ? int.Parse(s!, CultureInfo.InvariantCulture) : 0;
        return new
        {
            pageInfo = new { pages = (all.Count + take - 1) / take, pageSize = take, results = all.Count, page = (skip / take) + 1 },
            results = all.Skip(skip).Take(take).Select(show).ToList(),
        };
    }

    private static object User(FakeUser user) => new
    {
        id = user.Id,
        email = user.Email,
        displayName = user.Email,
        permissions = user.Permissions,
        jellyfinUserId = user.JellyfinUserId?.ToString("N"),
        userType = 3,
    };

    private IResult Lookup(string id)
    {
        var user = Users.FirstOrDefault(u => u.JellyfinUserId is { } j && j == Guid.Parse(id));
        return user is null ? Error(404, "User not found.") : Results.Json(User(user));
    }

    private object Quota(FakeUser user)
    {
        object One(int? limit, int used) => limit is null
            ? new { days = user.QuotaDays, used, restricted = false }
            : new { days = user.QuotaDays, limit, used, remaining = Math.Max(0, limit.Value - used), restricted = used >= limit };
        return new { movie = One(user.MovieQuotaLimit, Used(user, true)), tv = One(user.SeriesQuotaLimit, Used(user, false)) };
    }

    private int Used(FakeUser user, bool movies)
        => Requests.Where(r => r.By == user && r.Status != 3 && r.Media.Title.IsMovie == movies).Sum(r => movies ? 1 : r.Seasons.Count);

    private IResult RequestsOf(int id, FakeUser caller, IQueryCollection query)
        => id != caller.Id && (caller.Permissions & (2 | 16)) == 0
            ? Error(403, "You do not have permission to view this user's requests.")
            : Results.Json(Paged(
                Requests.Where(r => r.By.Id == id).OrderByDescending(r => r.Id).ToList(),
                query,
                r => Request(r, withMedia: true)));

    private IResult NewRequest(FakeUser user, JsonElement body)
    {
        var isMovie = body.GetProperty("mediaType").GetString() == "movie";
        var title = Titles.FirstOrDefault(t => t.IsMovie == isMovie && t.Id == body.GetProperty("mediaId").GetInt32());
        if (title is null)
        {
            return Error(500, "Unable to retrieve title.");
        }

        if ((user.Permissions & (2 | 32 | (isMovie ? 262144 : 524288))) == 0)
        {
            return Error(403, $"You do not have permission to make {(isMovie ? "movie" : "series")} requests.");
        }

        var media = MediaOf(title);
        if (media.Status == 6)
        {
            return Error(403, "This media is blocklisted.");
        }

        var limit = isMovie ? user.MovieQuotaLimit : user.SeriesQuotaLimit;
        var status = (user.Permissions & (2 | 16 | 128)) != 0 ? 2 : 1;
        var open = Requests.Where(r => r.Media == media && !r.Is4k && r.Status is not (3 or 5)).ToList();
        if (isMovie)
        {
            return limit <= Used(user, true) ? Error(403, "Movie Quota exceeded.")
                : open.Count > 0 ? Error(409, "Request for this media already exists.")
                : Results.Json(Request(AddRequest(user, title, status), withMedia: true), statusCode: 201);
        }

        var wanted = body.GetProperty("seasons").EnumerateArray().Select(s => s.GetInt32())
            .Where(n => !open.Any(r => r.Seasons.Any(s => s.Number == n)))
            .Where(n => media.Seasons.FirstOrDefault(s => s.Number == n)?.Status is null or 1 or 7)
            .ToArray();
        return wanted.Length == 0 ? Results.Json(new { message = "No seasons available to request" }, statusCode: 202)
            : limit is not null && wanted.Length > limit - Used(user, false) ? Error(403, "Series Quota exceeded.")
            : Results.Json(Request(AddRequest(user, title, status, false, wanted), withMedia: true), statusCode: 201);
    }

    private object List(int page, Func<FakeTitle?, bool> keep) => new
    {
        page,
        totalPages = Pages.Count,
        totalResults = Pages.Sum(q => q.Value.Count),
        results = Pages.GetValueOrDefault(page, []).Where(keep).Select(t => t is null
            ? new { id = 287, mediaType = "person", name = "Somebody", profilePath = "/face.jpg" }
            : ListTitle(t)).ToList(),
    };

    private object ListTitle(FakeTitle title)
    {
        var media = Media.FirstOrDefault(m => m.Title == title);
        return title.IsMovie
            ? new
            {
                id = title.Id,
                mediaType = "movie",
                title = title.Title,
                releaseDate = title.Date ?? string.Empty,
                overview = title.Overview,
                posterPath = title.Poster,
                backdropPath = title.Backdrop,
                mediaInfo = media is null ? null : MediaInfo(media, false),
            }
            : new
            {
                id = title.Id,
                mediaType = "tv",
                name = title.Title,
                firstAirDate = title.Date,
                overview = title.Overview,
                posterPath = title.Poster,
                backdropPath = title.Backdrop,
                mediaInfo = media is null ? null : MediaInfo(media, false),
            };
    }

    private IResult Detail(string id, bool isMovie)
    {
        var title = Titles.FirstOrDefault(t => t.IsMovie == isMovie && t.Id == int.Parse(id, CultureInfo.InvariantCulture));
        if (title is null)
        {
            return Error(500, $"Unable to retrieve {(isMovie ? "movie" : "series")}.");
        }

        var media = Media.FirstOrDefault(m => m.Title == title);
        var mediaInfo = media is null ? null : MediaInfo(media, true);
        return isMovie
            ? Results.Json(new
            {
                id = title.Id,
                title = title.Title,
                releaseDate = title.Date ?? string.Empty,
                runtime = 136,
                genres = new[] { new { id = 28, name = "Action" } },
                overview = title.Overview,
                posterPath = title.Poster,
                backdropPath = title.Backdrop,
                voteAverage = title.VoteAverage,
                voteCount = title.VoteCount,
                releases = new
                {
                    results = title.Releases.GroupBy(r => r.Country).Select(c => new
                    {
                        iso_3166_1 = c.Key,
                        release_dates = c.Select(r => new { type = r.Type, release_date = r.Date + "T00:00:00.000Z", certification = string.Empty }),
                    }),
                },
                externalIds = new { imdbId = "tt0000000" },
                mediaInfo,
            })
            : Results.Json(new
            {
                id = title.Id,
                name = title.Title,
                firstAirDate = title.Date,
                episodeRunTime = new[] { 45 },
                genres = new[] { new { id = 18, name = "Drama" } },
                overview = title.Overview,
                posterPath = title.Poster,
                backdropPath = title.Backdrop,
                voteAverage = title.VoteAverage,
                voteCount = title.VoteCount,
                seasons = title.Seasons.Select(s => new
                {
                    id = s.Number,
                    seasonNumber = s.Number,
                    name = s.Name ?? $"Season {s.Number}",
                    airDate = s.AirDate,
                    episodeCount = s.Episodes,
                }),
                lastEpisodeToAir = title.LastAired is { } last
                    ? new { seasonNumber = last.Season, episodeNumber = last.Episode, airDate = "2026-01-01" }
                    : null,
                externalIds = new { tvdbId = title.TvdbId },
                mediaInfo,
            });
    }

    private object MediaInfo(FakeMedia media, bool withRelations)
    {
        object Download(FakeDownload d) => new
        {
            mediaType = media.Title.IsMovie ? "movie" : "tv",
            externalId = 1,
            size = d.Size,
            sizeLeft = d.SizeLeft,
            status = d.Status,
            timeLeft = d.TimeLeft,
            estimatedCompletionTime = (string?)null,
            title = "Release.Name",
            downloadId = d.DownloadId,
            episode = d.Season is null ? null : new { seasonNumber = d.Season, episodeNumber = d.Episode },
        };
        var info = new Dictionary<string, object?>
        {
            ["id"] = 1,
            ["mediaType"] = media.Title.IsMovie ? "movie" : "tv",
            ["tmdbId"] = media.Title.Id,
            ["tvdbId"] = media.Title.TvdbId,
            ["status"] = media.Status,
            ["status4k"] = media.Status4k,
            ["mediaAddedAt"] = media.AddedAt,
            ["lastSeasonChange"] = media.LastSeasonChange,
            ["downloadStatus"] = media.Downloads.Select(Download).ToList(),
            ["downloadStatus4k"] = media.Downloads4k.Select(Download).ToList(),
        };
        if (withRelations)
        {
            info["seasons"] = media.Seasons.Select(s => new
            {
                seasonNumber = s.Number,
                status = s.Status,
                status4k = s.Status4k,
                updatedAt = s.UpdatedAt,
            }).ToList();
            info["requests"] = Requests.Where(r => r.Media == media).Select(r => Request(r, withMedia: false)).ToList();
        }

        return info;
    }

    private object Request(FakeRequest request, bool withMedia)
    {
        var show = new Dictionary<string, object?>
        {
            ["id"] = request.Id,
            ["status"] = request.Status,
            ["type"] = request.Media.Title.IsMovie ? "movie" : "tv",
            ["is4k"] = request.Is4k,
            ["createdAt"] = request.CreatedAt,
            ["updatedAt"] = request.UpdatedAt,
            ["requestedBy"] = User(request.By),
            ["modifiedBy"] = null,
            ["seasons"] = request.Seasons.Select(s => new { id = s.Number, seasonNumber = s.Number, status = s.Status, updatedAt = s.UpdatedAt }).ToList(),
        };
        if (withMedia)
        {
            show["media"] = MediaInfo(request.Media, false);
        }

        return show;
    }
}
