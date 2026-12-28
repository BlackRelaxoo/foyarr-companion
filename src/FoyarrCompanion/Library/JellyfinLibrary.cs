using System.Globalization;
using FoyarrCompanion.Contract;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;

namespace FoyarrCompanion.Library;

public sealed class JellyfinLibrary(ILibraryManager library, IUserManager users, IServerConfigurationManager configuration) : ILibrary
{
    private const int TitlesPerQuery = 100;
    private static readonly string Tmdb = nameof(MetadataProvider.Tmdb);
    private static readonly string Tvdb = nameof(MetadataProvider.Tvdb);

    public string Language => configuration.Configuration.PreferredMetadataLanguage;

    public string Country => configuration.Configuration.MetadataCountryCode;

    public IReadOnlyDictionary<TitleKey, Guid> Find(IReadOnlyCollection<LibraryTitle> titles, Guid? visibleTo)
    {
        var found = new Dictionary<TitleKey, Guid>();
        if (titles.Count == 0)
        {
            return found;
        }

        InternalItemsQuery NewQuery()
        {
            if (visibleTo is null)
            {
                return new InternalItemsQuery();
            }

            // A person Jellyfin does not have (any more) sees nothing.
            var user = users.GetUserById(visibleTo.Value);
            return user is null ? null! : new InternalItemsQuery(user);
        }

        foreach (var type in new[] { TitleType.Movie, TitleType.Series })
        {
            foreach (var chunk in titles.Where(t => t.Key.Type == type).Distinct().Chunk(TitlesPerQuery))
            {
                var query = NewQuery();
                if (query is null)
                {
                    return found;
                }

                foreach (var item in Query(query, type, chunk))
                {
                    foreach (var title in chunk.Where(t => Matches(item, t)))
                    {
                        found.TryAdd(title.Key, item.Id);
                    }
                }
            }
        }

        return found;
    }

    public IReadOnlyDictionary<int, int>? CountEpisodes(LibraryTitle series)
    {
        // The same series can be in more than one library.
        var ids = Query(new InternalItemsQuery(), TitleType.Series, [series])
            .Where(item => Matches(item, series))
            .Select(item => item.Id)
            .ToArray();
        if (ids.Length == 0)
        {
            return null;
        }

        var episodes = library.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = [BaseItemKind.Episode],
            AncestorIds = ids,
            IsVirtualItem = false,
            Recursive = true,
            GroupByPresentationUniqueKey = false,
            EnableTotalRecordCount = false,
            DtoOptions = new DtoOptions(false) { EnableImages = false },
        });
        return episodes
            .OfType<Episode>()
            .Where(e => e.ParentIndexNumber is not null)
            .GroupBy(e => e.ParentIndexNumber!.Value)
            .ToDictionary(season => season.Key, CountDistinct);
    }

    /// <summary>One file can hold several episodes, and one episode can have several files.</summary>
    private static int CountDistinct(IEnumerable<Episode> season)
    {
        var numbers = new HashSet<int>();
        var withoutNumber = 0;
        foreach (var episode in season)
        {
            if (episode.IndexNumber is not { } first)
            {
                withoutNumber++;
                continue;
            }

            // A nonsense range must not count thousands of episodes.
            var last = episode.IndexNumberEnd is { } end && end > first && end - first < 50 ? end : first;
            for (var number = first; number <= last; number++)
            {
                numbers.Add(number);
            }
        }

        return numbers.Count + withoutNumber;
    }

    private static bool Matches(BaseItem item, LibraryTitle title)
        => HasId(item, Tmdb, title.Key.TmdbId)
            || (title is { Key.Type: TitleType.Series, TvdbId: not null }
                && !item.ProviderIds.ContainsKey(Tmdb)
                && HasId(item, Tvdb, title.TvdbId.Value));

    private static bool HasId(BaseItem item, string provider, int id)
        => item.ProviderIds.TryGetValue(provider, out var value)
            && string.Equals(value, id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    private IReadOnlyList<BaseItem> Query(InternalItemsQuery query, TitleType type, IReadOnlyCollection<LibraryTitle> titles)
    {
        var ids = new Dictionary<string, string[]>
        {
            [Tmdb] = titles.Select(t => t.Key.TmdbId.ToString(CultureInfo.InvariantCulture)).ToArray(),
        };
        var tvdb = titles.Where(t => t.TvdbId is not null).Select(t => t.TvdbId!.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
        if (type == TitleType.Series && tvdb.Length > 0)
        {
            ids[Tvdb] = tvdb;
        }

        query.IncludeItemTypes = [type == TitleType.Movie ? BaseItemKind.Movie : BaseItemKind.Series];
        query.HasAnyProviderIds = ids;
        query.IsVirtualItem = false;
        query.Recursive = true;
        query.GroupByPresentationUniqueKey = false;
        query.EnableTotalRecordCount = false;

        // Jellyfin only loads the provider ids when they are asked for.
        query.DtoOptions = new DtoOptions(false) { EnableImages = false, Fields = [ItemFields.ProviderIds] };
        return library.GetItemList(query);
    }
}
