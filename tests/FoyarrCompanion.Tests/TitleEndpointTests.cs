using System.Text.Json.Nodes;
using FoyarrCompanion.FakeSeerr;

namespace FoyarrCompanion.Tests;

public class TitleEndpointTests
{
    private static List<JsonNode> Items(JsonNode answer) => answer["items"]!.AsArray().Select(i => i!).ToList();

    private static List<int> Ids(JsonNode answer) => Items(answer).Select(i => (int)i["tmdbId"]!).ToList();

    private static void AddRow(CompanionHost host, params FakeTitle?[] titles)
    {
        foreach (var title in titles.OfType<FakeTitle>().Where(t => !host.Seerr.Titles.Contains(t)))
        {
            host.Seerr.AddTitle(title);
        }

        host.Seerr.Pages[host.Seerr.Pages.Count + 1] = [.. titles];
    }

    [Fact]
    public async Task SearchMarksTitlesAndLeavesPeopleOut()
    {
        await using var host = await CompanionHost.StartAsync();
        var (free, asked, here, blocked, partly) = (
            Shows.OldFilm(1), Shows.OldFilm(2), Shows.OldFilm(3), Shows.OldFilm(4), Shows.Series(5));
        AddRow(host, free, null, asked, here, blocked, partly);
        host.Seerr.AddRequest(host.Sam, asked, 1);
        var hereId = host.Library.Add(here);
        host.Seerr.MediaOf(blocked).Status = 6;
        host.Seerr.MediaOf(partly).Status = 4;

        var answer = await host.GetJsonAsync("/v1/search?query=matrix%20(1999)!&language=de-DE");
        Assert.Equal([1, 2, 3, 4, 5], Ids(answer));
        Assert.Equal(
            ["none", "requested", "available", "blocked", "partly_available"],
            Items(answer).Select(i => (string?)i["availability"]));
        Assert.Equal([false, true, false, false, false], Items(answer).Select(i => (bool)i["requestedByMe"]!));
        Assert.Equal(hereId.ToString("N"), (string?)Items(answer)[2]["jellyfinItemId"]);
        Assert.Equal("series", (string?)Items(answer)[4]["type"]);
        Assert.Equal("/FoyarrCompanion/v1/images/poster/poster.jpg", (string?)Items(answer)[0]["poster"]);
        Assert.Equal(1999, (int)Items(answer)[0]["year"]!);
        Assert.Null(answer["nextPage"]);

        var call = host.Seerr.Calls.Single(c => c.Path == "/api/v1/search");
        Assert.Equal("?query=matrix%20%281999%29%21&page=1&language=de-DE", call.Query);
        Assert.Equal(host.Sam.Id.ToString(), call.ApiUser);
    }

    [Fact]
    public async Task ATitleOnlyOthersCanSeeIsAvailableWithoutAnId()
    {
        await using var host = await CompanionHost.StartAsync();
        var film = Shows.OldFilm();
        AddRow(host, film);
        host.Library.Add(film, onlyFor: [CompanionHost.AlexId]);
        var item = Items(await host.GetJsonAsync("/v1/search?query=x"))[0];
        Assert.Equal("available", (string?)item["availability"]);
        Assert.Null(item["jellyfinItemId"]);
    }

