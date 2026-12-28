using System.Collections.Concurrent;
using FoyarrCompanion.Contract;
using FoyarrCompanion.Library;
using FoyarrCompanion.Seerr;
using Microsoft.Extensions.Logging;

namespace FoyarrCompanion.Core;

public sealed record NewRequestInput(TitleKey Title, bool WholeSeries, IReadOnlyList<int> Seasons);

/// <summary>A person's requests: the list, new ones, and what has arrived.</summary>
public sealed class Requests(
    SeerrClient seerr, SeerrStore store, People people, Titles titles, ILibrary library, TimeProvider time, ILogger<Requests> logger)
{
    /// <summary>Seasons that Seerr finds in one scan get the same time, give or take the time to save them.</summary>
    private static readonly TimeSpan SameScan = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan OldestSince = TimeSpan.FromDays(90);

    /// <summary>So that nothing falls between two spans: Seerr's clock only tells whole seconds.</summary>
    private static readonly TimeSpan Overlap = TimeSpan.FromSeconds(10);

    /// <summary>How long the names of titles may take before the answer goes out without them.</summary>
    private static readonly TimeSpan TitlesTimeout = TimeSpan.FromSeconds(9);

    private readonly ConcurrentDictionary<int, SemaphoreSlim> _oneAtATime = new();

    public async Task<ListAnswer<RequestAnswer>> ListAsync(
        bool onlyOpen,
        int page,
        int limit,
        string? language,
        string? region,
        Guid jellyfinUserId,
        SeerrUser person,
        CancellationToken cancellationToken)
    {
        var all = (await store.GetRequestsAsync(person.Id, cancellationToken).ConfigureAwait(false)).Value.Value.Where(IsUsable).ToList();
        if (onlyOpen)
        {
            all = all.Where(r => !IsSurelyClosed(r)).ToList();
        }

        var chosen = all.Skip((page - 1) * limit).Take(limit).ToList();
        var items = await DescribeAsync(chosen, language, region, jellyfinUserId, person, cancellationToken).ConfigureAwait(false);
        return new(
            onlyOpen ? items.Where(i => i.State is not (ProgressState.Available or ProgressState.Declined or ProgressState.Removed)).ToList() : items,
            all.Count > page * limit ? page + 1 : null);
    }

    public async Task<RequestAnswer> CreateAsync(
        NewRequestInput wish, string? language, string? region, Guid jellyfinUserId, SeerrUser person, CancellationToken cancellationToken)
    {
        // Two quick presses of the same button are one request.
        var turn = _oneAtATime.GetOrAdd(person.Id, _ => new SemaphoreSlim(1));
        await turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await CreateInTurnAsync(wish, language, region, jellyfinUserId, person, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            turn.Release();
        }
    }

    public async Task<ArrivalsAnswer> GetArrivalsAsync(
        DateTimeOffset? since, string? language, Guid jellyfinUserId, SeerrUser person, CancellationToken cancellationToken)
    {
        var loaded = await store.GetRequestsAsync(person.Id, cancellationToken).ConfigureAwait(false);
        var asOf = (loaded.Value.SeerrTime ?? loaded.LoadedAt) - Overlap;
        if (since is null)
        {
            return new(asOf, []);
        }

        var from = since.Value < asOf - OldestSince ? asOf - OldestSince : since.Value;
        var spoken = store.LanguageOr(language);
        var requests = loaded.Value.Value.Where(r => IsUsable(r) && r.Status != RequestStatus.Declined).ToList();
        var arrivals = (await Task.WhenAll(requests.Select(r => ArrivalsOfAsync(r, spoken, cancellationToken))).ConfigureAwait(false))
            .SelectMany(a => a)
            .Where(a => a.At >= from)
            .OrderBy(a => a.At)
            .ThenBy(a => a.Request.Id)
            .ToList();
        if (arrivals.Count == 0)
        {
            return new(asOf, []);
        }

        var details = await LoadTitlesAsync(arrivals.Select(a => (Key(a.Request), false)), spoken, cancellationToken).ConfigureAwait(false);
        var settings = await store.GetSeerrSettingsAsync(cancellationToken).ConfigureAwait(false);
        var visible = library.Find(arrivals.Select(a => LibraryKey(a.Request, details)).ToList(), jellyfinUserId);
        return new(asOf, arrivals.Select(a =>
        {
            var key = Key(a.Request);
            var title = details.GetValueOrDefault(key);
            return new ArrivalAnswer(
                a.Key,
                a.Request.Id,
                key.Type,
                key.TmdbId,
                Titles.NullIfEmpty(title?.DisplayTitle),
                title?.Date?.Year,
                Images.PathOf("poster", title?.PosterPath, settings),
                Images.PathOf("backdrop", title?.BackdropPath, settings),
                Titles.Visible(visible, key),
                a.Seasons,
                a.Complete,
                a.At);
        }).ToList());
    }

    private static bool IsUsable(SeerrRequest request) => request is { TitleType: not null, Media.TmdbId: not null };

    private static TitleKey Key(SeerrRequest request) => new(request.TitleType!.Value, request.Media!.TmdbId!.Value);

    private static LibraryTitle LibraryKey(SeerrRequest request, IReadOnlyDictionary<TitleKey, SeerrTitle> details)
        => new(Key(request), request.Media!.TvdbId ?? details.GetValueOrDefault(Key(request))?.TvdbId);

    /// <summary>What can be told from the list alone, so that finished requests cost no further calls.</summary>
    private static bool IsSurelyClosed(SeerrRequest request)
    {
        var status = request.Media!.For(request.Is4k);
        return status == MediaStatus.Available
            || (request.Status is RequestStatus.Completed && status is MediaStatus.Deleted or MediaStatus.PartlyAvailable)
            || (request.Status == RequestStatus.Declined && status is MediaStatus.None or MediaStatus.Unknown or MediaStatus.Deleted);
    }

    /// <summary>For everything else an older copy of the title does: only its name, pictures and dates are used.</summary>
    private static bool NeedsSeasonsNow(SeerrRequest request)
        => request.TitleType == TitleType.Series && !IsSurelyClosed(request);

    private static string Name(RequestStatus status) => status switch
    {
        RequestStatus.Pending => "pending",
        RequestStatus.Approved => "approved",
        RequestStatus.Declined => "declined",
        RequestStatus.Failed => "failed",
        RequestStatus.Completed => "completed",
        _ => "unknown",
    };

    private static string Name(MediaStatus status) => status switch
    {
        MediaStatus.Pending => "pending",
        MediaStatus.Processing => "processing",
        MediaStatus.PartlyAvailable => "partly_available",
        MediaStatus.Available => "available",
        MediaStatus.Blocked => "blocked",
        MediaStatus.Deleted => "deleted",
        _ => "unknown",
    };

    /// <summary>
    /// The title a request is about, with Seerr's state per season. The list of requests is as fresh and says
    /// more about downloads; only the seasons are missing there.
    /// </summary>
    private static SeerrMedia MediaOf(SeerrRequest request, SeerrTitle? loadedNow)
        => request.Media! with { Seasons = loadedNow?.MediaInfo?.Seasons };

    private static DateTimeOffset? ArrivedAt(SeerrRequest request, SeerrMedia media, ProgressState state)
    {
        if (state is not (ProgressState.Available or ProgressState.PartlyAvailable))
        {
            return null;
        }

        if (request.TitleType == TitleType.Movie)
        {
            return MovieArrivedAt(request);
        }

        return SeasonsArrived(request, media).Select(s => (DateTimeOffset?)s.At).Max();
    }

    /// <summary>Seerr closes the request in the moment it finds the film.</summary>
    private static DateTimeOffset? MovieArrivedAt(SeerrRequest request)
        => request.Media!.For(request.Is4k) != MediaStatus.Available ? null
            : request.Status == RequestStatus.Completed ? request.UpdatedAt ?? request.Media.MediaAddedAt
            : request.Media.MediaAddedAt;

    private static IEnumerable<(int Number, bool Complete, DateTimeOffset At)> SeasonsArrived(SeerrRequest request, SeerrMedia media)
    {
        foreach (var season in request.Seasons ?? [])
        {
            var known = media.Seasons?.FirstOrDefault(s => s.SeasonNumber == season.SeasonNumber);
            var status = known?.For(request.Is4k) ?? MediaStatus.None;
            if (season.Status == RequestStatus.Completed && status is MediaStatus.None or MediaStatus.Available && season.UpdatedAt is { } closed)
            {
                yield return (season.SeasonNumber, true, closed);
            }
            else if (status is MediaStatus.Available or MediaStatus.PartlyAvailable && known!.UpdatedAt is { } changed)
            {
                yield return (season.SeasonNumber, status == MediaStatus.Available, changed);
            }
        }
    }

    private async Task<IReadOnlyList<Arrival>> ArrivalsOfAsync(SeerrRequest request, string language, CancellationToken cancellationToken)
    {
        var status = request.Media!.For(request.Is4k);
        if (request.TitleType == TitleType.Movie)
        {
            return MovieArrivedAt(request) is { } at ? [new(FormattableString.Invariant($"{request.Id}"), request, null, true, at)] : [];
        }

        if (status == MediaStatus.Deleted)
        {
            return [];
        }

        // Seerr's state per season costs a call of its own. Only "partly" needs it.
        var isPartly = status == MediaStatus.PartlyAvailable
            && (request.Seasons ?? []).Any(s => s.Status != RequestStatus.Completed);
        var title = isPartly
            ? await TryAsync(() => store.GetTitleNowAsync(Key(request), language, cancellationToken), cancellationToken).ConfigureAwait(false)
            : null;

        var arrivals = new List<Arrival>();
        foreach (var kind in SeasonsArrived(request, MediaOf(request, title)).GroupBy(s => s.Complete))
        {
            var together = new List<(int Number, DateTimeOffset At)>();
            void Close()
            {
                var numbers = together.Select(s => s.Number).Order().ToList();
                var key = FormattableString.Invariant($"{request.Id}-{string.Join('-', numbers)}{(kind.Key ? string.Empty : "-first")}");
                arrivals.Add(new(key, request, numbers, kind.Key, together[^1].At));
                together.Clear();
            }

            foreach (var season in kind.OrderBy(s => s.At).ThenBy(s => s.Number))
            {
                if (together.Count > 0 && season.At - together[^1].At > SameScan)
                {
                    Close();
                }

                together.Add((season.Number, season.At));
            }

            Close();
        }

        return arrivals;
    }

    private async Task<IReadOnlyList<RequestAnswer>> DescribeAsync(
        IReadOnlyList<SeerrRequest> requests,
        string? language,
        string? region,
        Guid jellyfinUserId,
        SeerrUser person,
        CancellationToken cancellationToken)
    {
        if (requests.Count == 0)
        {
            return [];
        }

        var settings = await store.GetSeerrSettingsAsync(cancellationToken).ConfigureAwait(false);
        var usedRegion = await store.RegionOrAsync(region, cancellationToken).ConfigureAwait(false);
        var details = await LoadTitlesAsync(
            requests.Select(r => (Key(r), NeedsSeasonsNow(r))),
            store.LanguageOr(language),
            cancellationToken).ConfigureAwait(false);
        var keys = requests.Select(r => LibraryKey(r, details)).Distinct().ToList();
        var everywhere = library.Find(keys, null);
        var visible = library.Find(keys.Where(k => everywhere.ContainsKey(k.Key)).ToList(), jellyfinUserId);
        return requests.Select(request =>
        {
            var key = Key(request);
            var title = details.GetValueOrDefault(key);
            var media = MediaOf(request, NeedsSeasonsNow(request) ? title : null);
            var isHere = everywhere.ContainsKey(key);
            var input = new ProgressInput
            {
                Title = title,
                Media = media,
                Requests = [request],
                AllRequests = title?.MediaInfo?.Requests is { } others ? [request, .. others.Where(r => r.Id != request.Id)] : null,
                Is4k = request.Is4k,
                InLibrary = isHere,
                EpisodesHere = isHere && key.Type == TitleType.Series && !request.Is4k
                    ? library.CountEpisodes(LibraryKey(request, details))
                    : null,
                OnlySeasons = (request.Seasons ?? []).Select(s => s.SeasonNumber).ToList(),
                Me = person.Id,
                Region = usedRegion,
                Today = store.Today,
            };
            var progress = key.Type == TitleType.Movie ? Progress.OfMovie(input) : Progress.OfSeries(input);
            return new RequestAnswer
            {
                Id = request.Id,
                Type = key.Type,
                TmdbId = key.TmdbId,
                Title = Titles.NullIfEmpty(title?.DisplayTitle),
                Year = title?.Date?.Year,
                Poster = Images.PathOf("poster", title?.PosterPath, settings),
                Backdrop = Images.PathOf("backdrop", title?.BackdropPath, settings),
                JellyfinItemId = Titles.Visible(visible, key),
                Is4k = request.Is4k,
                RequestedAt = request.CreatedAt,
                AvailableAt = ArrivedAt(request, media, progress.State),
                State = progress.State,
                RequestStatus = Name(request.Status),
                MediaStatus = Name(media.For(request.Is4k)),
                Download = progress.Download,
                Release = progress.Release,
                Seasons = progress.Seasons,
            };
        }).ToList();
    }

    private async Task<RequestAnswer> CreateInTurnAsync(
        NewRequestInput wish, string? language, string? region, Guid jellyfinUserId, SeerrUser person, CancellationToken cancellationToken)
    {
        var key = wish.Title;
        if (!People.CanRequest(person, key.Type))
        {
            throw ApiException.NotAllowed(key.Type);
        }

        var settings = await store.GetSeerrSettingsAsync(cancellationToken).ConfigureAwait(false);
        if (key.Type == TitleType.Series && !wish.WholeSeries && settings.PartialRequestsEnabled == false)
        {
            throw ApiException.Invalid("seasons", "Only whole series can be requested in this Seerr.");
        }

        // Seerr would accept a film that is on the server but was never requested, so the plugin looks itself.
        var spoken = store.LanguageOr(language);
        var title = await store.GetTitleAsync(key, spoken, TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
        var isHere = library.Find([new(key, title.TvdbId)], null).Count > 0;
        var usedRegion = await store.RegionOrAsync(region, cancellationToken).ConfigureAwait(false);
        var progress = titles.Calculate(key, title, settings, person, isHere, usedRegion);
        var seasons = Choose(wish, progress);

        SeerrRequest? created;
        try
        {
            created = await seerr.CreateRequestAsync(person.Id, key.Type, key.TmdbId, seasons, cancellationToken).ConfigureAwait(false);
        }
        catch (SeerrException e) when (e.Failure == SeerrFailure.Duplicate)
        {
            throw ApiException.AlreadyRequested();
        }
        catch (SeerrException e) when (e.Failure == SeerrFailure.Forbidden)
        {
            throw await WhyAsync(e.SeerrMessage ?? string.Empty, key.Type, person, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            store.ForgetAfterRequest(person.Id, key, spoken);
        }

        if (created is null)
        {
            throw ApiException.AlreadyRequested();
        }

        // Seerr's answer to a new request leaves out some of what the list has.
        var full = created with
        {
            Type = SeerrTypes.Name(key.Type),
            Media = (created.Media ?? new SeerrMedia()) with { TmdbId = key.TmdbId, TvdbId = created.Media?.TvdbId ?? title.TvdbId },
            RequestedBy = new SeerrRequester { Id = person.Id },
            CreatedAt = created.CreatedAt ?? time.GetUtcNow(),
        };
        return (await DescribeAsync([full], language, region, jellyfinUserId, person, cancellationToken).ConfigureAwait(false))[0];
    }

    /// <summary>The seasons to ask for, <c>null</c> for a film, or the reason why there is nothing to ask for.</summary>
    private static IReadOnlyList<int>? Choose(NewRequestInput wish, TitleProgress progress)
    {
        if (progress.State == ProgressState.Blocked)
        {
            throw ApiException.Blocked();
        }

        if (wish.Title.Type == TitleType.Movie)
        {
            return progress.State == ProgressState.Available ? throw ApiException.AlreadyAvailable()
                : progress.Requestable ? null
                : throw ApiException.AlreadyRequested();
        }

        var known = progress.Seasons ?? [];
        var chosen = known.Where(s => wish.WholeSeries ? s.Number != 0 : wish.Seasons.Contains(s.Number)).ToList();
        if (!wish.WholeSeries && wish.Seasons.Except(chosen.Select(s => s.Number)).Any())
        {
            throw ApiException.Invalid("seasons", "The series has no such season, or Seerr does not take requests for it.");
        }

        var open = chosen.Where(s => s.Requestable).Select(s => s.Number).ToList();
        return open.Count > 0 ? open
            : chosen.Count > 0 && chosen.All(s => s.State == ProgressState.Available) ? throw ApiException.AlreadyAvailable()
            : throw ApiException.AlreadyRequested();
    }

    /// <summary>Seerr tells its refusals apart only by their English text.</summary>
    private async Task<ApiException> WhyAsync(string message, TitleType type, SeerrUser person, CancellationToken cancellationToken)
    {
        if (message.Contains("quota", StringComparison.OrdinalIgnoreCase))
        {
            return ApiException.QuotaExceeded(await TryAsync(
                () => people.GetQuotaAsync(person.Id, type, cancellationToken), cancellationToken).ConfigureAwait(false));
        }

        return message.Contains("blocklist", StringComparison.OrdinalIgnoreCase) || message.Contains("blacklist", StringComparison.OrdinalIgnoreCase)
            ? ApiException.Blocked()
            : ApiException.NotAllowed(type);
    }

    /// <summary>Loads titles side by side. One that fails or takes too long is simply missing.</summary>
    private async Task<IReadOnlyDictionary<TitleKey, SeerrTitle>> LoadTitlesAsync(
        IEnumerable<(TitleKey Key, bool Now)> wanted, string language, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TitlesTimeout);
        var loaded = await Task.WhenAll(wanted
            .GroupBy(w => w.Key)
            .Select(async w => (w.Key, Title: await TryAsync(
                () => w.Any(x => x.Now)
                    ? store.GetTitleNowAsync(w.Key, language, limit.Token)
                    : store.GetTitleTextAsync(w.Key, language, limit.Token),
                cancellationToken).ConfigureAwait(false)))).ConfigureAwait(false);
        return loaded.Where(t => t.Title is not null).ToDictionary(t => t.Key, t => t.Title!);
    }

    private async Task<T?> TryAsync<T>(Func<Task<T>> load, CancellationToken cancellationToken)
        where T : class?
    {
        try
        {
            return await load().ConfigureAwait(false);
        }
        catch (SeerrException e)
        {
            logger.LogDebug("Went on without it: {Reason}", e.Message);
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private sealed record Arrival(string Key, SeerrRequest Request, IReadOnlyList<int>? Seasons, bool Complete, DateTimeOffset At);
}
