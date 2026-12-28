using FoyarrCompanion.FakeSeerr;

namespace FoyarrCompanion.Tests;

/// <summary>Titles the tests use. Today is 2026-12-28.</summary>
public static class Shows
{
    public static FakeTitle OldFilm(int id = 603, string title = "The Matrix") => new()
    {
        Id = id,
        IsMovie = true,
        Title = title,
        Date = "1999-03-31",
        Releases = [new("US", 3, "1999-03-31"), new("US", 4, "2009-01-01")],
    };

    public static FakeTitle FutureFilm(int id = 700) => new()
    {
        Id = id,
        IsMovie = true,
        Title = "Not Yet",
        Date = "2026-12-01",
        Releases = [new("DE", 3, "2026-12-01"), new("DE", 4, "2027-03-12"), new("US", 4, "2027-02-01"), new("US", 5, "2027-01-15")],
    };

    /// <summary>Three seasons of ten episodes; the third is running, eight of its episodes have been shown.</summary>
    public static FakeTitle Series(int id = 1399) => new()
    {
        Id = id,
        IsMovie = false,
        Title = "Running Show",
        Date = "2024-01-01",
        TvdbId = 121361,
        Seasons =
        [
            new(0, null, 3, "Specials"),
            new(1, "2024-01-01", 10),
            new(2, "2025-01-01", 10),
            new(3, "2026-11-02", 10),
        ],
        LastAired = (3, 8),
    };

    public static FakeTitle FutureSeries(int id = 1500) => new()
    {
        Id = id,
        IsMovie = false,
        Title = "New Show",
        Date = "2027-02-01",
        Seasons = [new(1, "2027-02-01", 8), new(2, null, 0)],
    };
}
