using System.Globalization;
using FoyarrCompanion.Contract;
using FoyarrCompanion.Seerr;

namespace FoyarrCompanion.Core;

/// <summary>What a film or series has come to; the shared fields of docs/API.md, "Progress".</summary>
public sealed record TitleProgress(
    ProgressState State,
    DownloadAnswer? Download,
    ReleaseAnswer? Release,
    IReadOnlyList<SeasonAnswer>? Seasons,
    bool Requestable);

/// <summary>Everything needed to work out the progress of one title or of one request.</summary>
public sealed record ProgressInput
{
    /// <summary>From TMDB through Seerr; <c>null</c> if Seerr could not load it just now.</summary>
    public SeerrTitle? Title { get; init; }

    public required SeerrMedia? Media { get; init; }

    /// <summary>The requests that count: all of a title, or only the one that is looked at.</summary>
    public required IReadOnlyList<SeerrRequest> Requests { get; init; }

    /// <summary>Everybody's requests, to tell whether another one is possible; without them <see cref="Requests"/>.</summary>
    public IReadOnlyList<SeerrRequest>? AllRequests { get; init; }

    public bool Is4k { get; init; }

    public bool InLibrary { get; init; }

    /// <summary>Episodes per season in Jellyfin; <c>null</c> if the series is not there.</summary>
    public IReadOnlyDictionary<int, int>? EpisodesHere { get; init; }

    /// <summary>The seasons to tell about; <c>null</c> is all of them.</summary>
    public IReadOnlyCollection<int>? OnlySeasons { get; init; }

    public bool WithSpecials { get; init; }

    /// <summary>The Seerr number of the person who asks.</summary>
    public required int Me { get; init; }

    public required string Region { get; init; }

    public required DateOnly Today { get; init; }
}

/// <summary>The rules of docs/API.md, "Progress". Nothing in here talks to anybody.</summary>
public static class Progress
{
    public static TitleProgress OfMovie(ProgressInput input)
    {
        var status = input.Media?.For(input.Is4k) ?? MediaStatus.None;
        var requests = input.Requests.Where(r => r.Is4k == input.Is4k).ToList();
        var download = Download(input.Media?.DownloadsFor(input.Is4k) ?? []);
        var (isOut, release) = MovieRelease(input.Title, input.Region, input.Today);

        // Jellyfin does not say which version it has, so its library says nothing about a 4K request.
        var isHere = status == MediaStatus.Available || (input.InLibrary && !input.Is4k);
        var state = Decide(status, requests.Select(r => r.Status).ToList(), isHere, false, download, isOut);
        return new TitleProgress(
            state,
            download,
            isHere ? null : release,
            null,
            IsRequestable(status, OpenRequests(input).Any(), state));
    }

    public static TitleProgress OfSeries(ProgressInput input)
    {
        var status = input.Media?.For(input.Is4k) ?? MediaStatus.None;
        var requests = input.Requests.Where(r => r.Is4k == input.Is4k).ToList();
        var downloads = input.Media?.DownloadsFor(input.Is4k) ?? [];

        var numbers = input.OnlySeasons
            ?? (input.Title?.Seasons ?? []).Select(s => s.SeasonNumber).Where(n => n != 0 || input.WithSpecials).ToList();
        var seasons = numbers.Distinct().Order().Select(number => Season(input, number, status, requests, downloads)).ToList();

        // Specials that are missing do not make a series incomplete, unless they are what was asked for.
        var counted = input.OnlySeasons is null && seasons.Any(s => s.Number != 0)
            ? seasons.Where(s => s.Number != 0).ToList()
            : seasons;
        var state = status == MediaStatus.Blocked ? ProgressState.Blocked
            : counted.Count == 0 ? Decide(status, requests.Select(r => r.Status).ToList(), status == MediaStatus.Available, false, null, true)
            : Whole(counted.Select(s => s.State).ToList());

        var chosen = input.OnlySeasons is null
            ? downloads
            : downloads.Where(d => d.Episode?.SeasonNumber is not { } n || input.OnlySeasons.Contains(n)).ToList();
        var release = state == ProgressState.NotReleased || counted.All(s => s.Release is not null)
            ? counted.Where(s => s.Release is not null).Select(s => s.Release).MinBy(r => r!.Date)
            : null;
        return new TitleProgress(state, Download(chosen), release, seasons, seasons.Any(s => s.Requestable));
    }

    /// <summary>The state of several seasons together.</summary>
    public static ProgressState Whole(IReadOnlyCollection<ProgressState> seasons)
        => seasons.All(s => s == ProgressState.Available)
            ? ProgressState.Available
            : seasons.Select(s => s == ProgressState.Available ? ProgressState.PartlyAvailable : s).Min();

