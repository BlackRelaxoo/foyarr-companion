using System.Text.RegularExpressions;
using FoyarrCompanion.Contract;
using FoyarrCompanion.Library;
using FoyarrCompanion.Seerr;

namespace FoyarrCompanion.Core;

/// <summary>
/// What the plugin remembers of Seerr's answers, and for how long. Everything is forgotten when the settings change.
/// </summary>
public sealed partial class SeerrStore
{
    private static readonly TimeSpan KnownPersonFor = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan UnknownPersonFor = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SettingsFor = TimeSpan.FromMinutes(5);

    private readonly SeerrClient _seerr;
    private readonly ISettingsSource _settings;
    private readonly ILibrary _library;
    private readonly TimeProvider _time;
    private readonly AsyncCache<Guid, SeerrUser?> _people;
    private readonly AsyncCache<string, SeerrPublicSettings> _seerrSettings;
    private readonly AsyncCache<int, SeerrTimed<IReadOnlyList<SeerrRequest>>> _requests;
    private readonly AsyncCache<(TitleKey Title, string Language), SeerrTitle> _titles;

    public SeerrStore(SeerrClient seerr, ISettingsSource settings, ILibrary library, TimeProvider time)
    {
        _seerr = seerr;
        _settings = settings;
        _library = library;
        _time = time;
        _people = new(time, 500);
        _seerrSettings = new(time, 1);
        _requests = new(time, 200);
        _titles = new(time, 2000);
        settings.Changed += () =>
        {
            seerr.ForgetVersion();
            _people.Clear();
            _seerrSettings.Clear();
            _requests.Clear();
            _titles.Clear();
        };
    }

    public DateOnly Today => DateOnly.FromDateTime(_time.GetUtcNow().UtcDateTime);

    /// <summary>The person's user in Seerr, or <c>null</c>. Never found by name.</summary>
    public async Task<SeerrUser?> FindPersonAsync(Guid jellyfinUserId, CancellationToken cancellationToken, TimeSpan? maxAge = null)
    {
        Task<SeerrUser?> Load(CancellationToken c) => _seerr.FindUserAsync(jellyfinUserId, c);
        var person = await _people.GetAsync(jellyfinUserId, maxAge ?? KnownPersonFor, Load, cancellationToken).ConfigureAwait(false);
        if (person.Value is null && _time.GetUtcNow() - person.LoadedAt >= UnknownPersonFor)
        {
            person = await _people.GetAsync(jellyfinUserId, UnknownPersonFor, Load, cancellationToken).ConfigureAwait(false);
        }

        return person.Value;
    }

    public async Task<SeerrUser> GetPersonAsync(Guid jellyfinUserId, CancellationToken cancellationToken)
        => await FindPersonAsync(jellyfinUserId, cancellationToken).ConfigureAwait(false) ?? throw ApiException.UserUnknown();

    public void ForgetPerson(Guid jellyfinUserId) => _people.Remove(jellyfinUserId);

    public async Task<SeerrPublicSettings> GetSeerrSettingsAsync(CancellationToken cancellationToken)
        => (await _seerrSettings.GetAsync(
            string.Empty,
            SettingsFor,
            c => _seerr.GetPublicSettingsAsync(null, c),
            cancellationToken,
            ifFailed: TimeSpan.FromDays(1)).ConfigureAwait(false)).Value;

    /// <summary>All of a person's requests, newest first.</summary>
    public async Task<Cached<SeerrTimed<IReadOnlyList<SeerrRequest>>>> GetRequestsAsync(int seerrUserId, CancellationToken cancellationToken)
        => await _requests.GetAsync(
            seerrUserId,
            _settings.Current.ProgressCache,
            c => _seerr.GetRequestsAsync(seerrUserId, c),
            cancellationToken).ConfigureAwait(false);

    /// <summary>A title in full, with a state that is at most as old as the setting for progress.</summary>
    public Task<SeerrTitle> GetTitleNowAsync(TitleKey title, string language, CancellationToken cancellationToken)
        => GetTitleAsync(title, language, _settings.Current.ProgressCache, cancellationToken);

    /// <summary>A title in full, for its name, pictures and dates. Its state can be old.</summary>
    public Task<SeerrTitle> GetTitleTextAsync(TitleKey title, string language, CancellationToken cancellationToken)
        => GetTitleAsync(title, language, _settings.Current.TitlesCache, cancellationToken);

    public async Task<SeerrTitle> GetTitleAsync(TitleKey title, string language, TimeSpan maxAge, CancellationToken cancellationToken)
        => (await _titles.GetAsync(
            (title, language),
            maxAge,
            c => _seerr.GetTitleAsync(title.Type, title.TmdbId, language, c),
            cancellationToken).ConfigureAwait(false)).Value;

    /// <summary>After a new request nothing we know about the title and the person's requests is right any more.</summary>
    public void ForgetAfterRequest(int seerrUserId, TitleKey title, string language)
    {
        _requests.Remove(seerrUserId);
        _titles.Remove((title, language));
    }

    public string LanguageOr(string? language)
        => language ?? (InputPatterns.Language().IsMatch(_library.Language) ? _library.Language : "en");

    public async Task<string> RegionOrAsync(string? region, CancellationToken cancellationToken)
    {
        if (region is not null)
        {
            return region;
        }

        var seerr = await GetSeerrSettingsAsync(cancellationToken).ConfigureAwait(false);
        return new[] { seerr.StreamingRegion, seerr.DiscoverRegion, _library.Country }
            .FirstOrDefault(r => r is not null && InputPatterns.Region().IsMatch(r)) ?? "US";
    }
}

public static partial class InputPatterns
{
    [GeneratedRegex("^[a-z]{2}(-[A-Z]{2})?$", RegexOptions.CultureInvariant)]
    public static partial Regex Language();

    [GeneratedRegex("^[A-Z]{2}$", RegexOptions.CultureInvariant)]
    public static partial Regex Region();

    /// <summary>As TMDB names its pictures. No dots or slashes that could lead anywhere else, and no SVG.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}\.(jpg|jpeg|png|webp)$", RegexOptions.CultureInvariant)]
    public static partial Regex ImageFile();
}
