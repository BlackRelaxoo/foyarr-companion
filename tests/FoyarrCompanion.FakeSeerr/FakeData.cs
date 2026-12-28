namespace FoyarrCompanion.FakeSeerr;

// What the fake Seerr knows. Numbers and names are Seerr's own; see server/constants/media.ts there.

public sealed class FakeUser
{
    public required int Id { get; init; }

    public Guid? JellyfinUserId { get; init; }

    /// <summary>2 admin, 32 request, 128 auto-approve.</summary>
    public int Permissions { get; set; } = 32;

    public int? MovieQuotaLimit { get; set; }

    public int? SeriesQuotaLimit { get; set; }

    public int QuotaDays { get; set; } = 7;

    /// <summary>Seerr falls back to it as a display name. It must never leave the plugin.</summary>
    public string Email => $"person{Id}@example.com";
}

public sealed record FakeRelease(string Country, int Type, string Date);

public sealed record FakeSeason(int Number, string? AirDate, int Episodes, string? Name = null);

public sealed class FakeTitle
{
    public required int Id { get; init; }

    public required bool IsMovie { get; init; }

    public required string Title { get; init; }

    public string? Date { get; init; }

    public string? Poster { get; init; } = "/poster.jpg";

    public string? Backdrop { get; init; } = "/backdrop.jpg";

    public string Overview { get; init; } = "What it is about.";

    public double VoteAverage { get; init; } = 8.25;

    public int VoteCount { get; init; } = 100;

    public int? TvdbId { get; init; }

    public IReadOnlyList<FakeRelease> Releases { get; init; } = [];

    public IReadOnlyList<FakeSeason> Seasons { get; init; } = [];

    public (int Season, int Episode)? LastAired { get; init; }
}

public sealed record FakeDownload(
    string DownloadId, double Size, double SizeLeft, string Status, string? TimeLeft, int? Season = null, int? Episode = null);

public sealed class FakeMediaSeason
{
    public required int Number { get; init; }

    public int Status { get; set; } = 1;

    public int Status4k { get; set; } = 1;

    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class FakeMedia
{
    public required FakeTitle Title { get; init; }

    public int Status { get; set; } = 1;

    public int Status4k { get; set; } = 1;

    public DateTimeOffset? AddedAt { get; set; }

    public DateTimeOffset? LastSeasonChange { get; set; }

    public List<FakeDownload> Downloads { get; } = [];

    public List<FakeDownload> Downloads4k { get; } = [];

    public List<FakeMediaSeason> Seasons { get; } = [];
}

public sealed class FakeRequestSeason
{
    public required int Number { get; init; }

    public int Status { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class FakeRequest
{
    public required int Id { get; init; }

    public required FakeMedia Media { get; init; }

    public required FakeUser By { get; init; }

    public bool Is4k { get; init; }

    /// <summary>1 pending, 2 approved, 3 declined, 4 failed, 5 completed.</summary>
    public int Status { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<FakeRequestSeason> Seasons { get; } = [];
}

/// <summary>One call as it arrived.</summary>
public sealed record SeenCall(string Method, string Path, string Query, string? ApiKey, string? ApiUser, string? Cookie, string? Body);
