using FoyarrCompanion.Contract;
using FoyarrCompanion.Core;
using FoyarrCompanion.Seerr;

namespace FoyarrCompanion.Tests;

public class ProgressTests
{
    private static readonly DateOnly Today = new(2026, 12, 28);

    private static SeerrDownload Item(string? id, double size, double left, string status, string? timeLeft, int? season = null, int? episode = null)
        => new()
        {
            DownloadId = id,
            Size = size,
            SizeLeft = left,
            Status = status,
            TimeLeft = timeLeft,
            Episode = season is null ? null : new() { SeasonNumber = season, EpisodeNumber = episode },
        };

    private static SeerrTitle Film(params (string Country, int Type, string Date)[] releases) => new()
    {
        ReleaseDate = "2026-06-01",
        Releases = new(releases.GroupBy(r => r.Country).Select(c => new SeerrCountryReleases
        {
            Country = c.Key,
            Dates = c.Select(r => new SeerrRelease { Type = r.Type, Date = r.Date + "T00:00:00.000Z" }).ToList(),
        }).ToList()),
    };

    private static ProgressState FilmState(
        MediaStatus media, RequestStatus? request = null, bool inLibrary = false, SeerrDownload? download = null, bool isOut = true)
        => Progress.OfMovie(new()
        {
            Title = Film(("US", 4, isOut ? "2026-01-01" : "2027-01-01")),
            Media = new() { Status = media, DownloadStatus = download is null ? [] : [download] },
            Requests = request is null ? [] : [new() { Id = 1, Status = request.Value }],
            InLibrary = inLibrary,
            Me = 2,
            Region = "DE",
            Today = Today,
        }).State;

    [Fact]
    public void NoDownloadsIsNull() => Assert.Null(Progress.Download([]));

    [Fact]
    public void PercentIsBySizeAndRoundedDown()
    {
        var download = Progress.Download([Item("a", 100, 0, "completed", "00:00:00"), Item("b", 200, 101, "downloading", "00:12:00")]);
        Assert.Equal(new DownloadAnswer(DownloadState.Downloading, 66, 720, 2), download);
    }

    [Fact]
    public void ASeasonPackCountsOnce()
    {
        var pack = Enumerable.Range(1, 10).Select(e => Item("pack", 1000, 250, "downloading", "01:00:00", 3, e)).ToList();
        Assert.Equal(new DownloadAnswer(DownloadState.Downloading, 75, 3600, 1), Progress.Download(pack));
    }

    [Theory]
    [InlineData("1.02:03:04", 93784)]
    [InlineData("00:00:30", 30)]
    [InlineData(null, null)]
    [InlineData("soon", null)]
    [InlineData("-00:00:30", null)]
    public void TimeLeftIsRead(string? timeLeft, int? seconds)
        => Assert.Equal(seconds, Progress.Download([Item("a", 10, 5, "downloading", timeLeft)])!.SecondsLeft);

    [Fact]
    public void TimeLeftIsUnknownAsLongAsOneDownloadHasNone()
        => Assert.Null(Progress.Download([Item("a", 10, 5, "downloading", "00:10:00"), Item("b", 10, 10, "queued", null)])!.SecondsLeft);

    [Theory]
    [InlineData("queued", DownloadState.Queued)]
    [InlineData("delay", DownloadState.Queued)]
    [InlineData("something new", DownloadState.Queued)]
    [InlineData("paused", DownloadState.Paused)]
    [InlineData("completed", DownloadState.Finished)]
    [InlineData("warning", DownloadState.Problem)]
    [InlineData("downloadClientUnavailable", DownloadState.Problem)]
    public void DownloadStatesAreTranslated(string seerr, DownloadState expected)
        => Assert.Equal(expected, Progress.Download([Item("a", 10, 5, seerr, null)])!.Status);

    [Fact]
    public void ADownloadWithoutSizeIsAtZero() => Assert.Equal(0, Progress.Download([Item("a", 0, 0, "queued", null)])!.Percent);

    [Fact]
    public void DigitalWinsOverPhysicalAndTheOwnRegionOverOthers()
    {
        var (isOut, release) = Progress.MovieRelease(
            Film(("DE", 4, "2027-03-12"), ("US", 4, "2027-02-01"), ("DE", 5, "2027-01-15"), ("DE", 3, "2026-12-01")), "DE", Today);
        Assert.False(isOut);
        Assert.Equal(new ReleaseAnswer(new(2027, 3, 12), ReleaseKind.Digital, "DE"), release);
    }

    [Fact]
    public void WithoutADateForTheRegionTheEarliestOfAnyCountryCounts()
    {
        var (_, release) = Progress.MovieRelease(Film(("US", 5, "2027-04-01"), ("FR", 5, "2027-03-01")), "DE", Today);
        Assert.Equal(new ReleaseAnswer(new(2027, 3, 1), ReleaseKind.Physical, "FR"), release);
    }

    [Fact]
    public void OutAnywhereIsOut()
        => Assert.Equal((true, null), Progress.MovieRelease(Film(("US", 4, "2026-12-28"), ("DE", 4, "2027-05-01")), "DE", Today));