    [Fact]
    public async Task PicturesAreMissingWhileSeerrKeepsNone()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Seerr.CacheImages = false;
        host.Time.Advance(TimeSpan.FromMinutes(6));
        AddRow(host, Shows.OldFilm());
        Assert.Null(Items(await host.GetJsonAsync("/v1/search?query=x"))[0]["poster"]);
        await host.GetErrorAsync("/v1/images/poster/poster.jpg", 404, "image_not_found");
        Assert.DoesNotContain(host.Seerr.Calls, c => c.Path.StartsWith("/imageproxy", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ImagesComeThroughThePluginOnly()
    {
        await using var host = await CompanionHost.StartAsync();
        using var image = await host.GetAsync("/v1/images/poster-large/abc_1-2.jpg");
        Assert.Equal(200, (int)image.StatusCode);
        Assert.Equal("image/jpeg", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal(TimeSpan.FromDays(7), image.Headers.CacheControl?.MaxAge);
        Assert.True(image.Headers.CacheControl?.Private);
        Assert.Equal("w600_and_h900_bestv2/abc_1-2.jpg", await image.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        foreach (var path in new[] { "poster/abc.svg", "poster/..%2F..%2Fsettings.json", "original/abc.jpg", "poster/%2e%2e" })
        {
            using var answer = await host.GetAsync("/v1/images/" + path);
            Assert.Equal(404, (int)answer.StatusCode);
        }

        await host.GetErrorAsync("/v1/images/poster/missing.jpg", 424, "seerr_error");
        Assert.Equal(2, host.Seerr.Calls.Count(c => c.Path.StartsWith("/imageproxy", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AFilmInDetail()
    {
        await using var host = await CompanionHost.StartAsync();
        var film = host.Seerr.AddTitle(Shows.FutureFilm());
        var answer = await host.GetJsonAsync("/v1/titles/movie/700");
        Assert.Equal("none", (string?)answer["state"]);
        Assert.True((bool)answer["requestable"]!);
        Assert.Equal("""{"date":"2027-03-12","kind":"digital","region":"DE"}""", answer["release"]!.ToJsonString());
        Assert.Equal(8.3, (double)answer["rating"]!);
        Assert.Equal(136, (int)answer["runtimeMinutes"]!);
        Assert.Null(answer["seasons"]);
        Assert.Equal("US", (string?)(await host.GetJsonAsync("/v1/titles/movie/700?region=US"))["release"]!["region"]);

        host.Seerr.AddRequest(host.Alex, film, 2);
        host.Time.Advance(TimeSpan.FromSeconds(31));
        answer = await host.GetJsonAsync("/v1/titles/movie/700");
        Assert.Equal("not_released", (string?)answer["state"]);
        Assert.Equal("requested", (string?)answer["availability"]);
        Assert.False((bool)answer["requestedByMe"]!);
        Assert.False((bool)answer["requestable"]!);
    }

    [Fact]
    public async Task ASeriesSeasonBySeason()
    {
        await using var host = await CompanionHost.StartAsync();
        var show = host.Seerr.AddTitle(Shows.Series());
        host.Seerr.AddRequest(host.Sam, show, 2, false, 3);
        host.Seerr.ArriveSeason(show, 1, 5);
        host.Seerr.MediaOf(show).Downloads.AddRange(
        [
            new("a", 1000, 500, "downloading", "00:25:00", 3, 6),
            new("b", 1000, 700, "downloading", "00:05:00", 3, 7),
        ]);
        host.Library.Add(show, null, (1, 10), (3, 5));

        var answer = await host.GetJsonAsync("/v1/titles/series/1399");
        var seasons = answer["seasons"]!.AsArray();
        Assert.Equal([1, 2, 3], seasons.Select(s => (int)s!["number"]!));
        Assert.Equal(["available", "none", "downloading"], seasons.Select(s => (string?)s!["state"]));
        Assert.Equal([false, true, false], seasons.Select(s => (bool)s!["requestable"]!));
        Assert.Equal([false, false, true], seasons.Select(s => (bool)s!["requestedByMe"]!));
        Assert.Equal("""{"total":10,"aired":8,"here":5,"downloading":2}""", seasons[2]!["episodes"]!.ToJsonString());
        Assert.Equal("""{"status":"downloading","percent":40,"secondsLeft":1500,"count":2}""", seasons[2]!["download"]!.ToJsonString());
        Assert.Equal("downloading", (string?)answer["state"]);
        Assert.Equal("partly_available", (string?)answer["availability"]);
        Assert.True((bool)answer["requestable"]!);
        Assert.Equal(45, (int)answer["runtimeMinutes"]!);
    }

    [Fact]
    public async Task ASeriesThatHasNotStartedYet()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Seerr.AddRequest(host.Sam, host.Seerr.AddTitle(Shows.FutureSeries()), 2, false, 1, 2);
        var answer = await host.GetJsonAsync("/v1/titles/series/1500");
        Assert.Equal("not_released", (string?)answer["state"]);
        Assert.Equal("""{"date":"2027-02-01","kind":"tv","region":null}""", answer["release"]!.ToJsonString());
        Assert.Null(answer["seasons"]![1]!["release"]);
        Assert.Null(answer["seasons"]![0]!["episodes"]!["here"]);
    }

    [Fact]
    public async Task SpecialsAreListedOnlyIfSeerrTakesRequestsForThem()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Seerr.EnableSpecialEpisodes = true;
        host.Time.Advance(TimeSpan.FromMinutes(6));
        host.Seerr.AddTitle(Shows.Series());
        Assert.Equal(4, (await host.GetJsonAsync("/v1/titles/series/1399"))["seasons"]!.AsArray().Count);
    }

    [Fact]
    public async Task ARefusalOnlyMattersToThePersonWhoAsked()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Seerr.AddRequest(host.Sam, host.Seerr.AddTitle(Shows.OldFilm()), 3);
        var mine = await host.GetJsonAsync("/v1/titles/movie/603");
        Assert.Equal("declined", (string?)mine["state"]);
        Assert.True((bool)mine["requestable"]!);
        Assert.Equal("none", (string?)(await host.GetJsonAsync("/v1/titles/movie/603", CompanionHost.AlexId))["state"]);
    }

    [Fact]
    public async Task ComingSoonLeavesOutWhatIsHere()
    {
        await using var host = await CompanionHost.StartAsync();
        var (here, blocked, asked, free) = (Shows.FutureFilm(1), Shows.FutureFilm(2), Shows.FutureFilm(3), Shows.FutureFilm(4));
        AddRow(host, here, blocked, asked, free, Shows.FutureSeries(5));
        host.Seerr.MediaOf(here).Status = 5;
        host.Seerr.MediaOf(blocked).Status = 6;
        host.Seerr.AddRequest(host.Alex, asked, 1);
        Assert.Equal([3, 4], Ids(await host.GetJsonAsync("/v1/discover/coming-soon")));
        Assert.Equal([5], Ids(await host.GetJsonAsync("/v1/discover/coming-soon?type=series")));
        Assert.Contains(host.Seerr.Calls, c => c.Path == "/api/v1/discover/tv/upcoming");
    }

    [Fact]
    public async Task TrendingLeavesOutWhatIsHereEvenInPartAndReadsOn()
    {
        await using var host = await CompanionHost.StartAsync();
        var (here, partly) = (Shows.OldFilm(1), Shows.Series(2));
        host.Library.Add(here);
        AddRow(host, here, null, partly, Shows.OldFilm(3));
        host.Seerr.MediaOf(partly).Status = 4;
        for (var page = 1; page < 7; page++)
        {
            AddRow(host, Shows.OldFilm(100 + page), Shows.OldFilm(3));
        }

        var answer = await host.GetJsonAsync("/v1/discover/trending");
        Assert.Equal([3, 101, 102, 103], Ids(answer));
        Assert.Equal(5, (int)answer["nextPage"]!);
        answer = await host.GetJsonAsync("/v1/discover/trending?page=5");
        Assert.Equal([104, 3, 105, 106], Ids(answer));
        Assert.Null(answer["nextPage"]);
        Assert.All(
            host.Seerr.Calls.Where(c => c.Path == "/api/v1/discover/trending"),
            c => Assert.EndsWith("&mediaType=all&timeWindow=week", c.Query, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARowIsKeptForAnHourButShowsOwnRequestsAtOnce()
    {
        await using var host = await CompanionHost.StartAsync();
        AddRow(host, Shows.OldFilm(1), Shows.OldFilm(2));
        await host.GetJsonAsync("/v1/discover/trending");
        await host.PostJsonAsync("/v1/requests", new { type = "movie", tmdbId = 2 });
        host.Time.Advance(TimeSpan.FromMinutes(59));
        var answer = await host.GetJsonAsync("/v1/discover/trending");
        Assert.Equal(["none", "requested"], Items(answer).Select(i => (string?)i["availability"]));
        Assert.Single(host.Seerr.Calls, c => c.Path == "/api/v1/discover/trending");
        host.Time.Advance(TimeSpan.FromMinutes(2));
        await host.GetJsonAsync("/v1/discover/trending");
        Assert.Equal(2, host.Seerr.Calls.Count(c => c.Path == "/api/v1/discover/trending"));
    }

    [Fact]
    public async Task PopularOnAServiceMarksWhatIsHere()
    {
        await using var host = await CompanionHost.StartAsync();
        var (here, blocked) = (Shows.OldFilm(1), Shows.OldFilm(2));
        AddRow(host, here, blocked, Shows.OldFilm(3));
        host.Library.Add(here);
        host.Seerr.MediaOf(blocked).Status = 6;
        var answer = await host.GetJsonAsync("/v1/discover/service/8?type=movie&language=de");
        Assert.Equal([1, 3], Ids(answer));
        Assert.Equal("available", (string?)Items(answer)[0]["availability"]);

        // Seerr's "language" would filter by original language here.
        Assert.Equal(
            "?page=1&sortBy=popularity.desc&watchRegion=DE&watchProviders=8",
            host.Seerr.Calls.Single(c => c.Path == "/api/v1/discover/movies").Query);
    }

    [Fact]
    public async Task ServicesComeInTmdbsOrder()
    {
        await using var host = await CompanionHost.StartAsync();
        var answer = await host.GetJsonAsync("/v1/discover/services?type=series&region=FR");
        Assert.Equal("FR", (string?)answer["region"]);
        Assert.Equal(["First", "Second"], Items(answer).Select(i => (string?)i["name"]));
        Assert.Equal("/FoyarrCompanion/v1/images/logo/first.jpg", (string?)Items(answer)[0]["logo"]);
        Assert.Equal("?watchRegion=FR", host.Seerr.Calls.Single(c => c.Path == "/api/v1/watchproviders/tv").Query);
    }

    [Fact]
    public async Task TheRegionComesFromSeerrElseFromJellyfin()
    {
        await using var host = await CompanionHost.StartAsync();
        Assert.Equal("DE", (string?)(await host.GetJsonAsync("/v1/discover/services"))["region"]);
        host.Seerr.StreamingRegion = "all";
        host.Library.Country = "CH";
        host.Time.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal("CH", (string?)(await host.GetJsonAsync("/v1/discover/services"))["region"]);
    }

    [Fact]
    public async Task TrendsAreCountedWithoutPeopleAndShowOnlyWhatThePersonSees()
    {
        await using var host = await CompanionHost.StartAsync();
        var (first, second, third) = (Shows.OldFilm(1), Shows.Series(2), Shows.OldFilm(3));
        AddRow(host, first, null, second, third);
        host.Library.Add(first, onlyFor: [CompanionHost.AlexId]);
        var secondId = host.Library.Add(second);
        host.Library.Add(third);

        // Not even known to Seerr.
        var answer = await host.GetJsonAsync("/v1/trends", CompanionHost.StrangerId);
        Assert.Equal("week", (string?)answer["window"]);
        Assert.Equal("2026-12-28T12:00:00Z", (string?)answer["asOf"]);
        Assert.Equal([2, 3], Items(answer).Select(i => (int)i["rank"]!));
        Assert.Equal(secondId.ToString("N"), (string?)Items(answer)[0]["jellyfinItemId"]);
        Assert.Single(Items(await host.GetJsonAsync("/v1/trends?limit=1", CompanionHost.AlexId)));

        // Once a day for everybody, and the old list if Seerr is away.
        Assert.Single(host.Seerr.Calls, c => c.Path == "/api/v1/discover/trending");
        host.Seerr.Trouble = _ => Microsoft.AspNetCore.Http.Results.StatusCode(500);
        host.Time.Advance(TimeSpan.FromDays(3));
        Assert.Equal("2026-12-28T12:00:00Z", (string?)(await host.GetJsonAsync("/v1/trends"))["asOf"]);
        host.Time.Advance(TimeSpan.FromDays(5));
        await host.GetErrorAsync("/v1/trends", 424, "seerr_error");
    }

    [Fact]
    public async Task AnOlderSeerrOnlyHasTheDaysTrends()
    {
        await using var host = await CompanionHost.StartAsync(new Version(3, 1, 0));
        var (film, series) = (Shows.OldFilm(1), Shows.Series(2));
        AddRow(host, film, series);
        host.Library.Add(film);
        host.Library.Add(series);
        var answer = await host.GetJsonAsync("/v1/trends?type=series");
        Assert.Equal("day", (string?)answer["window"]);
        Assert.Equal([2], Ids(answer));
        Assert.Equal([1], Ids(await host.GetJsonAsync("/v1/trends?type=movie")));

        // It is asked the new way only once.
        Assert.Single(host.Seerr.Calls, c => c.Query.Contains("timeWindow", StringComparison.Ordinal));
    }
}