    public static DownloadAnswer? Download(IReadOnlyCollection<SeerrDownload> items)
    {
        if (items.Count == 0)
        {
            return null;
        }

        // Every episode of a season pack is an item of its own, with the size of the whole pack.
        var downloads = items
            .Select((item, index) => (Item: item, Id: string.IsNullOrEmpty(item.DownloadId) ? $"#{index}" : item.DownloadId))
            .GroupBy(d => d.Id)
            .Select(pack => pack.First().Item)
            .Select(d => (
                Status: Status(d),
                Size: Math.Max(d.Size ?? 0, 0),
                Left: Math.Clamp(d.SizeLeft ?? 0, 0, Math.Max(d.Size ?? 0, 0)),
                Seconds: Seconds(d.TimeLeft)))
            .ToList();

        var statuses = downloads.Select(d => d.Status).ToHashSet();
        var status = new[] { DownloadState.Downloading, DownloadState.Problem, DownloadState.Queued, DownloadState.Paused }
            .Where(statuses.Contains)
            .Cast<DownloadState?>()
            .FirstOrDefault() ?? DownloadState.Finished;

        var size = downloads.Sum(d => d.Size);
        var percent = status == DownloadState.Finished ? 100
            : size > 0 ? (int)Math.Floor(100 * (size - downloads.Sum(d => d.Left)) / size)
            : 0;
        var unfinished = downloads.Where(d => d.Status != DownloadState.Finished).ToList();
        int? secondsLeft = unfinished.Count == 0 ? 0
            : unfinished.All(d => d.Seconds is not null) ? unfinished.Max(d => d.Seconds)
            : null;
        return new DownloadAnswer(status, percent, secondsLeft, downloads.Count);
    }

    /// <summary>Whether a film can be found somewhere already, and if not, when.</summary>
    public static (bool IsOut, ReleaseAnswer? Release) MovieRelease(SeerrTitle? movie, string region, DateOnly today)
    {
        if (movie is null)
        {
            return (true, null);
        }

        var dates = (movie.Releases?.Results ?? [])
            .Where(c => c.Country is not null)
            .SelectMany(c => (c.Dates ?? []).Select(d => (Country: c.Country!, Kind: Kind(d.Type), Day: SeerrTypes.Day(d.Date))))
            .Where(d => d is { Kind: not null, Day: not null })
            .Select(d => (d.Country, Kind: d.Kind!.Value, Day: d.Day!.Value))
            .ToList();
        if (dates.Any(d => d.Kind != ReleaseKind.Cinema && d.Day <= today))
        {
            return (true, null);
        }

        foreach (var kind in new[] { ReleaseKind.Digital, ReleaseKind.Physical, ReleaseKind.Cinema })
        {
            var ofKind = dates.Where(d => d.Kind == kind).OrderBy(d => d.Day).ToList();
            if (ofKind.Count == 0)
            {
                continue;
            }

            var own = ofKind.Where(d => string.Equals(d.Country, region, StringComparison.OrdinalIgnoreCase)).ToList();
            var date = own.Count > 0 ? own[0] : ofKind[0];
            return date.Day <= today
                ? (true, null)
                : (false, new ReleaseAnswer(date.Day, kind, date.Country));
        }

        // No list of releases at all: TMDB's main date is the cinema.
        return SeerrTypes.Day(movie.ReleaseDate) is not { } main ? (false, null)
            : main <= today ? (true, null)
            : (false, new ReleaseAnswer(main, ReleaseKind.Cinema, null));
    }

    /// <summary>How many episodes of a season have been broadcast, worked out from the last one of the series.</summary>
    public static int? Aired(SeerrTitle? series, SeerrTitleSeason? season, DateOnly today)
    {
        if (season is null || season.SeasonNumber == 0)
        {
            return null;
        }

        var total = season.EpisodeCount ?? 0;
        if (series?.LastEpisodeToAir is { SeasonNumber: { } lastSeason, EpisodeNumber: { } lastEpisode } && lastSeason > 0)
        {
            return season.SeasonNumber < lastSeason ? total
                : season.SeasonNumber > lastSeason ? 0
                : Math.Min(lastEpisode, total);
        }

        return season.Date > today ? 0 : null;
    }

