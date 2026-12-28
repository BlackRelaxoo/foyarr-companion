using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using FoyarrCompanion.Contract;

namespace FoyarrCompanion.Seerr;

// Seerr's numbers and field names. Everything is optional: a field that is missing or new must not hurt.

public enum RequestStatus
{
    Unknown = 0,
    Pending = 1,
    Approved = 2,
    Declined = 3,
    Failed = 4,
    Completed = 5,
}

public enum MediaStatus
{
    None = 0,
    Unknown = 1,
    Pending = 2,
    Processing = 3,
    PartlyAvailable = 4,
    Available = 5,
    Blocked = 6,
    Deleted = 7,
}

[Flags]
public enum SeerrPermission
{
    Admin = 2,
    ManageUsers = 8,
    ManageRequests = 16,
    Request = 32,
    AutoApprove = 128,
    AutoApproveMovie = 256,
    AutoApproveSeries = 512,
    RequestMovie = 262144,
    RequestSeries = 524288,
}

public sealed record SeerrUser
{
    public int Id { get; init; }

    public SeerrPermission Permissions { get; init; }

    public string? JellyfinUserId { get; init; }

    public bool Has(SeerrPermission anyOf) => (Permissions & (anyOf | SeerrPermission.Admin)) != 0;
}

public sealed record SeerrStatus(string? Version);

public sealed record SeerrPublicSettings
{
    public bool CacheImages { get; init; }

    public bool? PartialRequestsEnabled { get; init; }

    public bool EnableSpecialEpisodes { get; init; }

    public string? DiscoverRegion { get; init; }

    public string? StreamingRegion { get; init; }

    public int? MediaServerType { get; init; }

    public bool? Initialized { get; init; }

    [JsonIgnore]
    public bool UsesJellyfin => MediaServerType is null or 2;
}

public sealed record SeerrQuotas(SeerrQuota? Movie, SeerrQuota? Tv);

public sealed record SeerrQuota
{
    public int? Days { get; init; }

    public int? Limit { get; init; }

    public int? Used { get; init; }

    public int? Remaining { get; init; }
}

public sealed record SeerrDownload
{
    public double? Size { get; init; }

    public double? SizeLeft { get; init; }

    public string? Status { get; init; }

    public string? TimeLeft { get; init; }

    public string? DownloadId { get; init; }

    public string? Title { get; init; }

    public SeerrDownloadEpisode? Episode { get; init; }
}

public sealed record SeerrDownloadEpisode
{
    public int? SeasonNumber { get; init; }

    public int? EpisodeNumber { get; init; }
}

public sealed record SeerrMediaSeason
{
    public int SeasonNumber { get; init; }

    public MediaStatus Status { get; init; }

    public MediaStatus Status4k { get; init; }

    [JsonConverter(typeof(LenientTime))]
    public DateTimeOffset? UpdatedAt { get; init; }

    public MediaStatus For(bool is4k) => is4k ? Status4k : Status;
}

public sealed record SeerrRequestSeason
{
    public int SeasonNumber { get; init; }

    public RequestStatus Status { get; init; }

    [JsonConverter(typeof(LenientTime))]
    public DateTimeOffset? UpdatedAt { get; init; }
}

public sealed record SeerrRequester
{
    public int Id { get; init; }
}

public sealed record SeerrRequest
{
    public int Id { get; init; }

    public RequestStatus Status { get; init; }

    public string? Type { get; init; }

    public bool Is4k { get; init; }

    [JsonConverter(typeof(LenientTime))]
    public DateTimeOffset? CreatedAt { get; init; }

    [JsonConverter(typeof(LenientTime))]
    public DateTimeOffset? UpdatedAt { get; init; }

    public SeerrRequester? RequestedBy { get; init; }

    public SeerrMedia? Media { get; init; }

    public IReadOnlyList<SeerrRequestSeason>? Seasons { get; init; }

    [JsonIgnore]
    public TitleType? TitleType => SeerrTypes.Parse(Type ?? Media?.MediaType);

    /// <summary>Seerr counts a failed request as open too: it can be tried again there.</summary>
    [JsonIgnore]
    public bool IsOpen => Status is not (RequestStatus.Declined or RequestStatus.Completed);
}

public sealed record SeerrMedia
{
    public int? TmdbId { get; init; }

    public int? TvdbId { get; init; }

    public string? MediaType { get; init; }

    public MediaStatus Status { get; init; }

    public MediaStatus Status4k { get; init; }

    [JsonConverter(typeof(LenientTime))]
    public DateTimeOffset? MediaAddedAt { get; init; }

    /// <summary>When Seerr last found another season complete.</summary>
    [JsonConverter(typeof(LenientTime))]
    public DateTimeOffset? LastSeasonChange { get; init; }

    public IReadOnlyList<SeerrDownload>? DownloadStatus { get; init; }

    public IReadOnlyList<SeerrDownload>? DownloadStatus4k { get; init; }

    public IReadOnlyList<SeerrMediaSeason>? Seasons { get; init; }

    public IReadOnlyList<SeerrRequest>? Requests { get; init; }

    public MediaStatus For(bool is4k) => is4k ? Status4k : Status;