    [Fact]
    public void AFutureCinemaDateIsShownAndAPastOneSaysNothing()
    {
        Assert.Equal(
            (false, new ReleaseAnswer(new(2027, 1, 7), ReleaseKind.Cinema, "DE")),
            Progress.MovieRelease(Film(("DE", 3, "2027-01-07"), ("US", 3, "2026-12-20")), "DE", Today));
        Assert.Equal((true, null), Progress.MovieRelease(Film(("DE", 3, "2026-12-20")), "DE", Today));
    }

    [Fact]
    public void WithoutAnyReleaseTheMainDateDecides()
    {
        Assert.Equal((true, null), Progress.MovieRelease(new() { ReleaseDate = "1980-01-01" }, "DE", Today));
        Assert.Equal(
            (false, new ReleaseAnswer(new(2028, 1, 1), ReleaseKind.Cinema, null)),
            Progress.MovieRelease(new() { ReleaseDate = "2028-01-01" }, "DE", Today));
        Assert.Equal((false, null), Progress.MovieRelease(new() { ReleaseDate = "" }, "DE", Today));
    }

    [Fact]
    public void FilmStatesFollowTheOrderOfTheContract()
    {
        var running = Item("a", 10, 5, "downloading", null);
        var done = Item("a", 10, 0, "completed", null);
        Assert.Equal(ProgressState.Blocked, FilmState(MediaStatus.Blocked, inLibrary: true));
        Assert.Equal(ProgressState.Available, FilmState(MediaStatus.Available, RequestStatus.Completed, download: running));
        Assert.Equal(ProgressState.Available, FilmState(MediaStatus.Processing, RequestStatus.Approved, inLibrary: true));
        Assert.Equal(ProgressState.Downloading, FilmState(MediaStatus.Processing, RequestStatus.Approved, download: running));
        Assert.Equal(ProgressState.Preparing, FilmState(MediaStatus.Processing, RequestStatus.Approved, download: done));
        Assert.Equal(ProgressState.Waiting, FilmState(MediaStatus.Pending, RequestStatus.Pending, isOut: false));
        Assert.Equal(ProgressState.NotReleased, FilmState(MediaStatus.Processing, RequestStatus.Approved, isOut: false));
        Assert.Equal(ProgressState.Searching, FilmState(MediaStatus.Processing, RequestStatus.Approved));
        Assert.Equal(ProgressState.Failed, FilmState(MediaStatus.Unknown, RequestStatus.Failed));
        Assert.Equal(ProgressState.Declined, FilmState(MediaStatus.Unknown, RequestStatus.Declined));
        Assert.Equal(ProgressState.Removed, FilmState(MediaStatus.Deleted, RequestStatus.Completed));
        Assert.Equal(ProgressState.None, FilmState(MediaStatus.None));
    }

    [Fact]
    public void SeasonsTogetherFollowTheContract()
    {
        Assert.Equal(ProgressState.Available, Progress.Whole([ProgressState.Available, ProgressState.Available]));
        Assert.Equal(ProgressState.Downloading, Progress.Whole([ProgressState.Available, ProgressState.Downloading]));
        Assert.Equal(ProgressState.PartlyAvailable, Progress.Whole([ProgressState.Available, ProgressState.Searching]));
        Assert.Equal(ProgressState.PartlyAvailable, Progress.Whole([ProgressState.Available, ProgressState.None]));
        Assert.Equal(ProgressState.None, Progress.Whole([ProgressState.None, ProgressState.None]));
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(3, 8)]
    [InlineData(4, 0)]
    [InlineData(0, null)]
    public void AiredEpisodesComeFromTheLastOneOfTheSeries(int season, int? aired)
    {
        var series = new SeerrTitle { LastEpisodeToAir = new() { SeasonNumber = 3, EpisodeNumber = 8 } };
        Assert.Equal(aired, Progress.Aired(series, new() { SeasonNumber = season, EpisodeCount = 10 }, Today));
    }

    [Fact]
    public void A4kRequestIgnoresTheNormalVersion()
    {
        var progress = Progress.OfMovie(new()
        {
            Title = Film(("US", 4, "2026-01-01")),
            Media = new() { Status = MediaStatus.Available, Status4k = MediaStatus.Processing },
            Requests = [new() { Id = 1, Is4k = true, Status = RequestStatus.Approved }],
            Is4k = true,
            InLibrary = true,
            Me = 2,
            Region = "DE",
            Today = Today,
        });
        Assert.Equal(ProgressState.Searching, progress.State);
    }

    [Fact]
    public void AnOldCompletedRequestDoesNotHideThatASeasonIsMissingAgain()
    {
        var progress = Progress.OfSeries(new()
        {
            Title = new() { Seasons = [new() { SeasonNumber = 1, EpisodeCount = 10, AirDate = "2020-01-01" }] },
            Media = new() { Status = MediaStatus.Processing, Seasons = [new() { SeasonNumber = 1, Status = MediaStatus.Processing }] },
            Requests =
            [
                new() { Id = 1, Status = RequestStatus.Completed, Seasons = [new() { SeasonNumber = 1, Status = RequestStatus.Completed }] },
            ],
            Me = 2,
            Region = "DE",
            Today = Today,
        });
        Assert.Equal(ProgressState.Searching, progress.State);
    }
}
