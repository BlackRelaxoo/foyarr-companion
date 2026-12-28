namespace FoyarrCompanion.Contract;

// The shapes of docs/API.md. Names here are the names in the JSON (camelCase, enums in snake_case).

public enum TitleType
{
    Movie,
    Series,
}

public enum Availability
{
    None,
    Requested,
    PartlyAvailable,
    Available,
    Blocked,
}

/// <summary>In the order of docs/API.md: when several apply, the first one wins.</summary>
public enum ProgressState
{
    Blocked,
    Available,
    Downloading,
    Preparing,
    Waiting,
    PartlyAvailable,
    NotReleased,
    Searching,
    Failed,
    Declined,
    Removed,
    None,
}

public enum DownloadState
{
    Queued,
    Downloading,
    Paused,
    Finished,
    Problem,
}

public enum ReleaseKind
{
    Digital,
    Physical,
    Cinema,
    Tv,
}

public enum SeerrState
{
    Unknown,
    Ok,
    NotConfigured,
    Unreachable,
    KeyRejected,
}

public sealed record PerType<T>(T Movie, T Series);

public sealed record CapabilitiesAnswer(
    string Name,
    string Version,
    IReadOnlyList<int> ApiVersions,
    IReadOnlyList<string> Features,
    SeerrStateAnswer Seerr);

public sealed record SeerrStateAnswer(SeerrState Status);

public sealed record MeAnswer(
    bool Known,
    PerType<bool>? CanRequest,
    PerType<bool>? AutoApproved,
    bool? WholeSeriesOnly,
    PerType<QuotaAnswer?>? Quota)
{
    public static readonly MeAnswer Unknown = new(false, null, null, null, null);
}

public sealed record QuotaAnswer(int Limit, int? Days, int Used, int Remaining);

public sealed record ListAnswer<T>(IReadOnlyList<T> Items, int? NextPage);

public record TitleAnswer
{
    public required TitleType Type { get; init; }

    public required int TmdbId { get; init; }

    public required string? Title { get; init; }

    public required int? Year { get; init; }

    public required DateOnly? ReleaseDate { get; init; }

    public required string? Overview { get; init; }

    public required string? Poster { get; init; }

    public required string? Backdrop { get; init; }

    public required Availability Availability { get; init; }

    public required bool RequestedByMe { get; init; }

    public required Guid? JellyfinItemId { get; init; }
}

public sealed record TitleDetailAnswer : TitleAnswer
{
    public required IReadOnlyList<string> Genres { get; init; }

    public required int? RuntimeMinutes { get; init; }

    public required double? Rating { get; init; }

    public required ProgressState State { get; init; }

    public required bool Requestable { get; init; }

    public required DownloadAnswer? Download { get; init; }

    public required ReleaseAnswer? Release { get; init; }

    public required IReadOnlyList<SeasonAnswer>? Seasons { get; init; }
}

public sealed record DownloadAnswer(DownloadState Status, int Percent, int? SecondsLeft, int Count);

public sealed record ReleaseAnswer(DateOnly Date, ReleaseKind Kind, string? Region);

public sealed record EpisodesAnswer(int Total, int? Aired, int? Here, int Downloading);

public sealed record SeasonAnswer(
    int Number,
    string? Name,
    DateOnly? AirDate,
    ProgressState State,
    EpisodesAnswer Episodes,
    DownloadAnswer? Download,
    ReleaseAnswer? Release,
    bool RequestedByMe,
    bool Requestable);

public sealed record RequestAnswer
{
    public required int Id { get; init; }

    public required TitleType Type { get; init; }

    public required int TmdbId { get; init; }

    public required string? Title { get; init; }

    public required int? Year { get; init; }

    public required string? Poster { get; init; }

    public required string? Backdrop { get; init; }

    public required Guid? JellyfinItemId { get; init; }

    public required bool Is4k { get; init; }

    public required DateTimeOffset? RequestedAt { get; init; }

    public required DateTimeOffset? AvailableAt { get; init; }

    public required ProgressState State { get; init; }

    public required string RequestStatus { get; init; }

    public required string MediaStatus { get; init; }

    public required DownloadAnswer? Download { get; init; }

    public required ReleaseAnswer? Release { get; init; }

    public required IReadOnlyList<SeasonAnswer>? Seasons { get; init; }
}

public sealed record ArrivalsAnswer(DateTimeOffset AsOf, IReadOnlyList<ArrivalAnswer> Items);

public sealed record ArrivalAnswer(
    string Key,
    int RequestId,
    TitleType Type,
    int TmdbId,
    string? Title,
    int? Year,
    string? Poster,
    string? Backdrop,
    Guid? JellyfinItemId,
    IReadOnlyList<int>? Seasons,
    bool Complete,
    DateTimeOffset AvailableAt);

public sealed record ServicesAnswer(string Region, IReadOnlyList<ServiceAnswer> Items);

public sealed record ServiceAnswer(int Id, string Name, string? Logo);

public enum TrendWindow
{
    Week,
    Day,
}

public sealed record TrendsAnswer(TrendWindow Window, DateTimeOffset AsOf, IReadOnlyList<TrendAnswer> Items);

public sealed record TrendAnswer(int Rank, TitleType Type, int TmdbId, Guid JellyfinItemId);

public sealed record ErrorAnswer(ErrorBody Error);

public sealed record ErrorBody(string Code, string Message, object? Details);

public sealed record FieldDetails(string Field);
