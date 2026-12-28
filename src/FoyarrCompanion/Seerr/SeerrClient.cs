using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Authentication;
using System.Text.Json;
using System.Text.Json.Serialization;
using FoyarrCompanion.Contract;
using FoyarrCompanion.Core;

namespace FoyarrCompanion.Seerr;

public sealed record SeerrImage(byte[] Content, string ContentType);

/// <summary>An answer together with Seerr's own clock at that moment.</summary>
public sealed record SeerrTimed<T>(T Value, DateTimeOffset? SeerrTime);

/// <summary>
/// The only class that talks to Seerr. It knows Seerr's paths, headers, versions and refusals.
/// Calls "as" a person carry that person's Seerr number; without one they count for Seerr's first admin,
/// so everything that depends on the person or changes anything has to name them.
/// </summary>
public sealed class SeerrClient(
    IHttpClientFactory httpClientFactory,
    ISettingsSource settings,
    SeerrGate gate,
    SeerrHealth health,
    SeerrLimits limits)
{
    public const string HttpClientName = "FoyarrCompanion";

    private const int MaxImageBytes = 15 * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        AllowTrailingCommas = true,
    };

    /// <summary>Seerr before 3.2 refuses the newer parameters of its trends. Asked again after a change of settings.</summary>
    private volatile bool _oldTrends;

    /// <summary>Seerr before 3.3 cannot look up a Jellyfin user.</summary>
    private volatile bool _oldUserLookup;

    /// <summary>How every connection to Seerr is made.</summary>
    public static SocketsHttpHandler CreateHandler() => new()
    {
        // A redirect would carry the key to wherever it points.
        AllowAutoRedirect = false,

        // Seerr answers with a session cookie. Kept, it could mix up people.
        UseCookies = false,

        // Seerr is in the home network; a proxy would only get to see the key.
        UseProxy = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    };

    public void ForgetVersion()
    {
        _oldTrends = false;
        _oldUserLookup = false;
    }

    /// <summary>Needs no key.</summary>
    public async Task<SeerrStatus> GetStatusAsync(SeerrConnection? connection, CancellationToken cancellationToken)
        => (await GetAsync<SeerrStatus>("status", "status", null, cancellationToken, connection).ConfigureAwait(false)).Value;

    /// <summary>Needs no key.</summary>
    public async Task<SeerrPublicSettings> GetPublicSettingsAsync(SeerrConnection? connection, CancellationToken cancellationToken)
        => (await GetAsync<SeerrPublicSettings>("settings", "settings/public", null, cancellationToken, connection).ConfigureAwait(false)).Value;

    /// <summary>Fails with <see cref="SeerrFailure.KeyRejected"/> if Seerr does not accept the key.</summary>
    public Task CheckKeyAsync(SeerrConnection? connection, CancellationToken cancellationToken)
        => GetAsync<SeerrUser>("key check", "auth/me", null, cancellationToken, connection);

    public async Task<SeerrUser?> FindUserAsync(Guid jellyfinUserId, CancellationToken cancellationToken)
    {
        var id = jellyfinUserId.ToString("N", CultureInfo.InvariantCulture);
        if (!_oldUserLookup)
        {
            try
            {
                return (await GetAsync<SeerrUser>("user", $"user/jellyfin/{id}", null, cancellationToken).ConfigureAwait(false)).Value;
            }
            catch (SeerrException e) when (e.Status == 404 && IsUserNotFound(e.SeerrMessage))
            {
                return null;
            }
            catch (SeerrException e) when (e.Status is 400 or 404 or 405)
            {
                _oldUserLookup = true;
            }
        }

        const int PageSize = 100;
        for (var skip = 0; skip < 5000; skip += PageSize)
        {
            var page = (await GetAsync<SeerrUserPage>(
                "users",
                $"user?take={PageSize}&skip={skip}",
                null,
                cancellationToken).ConfigureAwait(false)).Value;
            var users = page.Results ?? [];
            var found = users.FirstOrDefault(u =>
                Guid.TryParse(u.JellyfinUserId, out var candidate) && candidate == jellyfinUserId);
            if (found is not null)
            {
                return found;
            }

            if (users.Count < PageSize)
            {
                break;
            }
        }

        return null;
    }

    public async Task<SeerrQuotas> GetQuotasAsync(int userId, CancellationToken cancellationToken)
        => (await GetAsync<SeerrQuotas>("quota", Invariant($"user/{userId}/quota"), userId, cancellationToken).ConfigureAwait(false)).Value;

    /// <summary>All requests of one person, newest first.</summary>
    public async Task<SeerrTimed<IReadOnlyList<SeerrRequest>>> GetRequestsAsync(int userId, CancellationToken cancellationToken)
    {
        const int PageSize = 100;
        const int MaxRequests = 2000;
        var all = new Dictionary<int, SeerrRequest>();
        DateTimeOffset? seerrTime = null;
        for (var skip = 0; skip < MaxRequests; skip += PageSize)
        {
            var (page, time) = await GetAsync<SeerrRequestPage>(
                "requests",
                Invariant($"user/{userId}/requests?take={PageSize}&skip={skip}"),
                userId,
                cancellationToken).ConfigureAwait(false);

            // The first page is the oldest look at the data.
            seerrTime ??= time;
            var requests = page.Results ?? [];
            foreach (var request in requests)
            {
                all.TryAdd(request.Id, request);
            }

            if (requests.Count < PageSize)
            {
                break;
            }
        }

        return new(WithTimes(all.Values.OrderByDescending(r => r.Id)), seerrTime);
    }

    /// <summary>
    /// Before 3.2 Seerr does not write down when a request changed: a finished one still has the time it was made.
    /// The next best is when the film was added or a season was last completed. The latter is about the whole
    /// series, so only the newest request for it gets that time; older ones would seem to arrive again.
    /// </summary>
    private static List<SeerrRequest> WithTimes(IEnumerable<SeerrRequest> newestFirst)
    {
        var seen = new HashSet<(TitleType?, int?, bool)>();
        var requests = new List<SeerrRequest>();
        foreach (var request in newestFirst)
        {
            var isNewest = seen.Add((request.TitleType, request.Media?.TmdbId, request.Is4k));
            var better = request.TitleType == TitleType.Movie ? request.Media?.MediaAddedAt
                : isNewest ? request.Media?.LastSeasonChange
                : null;
            DateTimeOffset? Time(RequestStatus status, DateTimeOffset? updated)
                => status == RequestStatus.Completed && better > updated && updated - request.CreatedAt < TimeSpan.FromSeconds(1)
                    ? better
                    : updated;

            requests.Add(request with
            {
                UpdatedAt = Time(request.Status, request.UpdatedAt),
                Seasons = request.Seasons?.Select(s => s with { UpdatedAt = Time(s.Status, s.UpdatedAt) }).ToList(),
            });
        }

        return requests;
    }

    public async Task<SeerrTitle> GetTitleAsync(TitleType type, int tmdbId, string language, CancellationToken cancellationToken)
    {
        var title = (await GetAsync<SeerrTitle>(
            "title",
            Invariant($"{SeerrTypes.Name(type)}/{tmdbId}?language={Uri.EscapeDataString(language)}"),
            null,
            cancellationToken).ConfigureAwait(false)).Value;
        return title;
    }

    public async Task<SeerrPage<SeerrListTitle>> SearchAsync(
        int userId, string query, int page, string language, CancellationToken cancellationToken)
        => (await GetAsync<SeerrPage<SeerrListTitle>>(
            "search",
            Invariant($"search?query={Uri.EscapeDataString(query)}&page={page}&language={Uri.EscapeDataString(language)}"),
            userId,
            cancellationToken).ConfigureAwait(false)).Value;

    /// <summary>Titles that are not out yet, most popular first.</summary>
    public async Task<SeerrPage<SeerrListTitle>> GetUpcomingAsync(
        int userId, TitleType type, int page, string language, CancellationToken cancellationToken)
        => (await GetAsync<SeerrPage<SeerrListTitle>>(
            "upcoming",
            Invariant($"discover/{(type == TitleType.Movie ? "movies" : "tv")}/upcoming?page={page}&language={Uri.EscapeDataString(language)}"),
            userId,
            cancellationToken).ConfigureAwait(false)).Value;

    /// <summary>
    /// This week's trends of one type or of both. Seerr before 3.2 only has the day's mixed trends; the second
    /// value says which it was.
    /// </summary>
    public async Task<(SeerrPage<SeerrListTitle> Page, TrendWindow Window)> GetTrendingAsync(
        int? userId, TitleType? type, int page, string? language, CancellationToken cancellationToken)
    {
        var path = Invariant($"discover/trending?page={page}");
        if (language is not null)
        {
            path += $"&language={Uri.EscapeDataString(language)}";
        }

        if (!_oldTrends)
        {
            try
            {
                var mediaType = type is null ? "all" : SeerrTypes.Name(type.Value);
                var week = await GetAsync<SeerrPage<SeerrListTitle>>(
                    "trends", $"{path}&mediaType={mediaType}&timeWindow=week", userId, cancellationToken).ConfigureAwait(false);
                return (week.Value, TrendWindow.Week);
            }
            catch (SeerrException e) when (e.Status == 400)
            {
                _oldTrends = true;
            }
        }

        var day = (await GetAsync<SeerrPage<SeerrListTitle>>("trends", path, userId, cancellationToken).ConfigureAwait(false)).Value;
        return (day with { Results = day.Results?.Where(t => type is null || t.TitleType == type).ToList() }, TrendWindow.Day);
    }

    /// <summary>
    /// What is popular on one streaming service. Seerr's parameter "language" would filter by original language
    /// here, so there is none.
    /// </summary>
    public async Task<SeerrPage<SeerrListTitle>> GetPopularOnServiceAsync(
        int userId, TitleType type, int serviceId, string region, int page, CancellationToken cancellationToken)
        => (await GetAsync<SeerrPage<SeerrListTitle>>(
            "service",
            Invariant($"discover/{(type == TitleType.Movie ? "movies" : "tv")}?page={page}&sortBy=popularity.desc&watchRegion={region}&watchProviders={serviceId}"),
            userId,
            cancellationToken).ConfigureAwait(false)).Value;

    public async Task<IReadOnlyList<SeerrProvider>> GetServicesAsync(TitleType type, string region, CancellationToken cancellationToken)
        => (await GetAsync<IReadOnlyList<SeerrProvider>>(
            "services",
            $"watchproviders/{(type == TitleType.Movie ? "movies" : "tv")}?watchRegion={region}",
            null,
            cancellationToken).ConfigureAwait(false)).Value;

    /// <summary>
    /// Asks Seerr to request a title for this person, in the normal version. <c>null</c>: nothing of the chosen
    /// seasons was left to ask for.
    /// </summary>
    public async Task<SeerrRequest?> CreateRequestAsync(
        int userId, TitleType type, int tmdbId, IReadOnlyList<int>? seasons, CancellationToken cancellationToken)
    {
        var body = new NewRequest(SeerrTypes.Name(type), tmdbId, seasons, Is4k: false);
        using var response = await SendAsync(
            "new request", HttpMethod.Post, "request", userId, body, null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Accepted)
        {
            return null;
        }

        return await ReadAsync<SeerrRequest>("new request", response, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A picture out of Seerr's image cache, <c>null</c> if Seerr has none. Size and file must have been checked.
    /// </summary>
    public async Task<SeerrImage?> GetImageAsync(string size, string file, CancellationToken cancellationToken)
    {
        const string Operation = "image";
        var connection = Connection(null, Operation);
        if (health.IsPaused)
        {
            throw Paused(Operation);
        }

        using var place = await gate.EnterForImageAsync(cancellationToken).ConfigureAwait(false);
        using var request = new HttpRequestMessage(
            HttpMethod.Get, new Uri(connection.Address, $"imageproxy/tmdb/t/p/{size}/{file}"));
        using var response = await SendAsync(Operation, request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw Failed(Operation, response.StatusCode, null);
        }

        var contentType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() switch
        {
            "image/jpeg" or "image/jpg" => "image/jpeg",
            "image/png" => "image/png",
            "image/webp" => "image/webp",
            _ => null,
        };
        if (contentType is null)
        {
            return null;
        }

        return new SeerrImage(await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false), contentType);
    }

    private static string Invariant(FormattableString text) => FormattableString.Invariant(text);

    private static bool IsUserNotFound(string? message)
        => message?.Contains("user not found", StringComparison.OrdinalIgnoreCase) == true;

    private static SeerrException Paused(string operation)
        => new(SeerrFailure.Unreachable, operation, "it was out of reach a moment ago");

    private static SeerrException Failed(string operation, HttpStatusCode status, string? message)
        => new(
            IsAway(status) ? SeerrFailure.Unreachable : SeerrFailure.Error,
            operation,
            $"answered with status {(int)status}",
            (int)status,
            message);

    /// <summary>A proxy in front of Seerr says with these that Seerr itself is away.</summary>
    private static bool IsAway(HttpStatusCode status)
        => status is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;

    private async Task<SeerrTimed<T>> GetAsync<T>(
        string operation, string path, int? asUser, CancellationToken cancellationToken, SeerrConnection? connection = null)
    {
        using var response = await SendAsync(
            operation, HttpMethod.Get, path, asUser, null, connection, cancellationToken).ConfigureAwait(false);
        var value = await ReadAsync<T>(operation, response, cancellationToken).ConfigureAwait(false);
        return new(value, response.Headers.Date);
    }

    private async Task<HttpResponseMessage> SendAsync(
        string operation,
        HttpMethod method,
        string path,
        int? asUser,
        object? body,
        SeerrConnection? tested,
        CancellationToken cancellationToken)
    {
        var connection = Connection(tested, operation);

        // "Test connection" always really asks.
        if (tested is null && health.IsPaused)
        {
            throw Paused(operation);
        }

        HttpResponseMessage response;
        using (await gate.EnterAsync(operation, cancellationToken).ConfigureAwait(false))
        {
            using var request = new HttpRequestMessage(method, new Uri(connection.Address, "api/v1/" + path));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (connection.ApiKey.Length > 0)
            {
                request.Headers.TryAddWithoutValidation("X-Api-Key", connection.ApiKey);
            }

            if (asUser is not null)
            {
                request.Headers.TryAddWithoutValidation("X-Api-User", asUser.Value.ToString(CultureInfo.InvariantCulture));
            }

            if (body is not null)
            {
                request.Content = JsonContent.Create(body, body.GetType(), options: Json);
            }

            response = await SendAsync(operation, request, cancellationToken, report: tested is null).ConfigureAwait(false);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            var message = await ReadMessageAsync(response, cancellationToken).ConfigureAwait(false);
            throw response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    => await RefusedAsync(operation, response.StatusCode, message, asUser, tested, cancellationToken).ConfigureAwait(false),
                HttpStatusCode.Conflict
                    => new SeerrException(SeerrFailure.Duplicate, operation, "exists already", 409, message),
                >= HttpStatusCode.Ambiguous and < HttpStatusCode.BadRequest
                    => new SeerrException(SeerrFailure.NotSeerr, operation, "answered with a redirect", (int)response.StatusCode),
                _ => Failed(operation, response.StatusCode, message),
            };
        }
    }

    /// <summary>
    /// Seerr answers 403 for a wrong key, for a person it does not have (any more) and for things the person may
    /// not do. Only the last one comes with a message of its own; the others are told apart by asking again.
    /// </summary>
    private async Task<SeerrException> RefusedAsync(
        string operation, HttpStatusCode status, string? message, int? asUser, SeerrConnection? tested, CancellationToken cancellationToken)
    {
        const string NoAccess = "permission to access this endpoint";
        if (asUser is not null)
        {
            if (message is not null && !message.Contains(NoAccess, StringComparison.OrdinalIgnoreCase))
            {
                return new SeerrException(SeerrFailure.Forbidden, operation, "refused for this person", (int)status, message);
            }

            try
            {
                await CheckKeyAsync(null, cancellationToken).ConfigureAwait(false);
                return new SeerrException(SeerrFailure.UserRejected, operation, "does not know this person any more", (int)status);
            }
            catch (SeerrException e)
            {
                return e;
            }
        }

        if (tested is null)
        {
            health.KeyRejected();
        }

        return new SeerrException(SeerrFailure.KeyRejected, operation, "does not accept the API key", (int)status);
    }

    private async Task<HttpResponseMessage> SendAsync(
        string operation, HttpRequestMessage request, CancellationToken cancellationToken, bool report = true)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limits.Timeout);
        try
        {
            using var client = httpClientFactory.CreateClient(HttpClientName);
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.MaxResponseContentBufferSize = MaxImageBytes;
            var response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
            if (report)
            {
                Report(response.StatusCode);
            }

            return response;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw NotReached(operation, "no answer in time", report);
        }
        catch (HttpRequestException e)
        {
            throw NotReached(operation, Reason(e), report);
        }
    }

    private void Report(HttpStatusCode status)
    {
        if (IsAway(status))
        {
            health.Unreachable($"status {(int)status}");
        }
        else if (status is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden))
        {
            health.Answered();
        }
    }

    private SeerrException NotReached(string operation, string reason, bool report)
    {
        if (report)
        {
            health.Unreachable(reason);
        }

        return new SeerrException(SeerrFailure.Unreachable, operation, reason);
    }

    /// <summary>In our own words: the exception's text would name the address.</summary>
    private static string Reason(HttpRequestException e) => e.HttpRequestError switch
    {
        HttpRequestError.NameResolutionError => "its name cannot be resolved",
        HttpRequestError.SecureConnectionError => "its certificate is not accepted",
        HttpRequestError.ConnectionError when e.InnerException is AuthenticationException => "its certificate is not accepted",
        HttpRequestError.ConnectionError => "no connection",
        HttpRequestError.ConfigurationLimitExceeded => "the answer is too large",
        _ => "the connection broke",
    };

    private SeerrConnection Connection(SeerrConnection? tested, string operation)
        => tested
            ?? settings.Current.Seerr
            ?? throw new SeerrException(SeerrFailure.NotConfigured, operation, "no address or key is saved");

    private static async Task<T> ReadAsync<T>(string operation, HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken).ConfigureAwait(false)
                ?? throw new SeerrException(SeerrFailure.NotSeerr, operation, "answered with nothing");
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            // Not the exception's own text: it can quote the answer.
            throw new SeerrException(SeerrFailure.NotSeerr, operation, "answered with something else than expected", (int)response.StatusCode);
        }
    }

    private static async Task<string?> ReadMessageAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync<SeerrErrorBody>(Json, cancellationToken).ConfigureAwait(false);
            return error?.Message ?? error?.Error;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    private sealed record NewRequest(string MediaType, int MediaId, IReadOnlyList<int>? Seasons, bool Is4k);

    private sealed record SeerrErrorBody(string? Message, string? Error);

    private sealed record SeerrUserPage(IReadOnlyList<SeerrUser>? Results);
}
