using FoyarrCompanion.Contract;
using FoyarrCompanion.Library;
using FoyarrCompanion.Seerr;

namespace FoyarrCompanion.Core;

/// <summary>The week's trends, once a day for everybody, and what of them a person can watch here.</summary>
public sealed class Trends
{
    private const int Pages = 5;
    private static readonly TimeSpan GoodEnoughFor = TimeSpan.FromDays(7);

    private readonly SeerrClient _seerr;
    private readonly ILibrary _library;
    private readonly ISettingsSource _settings;
    private readonly AsyncCache<string, Ranking> _rankings;

    public Trends(SeerrClient seerr, ILibrary library, ISettingsSource settings, TimeProvider time)
    {
        _seerr = seerr;
        _library = library;
        _settings = settings;
        _rankings = new(time, 10);
        settings.Changed += _rankings.Clear;
    }

    public async Task<TrendsAnswer> GetAsync(TitleType? type, int limit, Guid jellyfinUserId, CancellationToken cancellationToken)
    {
        if (_settings.Current.Seerr is null)
        {
            throw ApiException.NotConfigured();
        }

        var ranking = await _rankings.GetAsync(
            type?.ToString() ?? "all",
            _settings.Current.TrendsCache,
            c => LoadAsync(type, c),
            cancellationToken,
            ifFailed: GoodEnoughFor).ConfigureAwait(false);
        var titles = ranking.Value.Titles;
        var visible = _library.Find(titles.Select(t => new LibraryTitle(t)).ToList(), jellyfinUserId);
        return new(
            ranking.Value.Window,
            ranking.LoadedAt,
            titles
                .Select((title, index) => (Title: title, Rank: index + 1))
                .Where(t => visible.ContainsKey(t.Title))
                .Take(limit)
                .Select(t => new TrendAnswer(t.Rank, t.Title.Type, t.Title.TmdbId, visible[t.Title]))
                .ToList());
    }

    private async Task<Ranking> LoadAsync(TitleType? type, CancellationToken cancellationToken)
    {
        var titles = new List<TitleKey>();
        var window = TrendWindow.Week;
        for (var page = 1; page <= Pages; page++)
        {
            // Nobody in particular asks: the same list is for everybody, also for people Seerr does not know.
            var (answer, answered) = await _seerr.GetTrendingAsync(null, type, page, null, cancellationToken).ConfigureAwait(false);
            window = answered;
            titles.AddRange((answer.Results ?? [])
                .Where(t => t.TitleType is not null)
                .Select(t => new TitleKey(t.TitleType!.Value, t.Id)));
            if (page >= answer.TotalPages)
            {
                break;
            }
        }

        return new(window, titles.Distinct().ToList());
    }

    private sealed record Ranking(TrendWindow Window, IReadOnlyList<TitleKey> Titles);
}
