using System.Text.Json;
using System.Text.Json.Nodes;
using FoyarrCompanion.FakeSeerr;

namespace FoyarrCompanion.Tests;

public class RequestEndpointTests
{
    private static List<JsonNode> Items(JsonNode answer) => answer["items"]!.AsArray().Select(i => i!).ToList();

    private static List<string?> States(JsonNode answer) => Items(answer).Select(i => (string?)i["state"]).ToList();

    [Fact]
    public async Task RequestsWithTheirProgressNewestFirst()
    {
        await using var host = await CompanionHost.StartAsync();
        var seerr = host.Seerr;
        var loading = seerr.AddTitle(Shows.OldFilm(1));
        seerr.AddRequest(host.Sam, loading, 2);
        seerr.MediaOf(loading).Downloads.Add(new("a", 1000, 360, "downloading", "00:12:00"));
        seerr.AddRequest(host.Sam, seerr.AddTitle(Shows.FutureFilm(2)), 2);
        seerr.AddRequest(host.Sam, seerr.AddTitle(Shows.OldFilm(3)), 1);
        seerr.AddRequest(host.Alex, seerr.AddTitle(Shows.OldFilm(4)), 1);
        var arrived = seerr.AddTitle(Shows.OldFilm(5));
        seerr.AddRequest(host.Sam, arrived, 2);
        host.Time.Advance(TimeSpan.FromMinutes(5));
        seerr.Arrive(arrived);

        var answer = await host.GetJsonAsync("/v1/requests");
        Assert.Equal(["available", "waiting", "not_released", "downloading"], States(answer));
        var items = Items(answer);
        Assert.Equal("2026-12-28T12:05:00Z", (string?)items[0]["availableAt"]);
        Assert.Equal("2026-12-28T12:00:00Z", (string?)items[0]["requestedAt"]);
        Assert.Equal("completed", (string?)items[0]["requestStatus"]);
        Assert.Equal("2027-03-12", (string?)items[2]["release"]!["date"]);
        Assert.Equal("""{"status":"downloading","percent":64,"secondsLeft":720,"count":1}""", items[3]["download"]!.ToJsonString());
        Assert.Equal(["waiting", "not_released", "downloading"], States(await host.GetJsonAsync("/v1/requests?filter=open")));

        // Everything as Sam, never as the admin.
        Assert.All(seerr.Calls.Where(c => c.Path.EndsWith("/requests", StringComparison.Ordinal)), c => Assert.Equal("2", c.ApiUser));
    }

    [Fact]
    public async Task RequestsComeInPages()
    {
        await using var host = await CompanionHost.StartAsync();
        for (var id = 1; id <= 130; id++)
        {
            host.Seerr.AddRequest(host.Sam, host.Seerr.AddTitle(Shows.OldFilm(id)), 1);
        }

        var first = await host.GetJsonAsync("/v1/requests?limit=50");
        Assert.Equal(50, Items(first).Count);
        Assert.Equal(130, (int)Items(first)[0]["tmdbId"]!);
        Assert.Equal(2, (int)first["nextPage"]!);
        var last = await host.GetJsonAsync("/v1/requests?limit=50&page=3");
        Assert.Equal(30, Items(last).Count);
        Assert.Equal(1, (int)Items(last)[^1]["tmdbId"]!);
        Assert.Null(last["nextPage"]);
        Assert.Empty(Items(await host.GetJsonAsync("/v1/requests?page=99")));
    }

    [Fact]
    public async Task ASeriesRequestTellsOnlyAboutItsSeasons()
    {
        await using var host = await CompanionHost.StartAsync();
        var show = host.Seerr.AddTitle(Shows.Series());
        host.Seerr.AddRequest(host.Sam, show, 2, false, 2, 3);
        host.Library.Add(show, null, (2, 10), (3, 5));
        host.Time.Advance(TimeSpan.FromHours(1));
        host.Seerr.ArriveSeason(show, 2, 5);
        host.Time.Advance(TimeSpan.FromHours(1));
        host.Seerr.ArriveSeason(show, 3, 4);

        var item = Items(await host.GetJsonAsync("/v1/requests"))[0];
        Assert.Equal("partly_available", (string?)item["state"]);
        Assert.Equal("2026-12-28T14:00:00Z", (string?)item["availableAt"]);
        var seasons = item["seasons"]!.AsArray();
        Assert.Equal([2, 3], seasons.Select(s => (int)s!["number"]!));
        Assert.Equal(["available", "partly_available"], seasons.Select(s => (string?)s!["state"]));
        Assert.Equal(5, (int)seasons[1]!["episodes"]!["here"]!);
    }

