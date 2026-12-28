using FoyarrCompanion.Contract;
using FoyarrCompanion.Library;
using FoyarrCompanion.Seerr;

namespace FoyarrCompanion.Core;

/// <summary>Titles as the app sees them: what Seerr says, together with Jellyfin's library and the person's requests.</summary>
public sealed class Titles(SeerrStore store, ILibrary library)
{
    /// <summary>Marks a list of titles for one person.</summary>
    public async Task<IReadOnlyList<TitleAnswer>> MarkAsync(
        IReadOnlyCollection<SeerrListTitle> titles, Guid jellyfinUserId, SeerrUser person, CancellationToken cancellationToken)
    {
        var known = titles.Where(t => t.TitleType is not null).ToList();
        if (known.Count == 0)
        {
            return [];
        }

        var settings = await store.GetSeerrSettingsAsync(cancellationToken).ConfigureAwait(false);
        var requests = (await store.GetRequestsAsync(person.Id, cancellationToken).ConfigureAwait(false)).Value.Value
            .Where(r => !r.Is4k && r.Status != RequestStatus.Declined && r is { TitleType: not null, Media.TmdbId: not null })
            .ToLookup(r => new TitleKey(r.TitleType!.Value, r.Media!.TmdbId!.Value));

        var keys = known.Select(t => new LibraryTitle(Key(t), t.MediaInfo?.TvdbId)).ToList();
        var everywhere = library.Find(keys, null);
        var visible = everywhere.Count == 0
            ? everywhere
            : library.Find(keys.Where(k => everywhere.ContainsKey(k.Key)).ToList(), jellyfinUserId);

        return known.Select(title =>
        {
            var key = Key(title);
            var mine = requests[key].ToList();
            return new TitleAnswer
            {
                Type = key.Type,
                TmdbId = key.TmdbId,
                Title = NullIfEmpty(title.Title ?? title.Name),
                Year = title.Date?.Year,
                ReleaseDate = title.Date,
                Overview = NullIfEmpty(title.Overview),
                Poster = Images.PathOf("poster", title.PosterPath, settings),
                Backdrop = Images.PathOf("backdrop", title.BackdropPath, settings),
                Availability = AvailabilityOf(
                    key.Type,
                    Newest(title.MediaInfo, mine),
                    everywhere.ContainsKey(key),
                    mine.Any(r => r.IsOpen)),
                RequestedByMe = mine.Count > 0,
                JellyfinItemId = Visible(visible, key),
            };
        }).ToList();
    }

    public async Task<TitleDetailAnswer> GetAsync(
        TitleKey key, string? language, string? region, Guid jellyfinUserId, SeerrUser person, CancellationToken cancellationToken)
    {
        var settings = store.GetSeerrSettingsAsync(cancellationToken);
        var loading = store.GetTitleNowAsync(key, store.LanguageOr(language), cancellationToken);
        await Task.WhenAll(settings, loading).ConfigureAwait(false);
        var title = loading.Result;

        var libraryTitle = new LibraryTitle(key, title.TvdbId);
        var isHere = library.Find([libraryTitle], null).Count > 0;
        var progress = Calculate(key, title, settings.Result, person, isHere, await store.RegionOrAsync(region, cancellationToken).ConfigureAwait(false));
        var requests = (title.MediaInfo?.Requests ?? []).Where(r => !r.Is4k).ToList();

        return new TitleDetailAnswer
        {
            Type = key.Type,
            TmdbId = key.TmdbId,
            Title = NullIfEmpty(title.DisplayTitle),
            Year = title.Date?.Year,
            ReleaseDate = title.Date,
            Overview = NullIfEmpty(title.Overview),
            Poster = Images.PathOf("poster", title.PosterPath, settings.Result),
            Backdrop = Images.PathOf("backdrop", title.BackdropPath, settings.Result),
            Availability = AvailabilityOf(key.Type, title.MediaInfo?.Status ?? MediaStatus.None, isHere, requests.Any(r => r.IsOpen)),
            RequestedByMe = requests.Any(r => r.RequestedBy?.Id == person.Id && r.Status != RequestStatus.Declined),
            JellyfinItemId = isHere ? Visible(library.Find([libraryTitle], jellyfinUserId), key) : null,
            Genres = (title.Genres ?? []).Select(g => g.Name).OfType<string>().Where(n => n.Length > 0).ToList(),
            RuntimeMinutes = key.Type == TitleType.Movie
                ? Positive(title.Runtime)
                : Positive((title.EpisodeRunTime ?? []).FirstOrDefault()),
            Rating = title is { VoteCount: > 0, VoteAverage: { } rating } ? Math.Round(rating, 1, MidpointRounding.AwayFromZero) : null,
            State = progress.State,
            Requestable = progress.Requestable,
            Download = progress.Download,
            Release = progress.Release,
            Seasons = progress.Seasons,
        };
    }

    /// <summary>The progress of a whole title, with everybody's requests.</summary>
    public TitleProgress Calculate(
        TitleKey key, SeerrTitle title, SeerrPublicSettings settings, SeerrUser person, bool isHere, string region)
    {
        var all = (title.MediaInfo?.Requests ?? []).Where(r => !r.Is4k).OrderByDescending(r => r.Id).ToList();

        // A refusal only matters to the person who asked, and only until they ask again.
        var newestOfMine = all.FirstOrDefault(r => r.RequestedBy?.Id == person.Id);
        var input = new ProgressInput
        {
            Title = title,
            Media = title.MediaInfo,
            Requests = all.Where(r => r.Status != RequestStatus.Declined || r == newestOfMine).ToList(),
            InLibrary = isHere,
            EpisodesHere = key.Type == TitleType.Series && isHere ? library.CountEpisodes(new(key, title.TvdbId)) : null,
            WithSpecials = settings.EnableSpecialEpisodes,
            Me = person.Id,
            Region = region,
            Today = store.Today,
        };
        return key.Type == TitleType.Movie ? Progress.OfMovie(input) : Progress.OfSeries(input);
    }

    public static Guid? Visible(IReadOnlyDictionary<TitleKey, Guid> found, TitleKey key)
        => found.TryGetValue(key, out var id) ? id : null;

    public static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static TitleKey Key(SeerrListTitle title) => new(title.TitleType!.Value, title.Id);

    private static int? Positive(int? number) => number > 0 ? number : null;

    /// <summary>A row can be an hour old. The person's own requests carry a fresher status of the same title.</summary>
    private static MediaStatus Newest(SeerrMedia? fromList, IReadOnlyCollection<SeerrRequest> mine)
        => mine.Select(r => r.Media!.Status).FirstOrDefault(s => s != MediaStatus.None) is var fresh && fresh != MediaStatus.None
            ? fresh
            : fromList?.Status ?? MediaStatus.None;

    private static Availability AvailabilityOf(TitleType type, MediaStatus status, bool isHere, bool isRequested)
        => status == MediaStatus.Blocked ? Availability.Blocked
            : status == MediaStatus.Available || (isHere && type == TitleType.Movie) ? Availability.Available
            : status == MediaStatus.PartlyAvailable || isHere ? Availability.PartlyAvailable
            : status is MediaStatus.Pending or MediaStatus.Processing || isRequested ? Availability.Requested
            : Availability.None;
}