    public IReadOnlyList<SeerrDownload> DownloadsFor(bool is4k) => (is4k ? DownloadStatus4k : DownloadStatus) ?? [];
}

public sealed record SeerrPage<T>
{
    public int Page { get; init; }

    public int TotalPages { get; init; }

    public IReadOnlyList<T>? Results { get; init; }
}

public sealed record SeerrRequestPage
{
    public SeerrPageInfo? PageInfo { get; init; }

    public IReadOnlyList<SeerrRequest>? Results { get; init; }
}

public sealed record SeerrPageInfo
{
    public int Pages { get; init; }

    public int Results { get; init; }
}

/// <summary>One entry of a search or a discover row.</summary>
public sealed record SeerrListTitle
{
    public int Id { get; init; }

    public string? MediaType { get; init; }

    public string? Title { get; init; }

    public string? Name { get; init; }

    public string? ReleaseDate { get; init; }

    public string? FirstAirDate { get; init; }

    public string? Overview { get; init; }

    public string? PosterPath { get; init; }

    public string? BackdropPath { get; init; }

    public SeerrMedia? MediaInfo { get; init; }

    [JsonIgnore]
    public TitleType? TitleType => SeerrTypes.Parse(MediaType);

    [JsonIgnore]
    public DateOnly? Date => SeerrTypes.Day(TitleType == Contract.TitleType.Series ? FirstAirDate : ReleaseDate);
}

public sealed record SeerrProvider
{
    public int Id { get; init; }

    public string? Name { get; init; }

    public string? LogoPath { get; init; }

    public int? DisplayPriority { get; init; }
}

public sealed record SeerrGenre(string? Name);

public sealed record SeerrReleases(IReadOnlyList<SeerrCountryReleases>? Results);

public sealed record SeerrCountryReleases
{
    [JsonPropertyName("iso_3166_1")]
    public string? Country { get; init; }

    [JsonPropertyName("release_dates")]
    public IReadOnlyList<SeerrRelease>? Dates { get; init; }
}

public sealed record SeerrRelease
{
    /// <summary>TMDB's numbers: 1 premiere, 2 limited, 3 cinema, 4 digital, 5 physical, 6 TV.</summary>
    public int Type { get; init; }

    [JsonPropertyName("release_date")]
    public string? Date { get; init; }
}

public sealed record SeerrTitleSeason
{
    public int SeasonNumber { get; init; }

    public string? Name { get; init; }

    public string? AirDate { get; init; }

    public int? EpisodeCount { get; init; }

    [JsonIgnore]
    public DateOnly? Date => SeerrTypes.Day(AirDate);
}

public sealed record SeerrEpisode
{
    public int? SeasonNumber { get; init; }

    public int? EpisodeNumber { get; init; }
}

public sealed record SeerrExternalIds(int? TvdbId);

/// <summary>A film or a series in full. The two only differ in a few fields.</summary>
public sealed record SeerrTitle
{
    public int Id { get; init; }

    public string? Title { get; init; }

    public string? Name { get; init; }

    public string? ReleaseDate { get; init; }

    public string? FirstAirDate { get; init; }

    public string? Overview { get; init; }

    public string? PosterPath { get; init; }

    public string? BackdropPath { get; init; }

    public double? VoteAverage { get; init; }

    public int? VoteCount { get; init; }

    public int? Runtime { get; init; }

    public IReadOnlyList<int>? EpisodeRunTime { get; init; }

    public IReadOnlyList<SeerrGenre>? Genres { get; init; }

    public SeerrReleases? Releases { get; init; }

    public IReadOnlyList<SeerrTitleSeason>? Seasons { get; init; }

    public SeerrEpisode? LastEpisodeToAir { get; init; }

    public SeerrExternalIds? ExternalIds { get; init; }

    public SeerrMedia? MediaInfo { get; init; }

    [JsonIgnore]
    public string? DisplayTitle => Title ?? Name;

    [JsonIgnore]
    public DateOnly? Date => SeerrTypes.Day(ReleaseDate) ?? SeerrTypes.Day(FirstAirDate);

    [JsonIgnore]
    public int? TvdbId => ExternalIds?.TvdbId ?? MediaInfo?.TvdbId;
}

public static class SeerrTypes
{
    public static TitleType? Parse(string? mediaType) => mediaType switch
    {
        "movie" => TitleType.Movie,
        "tv" => TitleType.Series,
        _ => null,
    };

    public static string Name(TitleType type) => type == TitleType.Movie ? "movie" : "tv";

    /// <summary>"2026-11-02" and "2026-11-02T00:00:00.000Z" are the same day.</summary>
    public static DateOnly? Day(string? text)
        => text is { Length: >= 10 }
            && DateOnly.TryParseExact(text.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                ? day
                : null;
}

/// <summary>A time Seerr writes in an unexpected form counts as unknown.</summary>
public sealed class LenientTime : JsonConverter<DateTimeOffset?>
{
    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return DateTimeOffset.TryParse(
                reader.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var time) ? time : null;
        }

        reader.Skip();
        return null;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
        => throw new NotSupportedException();
}