    [Fact]
    public async Task AFinishedSeriesNeedsNoFurtherCalls()
    {
        await using var host = await CompanionHost.StartAsync();
        var show = host.Seerr.AddTitle(Shows.Series());
        host.Seerr.AddRequest(host.Sam, show, 2, false, 1);
        await host.GetJsonAsync("/v1/requests");
        host.Seerr.ArriveSeason(show, 1, 5);
        for (var i = 0; i < 3; i++)
        {
            host.Time.Advance(TimeSpan.FromSeconds(31));
            Assert.Equal(["available"], States(await host.GetJsonAsync("/v1/requests")));
            Assert.Empty(Items(await host.GetJsonAsync("/v1/requests?filter=open")));
        }

        Assert.Single(host.Seerr.Calls, c => c.Path == "/api/v1/tv/1399");
    }

    [Fact]
    public async Task A4kRequestIsShownByItsOwnVersion()
    {
        await using var host = await CompanionHost.StartAsync();
        var film = host.Seerr.AddTitle(Shows.OldFilm());
        host.Seerr.MediaOf(film).Status = 5;
        host.Library.Add(film);
        host.Seerr.AddRequest(host.Sam, film, 2, is4k: true);
        var item = Items(await host.GetJsonAsync("/v1/requests"))[0];
        Assert.True((bool)item["is4k"]!);
        Assert.Equal("searching", (string?)item["state"]);
        Assert.Equal("processing", (string?)item["mediaStatus"]);
    }

    [Fact]
    public async Task ATitleSeerrCannotLoadIsListedWithoutItsName()
    {
        await using var host = await CompanionHost.StartAsync();
        var film = Shows.OldFilm();
        host.Seerr.AddRequest(host.Sam, film, 2);
        var item = Items(await host.GetJsonAsync("/v1/requests"))[0];
        Assert.Null(item["title"]);
        Assert.Equal(603, (int)item["tmdbId"]!);
        Assert.Equal("searching", (string?)item["state"]);
    }

    [Fact]
    public async Task RequestingAFilm()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Seerr.AddTitle(Shows.OldFilm());
        Assert.Empty(Items(await host.GetJsonAsync("/v1/requests")));
        var answer = await host.PostJsonAsync("/v1/requests", new { type = "movie", tmdbId = 603 });
        Assert.Equal("waiting", (string?)answer["state"]);
        Assert.Equal("The Matrix", (string?)answer["title"]);
        Assert.Equal("pending", (string?)answer["requestStatus"]);

        var call = host.Seerr.Calls.Single(c => c.Method == "POST");
        Assert.Equal("2", call.ApiUser);
        Assert.Equal("""{"mediaType":"movie","mediaId":603,"is4k":false}""", call.Body);
        Assert.Same(host.Sam, host.Seerr.Requests.Single().By);

