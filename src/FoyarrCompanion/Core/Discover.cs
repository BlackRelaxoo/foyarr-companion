using FoyarrCompanion.Contract;
using FoyarrCompanion.Library;
using FoyarrCompanion.Seerr;

namespace FoyarrCompanion.Core;

/// <summary>Search, the discover rows and the streaming services.</summary>
public sealed class Discover
{
    /// <summary>TMDB has no pages beyond this.</summary>
    public const int LastPage = 500;

    private const int WantedTitles = 20;
    private const int PagesPerAnswer = 4;

    private readonly SeerrClient _seerr;
    private readonly SeerrStore _store;
    private readonly Titles _titles;
    private readonly ISettingsSource _settings;
    private readonly AsyncCache<(int Person, string Query, int Page, string Language), SeerrPage<SeerrListTitle>> _searches;
    private readonly AsyncCache<(int Person, string Row, int Page), SeerrPage<SeerrListTitle>> _rows;
    private readonly AsyncCache<(TitleType Type, string Region), IReadOnlyList<SeerrProvider>> _services;

    public Discover(SeerrClient seerr, SeerrStore store, Titles titles, ISettingsSource settings, TimeProvider time)
    {
        _seerr = seerr;
        _store = store;
        _titles = titles;
        _settings = settings;
        _searches = new(time, 300);
        _rows = new(time, 500);
        _services = new(time, 50);
        settings.Changed += () =>
        {
            _searches.Clear();
            _rows.Clear();
            _services.Clear();
        };
    }

    public Task<ListAnswer<TitleAnswer>> SearchAsync(
        string query, int page, string? language, Guid jellyfinUserId, SeerrUser person, CancellationToken cancellationToken)
    {
        var spoken = _store.LanguageOr(language);
        return ReadAsync(
            page,
            wanted: 1,
            async p => (await _searches.GetAsync(
                (person.Id, query, p, spoken),
                _settings.Current.SearchCache,
                c => _seerr.SearchAsync(person.Id, query, p, spoken, c),
                cancellationToken).ConfigureAwait(false)).Value,
            null,
            _ => true,
            jellyfinUserId,
            person,
            cancellationToken);
    }

    public Task<ListAnswer<TitleAnswer>> GetComingSoonAsync(
        TitleType type, int page, string? language, Guid jellyfinUserId, SeerrUser person, CancellationToken cancellationToken)
    {
        var spoken = _store.LanguageOr(language);
        return RowAsync(
            $"soon/{type}/{spoken}",
            page,
            (p, c) => _seerr.GetUpcomingAsync(person.Id, type, p, spoken, c),
            type,
            t => t.Availability is not (Availability.Available or Availability.Blocked),
            jellyfinUserId,
            person,
            cancellationToken);
    }

    public Task<ListAnswer<TitleAnswer>> GetTrendingAsync(
        TitleType? type, int page, string? language, Guid jellyfinUserId, SeerrUser person, CancellationToken cancellationToken)
    {
        var spoken = _store.LanguageOr(language);
        return RowAsync(
            $"trending/{type?.ToString() ?? "all"}/{spoken}",
            page,
            async (p, c) => (await _seerr.GetTrendingAsync(person.Id, type, p, spoken, c).ConfigureAwait(false)).Page,
            type,
            t => t.Availability is Availability.None or Availability.Requested,
            jellyfinUserId,
            person,
            cancellationToken);
    }

    public async Task<ListAnswer<TitleAnswer>> GetPopularOnServiceAsync(
        int serviceId, TitleType type, string? region, int page, Guid jellyfinUserId, SeerrUser person, CancellationToken cancellationToken)
    {
        var usedRegion = await _store.RegionOrAsync(region, cancellationToken).ConfigureAwait(false);
        return await RowAsync(
            FormattableString.Invariant($"service/{serviceId}/{type}/{usedRegion}"),
            page,
            (p, c) => _seerr.GetPopularOnServiceAsync(person.Id, type, serviceId, usedRegion, p, c),
            type,
            t => t.Availability != Availability.Blocked,
            jellyfinUserId,
            person,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<ServicesAnswer> GetServicesAsync(TitleType type, string? region, CancellationToken cancellationToken)
    {
        var usedRegion = await _store.RegionOrAsync(region, cancellationToken).ConfigureAwait(false);
        var settings = await _store.GetSeerrSettingsAsync(cancellationToken).ConfigureAwait(false);
        var services = (await _services.GetAsync(
            (type, usedRegion),
            _settings.Current.TitlesCache,
            c => _seerr.GetServicesAsync(type, usedRegion, c),
            cancellationToken).ConfigureAwait(false)).Value;
        return new(usedRegion, services
            .Where(s => !string.IsNullOrWhiteSpace(s.Name))
            .OrderBy(s => s.DisplayPriority ?? int.MaxValue)
            .Select(s => new ServiceAnswer(s.Id, s.Name!, Images.PathOf("logo", s.LogoPath, settings)))
            .ToList());
    }

    private Task<ListAnswer<TitleAnswer>> RowAsync(
        string row,
        int page,
        Func<int, CancellationToken, Task<SeerrPage<SeerrListTitle>>> load,
        TitleType? type,
        Func<TitleAnswer, bool> keep,
        Guid jellyfinUserId,
        SeerrUser person,
        CancellationToken cancellationToken)
        => ReadAsync(
            page,
            WantedTitles,

            // Seerr applies the person's own region and languages, so rows are kept per person.
            async p => (await _rows.GetAsync(
                (person.Id, row, p),
                _settings.Current.RowsCache,
                c => load(p, c),
                cancellationToken).ConfigureAwait(false)).Value,
            type,
            keep,
            jellyfinUserId,
            person,
            cancellationToken);

    /// <summary>Reads Seerr's pages from <paramref name="page"/> on until there are enough titles to show.</summary>
    private async Task<ListAnswer<TitleAnswer>> ReadAsync(
        int page,
        int wanted,
        Func<int, Task<SeerrPage<SeerrListTitle>>> load,
        TitleType? type,
        Func<TitleAnswer, bool> keep,
        Guid jellyfinUserId,
        SeerrUser person,
        CancellationToken cancellationToken)
    {
        var items = new List<TitleAnswer>();
        var seen = new HashSet<TitleKey>();
        int? next = page;
        for (var read = 0; read < PagesPerAnswer && next is { } current; read++)
        {
            var answer = await load(current).ConfigureAwait(false);
            next = current < Math.Min(answer.TotalPages, LastPage) ? current + 1 : null;

            // Rows of one type do not always say so for each title.
            var titles = (answer.Results ?? [])
                .Select(t => t.MediaType is null && type is not null ? t with { MediaType = SeerrTypes.Name(type.Value) } : t)
                .ToList();
            var marked = await _titles.MarkAsync(titles, jellyfinUserId, person, cancellationToken).ConfigureAwait(false);
            items.AddRange(marked.Where(t => (type is null || t.Type == type) && keep(t) && seen.Add(new(t.Type, t.TmdbId))));
            if (items.Count >= wanted)
            {
                break;
            }
        }

        return new(items, next);
    }
}