    private static SeasonAnswer Season(
        ProgressInput input,
        int number,
        MediaStatus mediaStatus,
        IReadOnlyList<SeerrRequest> requests,
        IReadOnlyList<SeerrDownload> allDownloads)
    {
        var info = input.Title?.Seasons?.FirstOrDefault(s => s.SeasonNumber == number);
        var status = input.Media?.Seasons?.FirstOrDefault(s => s.SeasonNumber == number)?.For(input.Is4k) ?? MediaStatus.None;
        if (mediaStatus == MediaStatus.Blocked
            || (input.Media?.Seasons is null && mediaStatus is MediaStatus.Available or MediaStatus.Deleted))
        {
            // What is true for the whole series is true for the season.
            status = mediaStatus;
        }

        var asked = requests
            .SelectMany(r => (r.Seasons ?? []).Where(s => s.SeasonNumber == number).Select(s => (Request: r, Season: s)))
            .ToList();
        var downloads = allDownloads.Where(d => d.Episode?.SeasonNumber == number).ToList();
        var download = Download(downloads);

        var total = Math.Max(info?.EpisodeCount ?? 0, 0);
        var aired = Aired(input.Title, info, input.Today);
        var isOut = info is null || (info.Date is { } day ? day <= input.Today : aired > 0 || (number == 0 && total > 0));

        // Jellyfin does not say which version it has, so its library says nothing about a 4K request.
        int? here = input.EpisodesHere is null || input.Is4k ? null : input.EpisodesHere.GetValueOrDefault(number);
        var statuses = asked.Select(a => Effective(a.Request.Status, a.Season.Status)).ToList();
        var isHere = status == MediaStatus.Available

            // Lists of requests come without the seasons of the title; then the request itself is all there is.
            || (status == MediaStatus.None && statuses.Contains(RequestStatus.Completed))
            || (total > 0 && here >= total);
        var state = Decide(status, statuses, isHere, here > 0, download, isOut);
        return new SeasonAnswer(
            number,
            info?.Name,
            info?.Date,
            state,
            new EpisodesAnswer(
                total,
                aired,
                here is null ? null : Math.Min(here.Value, total),
                downloads.Select(d => d.Episode?.EpisodeNumber).Distinct().Count()),
            download,
            isOut || isHere || info?.Date is null ? null : new ReleaseAnswer(info.Date.Value, ReleaseKind.Tv, null),
            asked.Any(a => a.Request.RequestedBy?.Id == input.Me && a.Request.Status != RequestStatus.Declined),
            IsRequestable(
                status,
                OpenRequests(input).Any(r => (r.Seasons ?? []).Any(s => s.SeasonNumber == number)),
                state));
    }

    private static IEnumerable<SeerrRequest> OpenRequests(ProgressInput input)
        => (input.AllRequests ?? input.Requests).Where(r => r.Is4k == input.Is4k && r.IsOpen);

    /// <summary>
    /// A season has a status of its own, but Seerr only keeps it up to date once the season is here. Until then
    /// the request decides.
    /// </summary>
    private static RequestStatus Effective(RequestStatus request, RequestStatus season)
        => season == RequestStatus.Completed ? season : request;

    /// <summary>The first state of the list in docs/API.md that applies.</summary>
    private static ProgressState Decide(
        MediaStatus status,
        IReadOnlyCollection<RequestStatus> requests,
        bool isHere,
        bool isPartlyHere,
        DownloadAnswer? download,
        bool isOut)
    {
        if (status == MediaStatus.Blocked)
        {
            return ProgressState.Blocked;
        }

        if (isHere)
        {
            return ProgressState.Available;
        }

        if (download is not null)
        {
            return download.Status == DownloadState.Finished ? ProgressState.Preparing : ProgressState.Downloading;
        }

        var isApproved = requests.Contains(RequestStatus.Approved);
        if (requests.Contains(RequestStatus.Pending) || (status == MediaStatus.Pending && !isApproved))
        {
            return ProgressState.Waiting;
        }

        if (status == MediaStatus.PartlyAvailable || isPartlyHere)
        {
            return ProgressState.PartlyAvailable;
        }

        // Completed, but not here and not deleted either: Radarr or Sonarr is looking for it again.
        if (isApproved || status == MediaStatus.Processing || (requests.Contains(RequestStatus.Completed) && status != MediaStatus.Deleted))
        {
            return isOut ? ProgressState.Searching : ProgressState.NotReleased;
        }

        return requests.Contains(RequestStatus.Failed) ? ProgressState.Failed
            : requests.Contains(RequestStatus.Declined) ? ProgressState.Declined
            : status == MediaStatus.Deleted ? ProgressState.Removed
            : ProgressState.None;
    }

    private static bool IsRequestable(MediaStatus status, bool hasOpenRequest, ProgressState state)
        => status is MediaStatus.None or MediaStatus.Unknown or MediaStatus.Deleted
            && !hasOpenRequest
            && state != ProgressState.Available;

    /// <summary>What was shown on TV can be found as well as what was sold digitally. Premieres do not count.</summary>
    private static ReleaseKind? Kind(int tmdbType) => tmdbType switch
    {
        2 or 3 => ReleaseKind.Cinema,
        4 or 6 => ReleaseKind.Digital,
        5 => ReleaseKind.Physical,
        _ => null,
    };

    private static DownloadState Status(SeerrDownload download) => download.Status?.ToLowerInvariant() switch
    {
        "downloading" => DownloadState.Downloading,
        "completed" => DownloadState.Finished,
        "paused" => DownloadState.Paused,
        "warning" or "failed" or "downloadclientunavailable" => DownloadState.Problem,
        _ => DownloadState.Queued,
    };

    /// <summary>"00:12:00" or "1.02:03:04", as Radarr and Sonarr write it.</summary>
    private static int? Seconds(string? timeLeft)
        => TimeSpan.TryParse(timeLeft, CultureInfo.InvariantCulture, out var time) && time >= TimeSpan.Zero && time.TotalDays < 365
            ? (int)time.TotalSeconds
            : null;
}