        // It is in the list at once, and asking again says so.
        Assert.Equal(answer["id"]!.ToJsonString(), Items(await host.GetJsonAsync("/v1/requests"))[0]["id"]!.ToJsonString());
        await host.PostErrorAsync(new { type = "movie", tmdbId = 603 }, 409, "already_requested");
        await host.PostErrorAsync(new { type = "movie", tmdbId = 603 }, 409, "already_requested", CompanionHost.AlexId);
    }

    [Fact]
    public async Task TwoQuickPressesAreOneRequest()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Seerr.AddTitle(Shows.OldFilm());
        host.Seerr.Delay = TimeSpan.FromMilliseconds(20);
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => host.SendAsync(
            HttpMethod.Post, "/v1/requests", CompanionHost.SamId.ToString("N"), new { type = "movie", tmdbId = 603 })));
        Assert.Equal([201, 409, 409, 409], answers.Select(a => (int)a.StatusCode).Order());
        Assert.Single(host.Seerr.Calls, c => c.Method == "POST");
        Assert.All(answers, a => a.Dispose());
    }

    [Fact]
    public async Task AFilmThatIsHereIsNotRequested()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Library.Add(host.Seerr.AddTitle(Shows.OldFilm(1)), onlyFor: []);
        host.Seerr.MediaOf(host.Seerr.AddTitle(Shows.OldFilm(2))).Status = 5;
        host.Seerr.MediaOf(host.Seerr.AddTitle(Shows.OldFilm(3))).Status = 6;
        await host.PostErrorAsync(new { type = "movie", tmdbId = 1 }, 409, "already_available");
        await host.PostErrorAsync(new { type = "movie", tmdbId = 2 }, 409, "already_available");
        await host.PostErrorAsync(new { type = "movie", tmdbId = 3 }, 403, "blocked");
        await host.PostErrorAsync(new { type = "movie", tmdbId = 4 }, 424, "seerr_error");
        Assert.DoesNotContain(host.Seerr.Calls, c => c.Method == "POST");
    }

    [Fact]
    public async Task RequestingSeasonsSkipsWhatIsThere()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Sam.Permissions = 32 | 128;
        var show = host.Seerr.AddTitle(Shows.Series());
        host.Seerr.AddRequest(host.Alex, show, 2, false, 2);
        host.Seerr.ArriveSeason(show, 1, 5);
        await host.PostErrorAsync(new { type = "series", tmdbId = 1399, seasons = new[] { 1 } }, 409, "already_available");
        await host.PostErrorAsync(new { type = "series", tmdbId = 1399, seasons = new[] { 1, 2 } }, 409, "already_requested");
        var error = await host.PostErrorAsync(new { type = "series", tmdbId = 1399, seasons = new[] { 9 } }, 400, "invalid_request");
        Assert.Equal("seasons", (string?)error["details"]!["field"]);
        await host.PostErrorAsync(new { type = "series", tmdbId = 1399, seasons = new[] { 0 } }, 400, "invalid_request");

        var answer = await host.PostJsonAsync("/v1/requests", new { type = "series", tmdbId = 1399, seasons = "all" });
        Assert.Equal([3], answer["seasons"]!.AsArray().Select(s => (int)s!["number"]!));
        Assert.Equal("searching", (string?)answer["state"]);
        Assert.Equal("""{"mediaType":"tv","mediaId":1399,"seasons":[3],"is4k":false}""", host.Seerr.Calls.Single(c => c.Method == "POST").Body);
        await host.PostErrorAsync(new { type = "series", tmdbId = 1399, seasons = "all" }, 409, "already_requested");
    }

    [Fact]
    public async Task WhereOnlyWholeSeriesArePossible()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Seerr.PartialRequestsEnabled = false;
        host.Time.Advance(TimeSpan.FromMinutes(6));
        host.Seerr.AddTitle(Shows.Series());
        Assert.True((bool)(await host.GetJsonAsync("/v1/me"))["wholeSeriesOnly"]!);
        await host.PostErrorAsync(new { type = "series", tmdbId = 1399, seasons = new[] { 1 } }, 400, "invalid_request");
        var answer = await host.PostJsonAsync("/v1/requests", new { type = "series", tmdbId = 1399, seasons = "all" });
        Assert.Equal(3, answer["seasons"]!.AsArray().Count);
    }

    [Fact]
    public async Task PermissionsAndQuotasAreThoseOfThePerson()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Seerr.AddTitle(Shows.OldFilm(1));
        host.Seerr.AddTitle(Shows.OldFilm(2));
        host.Seerr.AddTitle(Shows.Series());
        host.Sam.Permissions = 262144;
        host.Sam.MovieQuotaLimit = 1;
        var me = await host.GetJsonAsync("/v1/me");
        Assert.Equal("""{"movie":true,"series":false}""", me["canRequest"]!.ToJsonString());
        Assert.Equal("""{"movie":{"limit":1,"days":7,"used":0,"remaining":1},"series":null}""", me["quota"]!.ToJsonString());

        await host.PostErrorAsync(new { type = "series", tmdbId = 1399, seasons = "all" }, 403, "not_allowed");
        await host.PostJsonAsync("/v1/requests", new { type = "movie", tmdbId = 1 });
        var error = await host.PostErrorAsync(new { type = "movie", tmdbId = 2 }, 403, "quota_exceeded");
        Assert.Equal("""{"limit":1,"days":7,"used":1,"remaining":0}""", error["details"]!.ToJsonString());
        Assert.Equal(0, (int)(await host.GetJsonAsync("/v1/me"))["quota"]!["movie"]!["remaining"]!);
    }

    [Theory]
    [InlineData("{}", "type")]
    [InlineData("[]", "body")]
    [InlineData("not json", "body")]
    [InlineData("", "body")]
    [InlineData("""{"type":"tv","tmdbId":1,"seasons":"all"}""", "type")]
    [InlineData("""{"type":"movie"}""", "tmdbId")]
    [InlineData("""{"type":"movie","tmdbId":"603"}""", "tmdbId")]
    [InlineData("""{"type":"movie","tmdbId":0}""", "tmdbId")]
    [InlineData("""{"type":"movie","tmdbId":1,"seasons":"all"}""", "seasons")]
    [InlineData("""{"type":"series","tmdbId":1}""", "seasons")]
    [InlineData("""{"type":"series","tmdbId":1,"seasons":[]}""", "seasons")]
    [InlineData("""{"type":"series","tmdbId":1,"seasons":[-1]}""", "seasons")]
    [InlineData("""{"type":"series","tmdbId":1,"seasons":["1"]}""", "seasons")]
    [InlineData("""{"type":"series","tmdbId":1,"seasons":"some"}""", "seasons")]
    public async Task AWrongBodyIsExplained(string body, string field)
    {
        await using var host = await CompanionHost.StartAsync();
        var error = await host.PostErrorAsync(
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"), 400, "invalid_request");
        Assert.Equal(field, (string?)error["details"]!["field"]);
    }

    [Fact]
    public async Task AHugeBodyIsRefused()
    {
        await using var host = await CompanionHost.StartAsync();
        await host.PostErrorAsync(
            new StringContent(new string(' ', 100_000), System.Text.Encoding.UTF8, "application/json"), 400, "invalid_request");
    }

    [Fact]
    public async Task ArrivalsStartWithNothing()
    {
        await using var host = await CompanionHost.StartAsync();
        var film = host.Seerr.AddTitle(Shows.OldFilm());
        host.Seerr.AddRequest(host.Sam, film, 2);
        host.Seerr.Arrive(film);
        var answer = await host.GetJsonAsync("/v1/arrivals");
        Assert.Empty(Items(answer));
        Assert.Equal("2026-12-28T11:59:50Z", (string?)answer["asOf"]);
    }

    [Fact]
    public async Task EveryArrivalIsToldAndKeepsItsKey()
    {
        await using var host = await CompanionHost.StartAsync();
        var film = host.Seerr.AddTitle(Shows.OldFilm());
        var other = host.Seerr.AddTitle(Shows.OldFilm(604, "Another"));
        host.Seerr.AddRequest(host.Sam, film, 2);
        host.Seerr.AddRequest(host.Alex, other, 2);
        var since = (string?)(await host.GetJsonAsync("/v1/arrivals"))["asOf"];

        var keys = new List<string?>();
        for (var minute = 0; minute < 10; minute++)
        {
            if (minute == 3)
            {
                host.Seerr.Arrive(film);
                host.Seerr.Arrive(other);
            }

            var answer = await host.GetJsonAsync($"/v1/arrivals?since={since}");
            keys.AddRange(Items(answer).Select(i => (string?)i["key"]));
            since = (string?)answer["asOf"];
            host.Time.Advance(TimeSpan.FromSeconds(20));
        }

        // Only Sam's own, at least once, and always under the same key.
        Assert.NotEmpty(keys);
        Assert.Equal(["42"], keys.Distinct());
        Assert.Empty(Items(await host.GetJsonAsync($"/v1/arrivals?since={since}")));
    }

    [Fact]
    public async Task SeasonsOfOneScanArriveTogetherAndTheRestLater()
    {
        await using var host = await CompanionHost.StartAsync();
        var show = host.Seerr.AddTitle(Shows.Series());
        var id = host.Seerr.AddRequest(host.Sam, show, 2, false, 1, 2, 3).Id;
        host.Time.Advance(TimeSpan.FromHours(1));
        host.Seerr.ArriveSeason(show, 1, 5);
        host.Time.Advance(TimeSpan.FromSeconds(2));
        host.Seerr.ArriveSeason(show, 2, 5);
        host.Seerr.ArriveSeason(show, 3, 4);
        host.Library.Add(show, null, (1, 10), (2, 10), (3, 5));

        var items = Items(await host.GetJsonAsync("/v1/arrivals?since=2026-12-28T12:30:00Z"));
        Assert.Equal([$"{id}-1-2", $"{id}-3-first"], items.Select(i => (string?)i["key"]));
        Assert.Equal([true, false], items.Select(i => (bool)i["complete"]!));
        Assert.Equal("[1,2]", items[0]["seasons"]!.ToJsonString());
        Assert.NotNull(items[0]["jellyfinItemId"]);
        Assert.Equal("Running Show", (string?)items[0]["title"]);

        host.Time.Advance(TimeSpan.FromHours(1));
        host.Seerr.ArriveSeason(show, 3, 5);
        items = Items(await host.GetJsonAsync("/v1/arrivals?since=2026-12-28T13:30:00Z"));
        Assert.Equal([$"{id}-3"], items.Select(i => (string?)i["key"]));
        Assert.True((bool)items[0]["complete"]!);
    }

    [Fact]
    public async Task ArrivalsWorkWithASeerrThatDoesNotKeepTimes()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Seerr.Version = new(3, 1, 0);
        var film = host.Seerr.AddTitle(Shows.OldFilm());
        var show = host.Seerr.AddTitle(Shows.Series());
        host.Seerr.AddRequest(host.Sam, film, 2);
        var first = host.Seerr.AddRequest(host.Sam, show, 2, false, 1).Id;
        host.Time.Advance(TimeSpan.FromHours(1));
        host.Seerr.Arrive(film);
        host.Seerr.ArriveSeason(show, 1, 5);
        var items = Items(await host.GetJsonAsync("/v1/arrivals?since=2026-12-28T12:30:00Z"));
        Assert.Equal(["42", $"{first}-1"], items.Select(i => (string?)i["key"]));
        Assert.Equal("2026-12-28T13:00:00Z", (string?)Items(await host.GetJsonAsync("/v1/requests"))[1]["availableAt"]);

        // Months later another season: the first one must not arrive again.
        host.Time.Advance(TimeSpan.FromDays(60));
        var second = host.Seerr.AddRequest(host.Sam, show, 2, false, 2).Id;
        host.Time.Advance(TimeSpan.FromHours(1));
        host.Seerr.ArriveSeason(show, 2, 5);
        items = Items(await host.GetJsonAsync("/v1/arrivals?since=2027-02-26T00:00:00Z"));
        Assert.Equal([$"{second}-2"], items.Select(i => (string?)i["key"]));
    }

    [Fact]
    public async Task ArrivalsGoBackNinetyDaysAtMost()
    {
        await using var host = await CompanionHost.StartAsync();
        var film = host.Seerr.AddTitle(Shows.OldFilm());
        host.Seerr.AddRequest(host.Sam, film, 2);
        host.Seerr.Arrive(film);
        host.Time.Advance(TimeSpan.FromDays(80));
        Assert.Single(Items(await host.GetJsonAsync("/v1/arrivals?since=2020-01-01T00:00:00Z")));
        host.Time.Advance(TimeSpan.FromDays(11));
        Assert.Empty(Items(await host.GetJsonAsync("/v1/arrivals?since=2020-01-01T00:00:00Z")));
    }
}
