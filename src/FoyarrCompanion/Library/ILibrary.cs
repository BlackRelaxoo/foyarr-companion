using FoyarrCompanion.Contract;

namespace FoyarrCompanion.Library;

/// <summary>A title by the numbers TMDB and TVDB give it. The TVDB number helps with series only.</summary>
public readonly record struct TitleKey(TitleType Type, int TmdbId);

public readonly record struct LibraryTitle(TitleKey Key, int? TvdbId = null);

/// <summary>What the plugin wants to know from Jellyfin.</summary>
public interface ILibrary
{
    /// <summary>Jellyfin's preferred metadata language, such as "de" or "de-DE".</summary>
    string Language { get; }

    /// <summary>Jellyfin's metadata country, such as "DE".</summary>
    string Country { get; }

    /// <summary>
    /// Which of these titles are in the library, and as what. With a person: only what they can see.
    /// </summary>
    IReadOnlyDictionary<TitleKey, Guid> Find(IReadOnlyCollection<LibraryTitle> titles, Guid? visibleTo);

    /// <summary>Episodes per season in the whole library, or <c>null</c> if the series is not there.</summary>
    IReadOnlyDictionary<int, int>? CountEpisodes(LibraryTitle series);
}
