using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using FoyarrCompanion.Api;
using FoyarrCompanion.Contract;
using FoyarrCompanion.Core;
using FoyarrCompanion.FakeSeerr;
using FoyarrCompanion.Seerr;
using Microsoft.AspNetCore.Http;

namespace FoyarrCompanion.Tests;

public class BasicsTests
{
    private static async Task<JsonNode> CapabilitiesUntilAsync(CompanionHost host, string status)
    {
        JsonNode answer;
        var waited = Stopwatch.StartNew();
        do
        {
            answer = await host.GetJsonAsync("/FoyarrCompanion/capabilities");
            if ((string?)answer["seerr"]!["status"] == status)
            {
                return answer;
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
        while (waited.Elapsed < TimeSpan.FromSeconds(10));

        Assert.Fail($"Still {answer.ToJsonString()} instead of {status}");
        return answer;
    }

    [Fact]
    public async Task CapabilitiesOfAWorkingPlugin()
    {
        await using var host = await CompanionHost.StartAsync();
        var answer = await CapabilitiesUntilAsync(host, "ok");
        Assert.Equal("Foyarr Companion", (string?)answer["name"]);
        Assert.Equal(File.ReadAllText(Repository.File("VERSION")).Trim(), (string?)answer["version"]);
        Assert.Equal("[1]", answer["apiVersions"]!.ToJsonString());
        Assert.Equal(
            ["search", "titles", "requests", "arrivals", "discover", "trends", "images"],
            answer["features"]!.AsArray().Select(f => (string?)f));
    }

    [Fact]
    public async Task CapabilitiesNeverWaitForSeerr()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Seerr.Delay = TimeSpan.FromSeconds(5);
        host.Settings.Current = host.Settings.Current with { };
        var waited = Stopwatch.StartNew();
        Assert.Equal("unknown", (string?)(await host.GetJsonAsync("/FoyarrCompanion/capabilities"))["seerr"]!["status"]);
        Assert.True(waited.Elapsed < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task CapabilitiesNoticeChanges()
    {
        await using var host = await CompanionHost.StartAsync();
        await CapabilitiesUntilAsync(host, "ok");
        host.Seerr.CacheImages = false;
        host.Seerr.Trouble = _ => Results.StatusCode(503);
        host.Time.Advance(TimeSpan.FromMinutes(6));
        var answer = await CapabilitiesUntilAsync(host, "unreachable");
        Assert.Equal(7, answer["features"]!.AsArray().Count);

        host.Seerr.Trouble = null;
        host.Time.Advance(TimeSpan.FromSeconds(11));
        answer = await CapabilitiesUntilAsync(host, "ok");
        host.Time.Advance(TimeSpan.FromMinutes(6));
        for (var i = 0; i < 100 && answer["features"]!.AsArray().Count == 7; i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
            answer = await host.GetJsonAsync("/FoyarrCompanion/capabilities");
        }

        Assert.DoesNotContain("images", answer["features"]!.AsArray().Select(f => (string?)f));
    }

    [Fact]
    public async Task WithoutSettingsThereIsNothing()
    {
        await using var host = await CompanionHost.StartAsync(configured: false);
        var answer = await host.GetJsonAsync("/FoyarrCompanion/capabilities");
        Assert.Equal("not_configured", (string?)answer["seerr"]!["status"]);
        Assert.Empty(answer["features"]!.AsArray());
        foreach (var path in new[] { "/v1/me", "/v1/search?query=x", "/v1/trends", "/v1/images/poster/a.jpg", "/v1/requests" })
        {
            await host.GetErrorAsync(path, 424, "seerr_not_configured");
        }

        host.Settings.Current = new() { Seerr = new(host.Seerr.Address, FakeSeerrServer.Key) };
        Assert.True((bool)(await host.GetJsonAsync("/v1/me"))["known"]!);
        await CapabilitiesUntilAsync(host, "ok");
    }

    [Fact]
    public async Task EverythingNeedsJellyfinsSignIn()
    {
        await using var host = await CompanionHost.StartAsync();
        foreach (var path in new[]
        {
            "/FoyarrCompanion/capabilities", "/v1/me", "/v1/search?query=x", "/v1/titles/movie/1", "/v1/requests", "/v1/arrivals",
            "/v1/discover/coming-soon", "/v1/discover/trending", "/v1/discover/services", "/v1/discover/service/8", "/v1/trends",
            "/v1/images/poster/a.jpg",
        })
        {
            using var answer = await host.SendAsync(HttpMethod.Get, path, token: null);
            Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        }

        using var post = await host.SendAsync(HttpMethod.Post, "/v1/requests", null, new { type = "movie", tmdbId = 1 });
        Assert.Equal(HttpStatusCode.Unauthorized, post.StatusCode);
        Assert.DoesNotContain(host.Seerr.Calls, c => c.ApiUser is not null);
    }

    [Fact]
    public async Task AnApiKeyIsNobody()
    {
        await using var host = await CompanionHost.StartAsync();
        foreach (var path in new[] { "/v1/me", "/v1/requests", "/v1/trends", "/v1/search?query=x" })
        {
            using var answer = await host.SendAsync(HttpMethod.Get, path, "api-key");
            Assert.Equal(HttpStatusCode.Forbidden, answer.StatusCode);
            Assert.Contains("\"no_user\"", await answer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("3.5.2")]
    [InlineData("3.0.0")]
    public async Task PeopleAreFoundByTheirJellyfinId(string version)
    {
        await using var host = await CompanionHost.StartAsync(Version.Parse(version));
        for (var i = 0; i < 150; i++)
        {
            host.Seerr.AddUser(Guid.NewGuid());
        }

        var late = Guid.NewGuid();
        host.Seerr.AddUser(late, permissions: 32 | 256);
        var me = await host.GetJsonAsync("/v1/me", late);
        Assert.True((bool)me["known"]!);
        Assert.Equal("""{"movie":true,"series":false}""", me["autoApproved"]!.ToJsonString());

        var stranger = await host.GetJsonAsync("/v1/me", CompanionHost.StrangerId);
        Assert.Equal(
            """{"known":false,"canRequest":null,"autoApproved":null,"wholeSeriesOnly":null,"quota":null}""", stranger.ToJsonString());
        foreach (var path in new[]
        {
            "/v1/search?query=x", "/v1/titles/movie/1", "/v1/requests", "/v1/arrivals", "/v1/discover/trending", "/v1/discover/services",
        })
        {
            await host.GetErrorAsync(path, 403, "user_unknown", CompanionHost.StrangerId);
        }

        await host.PostErrorAsync(new { type = "movie", tmdbId = 1 }, 403, "user_unknown", CompanionHost.StrangerId);
    }

    [Fact]
    public async Task SomebodyJustImportedIsKnownAMinuteLater()
    {
        await using var host = await CompanionHost.StartAsync();
        await host.GetErrorAsync("/v1/requests", 403, "user_unknown", CompanionHost.StrangerId);
        host.Seerr.AddUser(CompanionHost.StrangerId);
        host.Time.Advance(TimeSpan.FromSeconds(61));
        await host.GetJsonAsync("/v1/requests", CompanionHost.StrangerId);
    }

    [Fact]
    public async Task SomebodyDeletedInSeerrIsUnknownAtOnce()
    {
        await using var host = await CompanionHost.StartAsync();
        await host.GetJsonAsync("/v1/requests", CompanionHost.AlexId);
        host.Seerr.Users.RemoveAt(2);
        host.Time.Advance(TimeSpan.FromSeconds(31));
        await host.GetErrorAsync("/v1/requests", 403, "user_unknown", CompanionHost.AlexId);
        await CapabilitiesUntilAsync(host, "ok");
    }

    [Fact]
    public async Task AWrongKeyIsNamed()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Settings.Current = new() { Seerr = new(host.Seerr.Address, "wrong-key") };
        await host.GetErrorAsync("/v1/me", 424, "seerr_key_rejected");
        await host.GetErrorAsync("/v1/requests", 424, "seerr_key_rejected");
        await CapabilitiesUntilAsync(host, "key_rejected");
    }

    [Fact]
    public async Task AKeyChangedInSeerrIsNoticedForKnownPeople()
    {
        await using var host = await CompanionHost.StartAsync();
        await host.GetJsonAsync("/v1/requests");
        host.Seerr.Trouble = c => c.Request.Path.StartsWithSegments("/api/v1/user") || c.Request.Path.StartsWithSegments("/api/v1/auth")
            ? Results.Json(new { status = 403, error = "You do not have permission to access this endpoint" }, statusCode: 403)
            : null;
        host.Time.Advance(TimeSpan.FromSeconds(31));
        await host.GetErrorAsync("/v1/requests", 424, "seerr_key_rejected");
    }

    [Fact]
    public async Task ASeerrThatIsAwayIsLeftAloneForAMoment()
    {
        await using var host = await CompanionHost.StartAsync();
        await CapabilitiesUntilAsync(host, "ok");
        var address = host.Settings.Current.Seerr!;

        // Nothing listens on the discard port.
        host.Settings.Current = new() { Seerr = address with { Address = new("http://127.0.0.1:9/") } };
        for (var i = 0; i < 5; i++)
        {
            await host.GetErrorAsync("/v1/me", 424, "seerr_unreachable");
        }

        await CapabilitiesUntilAsync(host, "unreachable");
        Assert.Contains(host.Log, l => l.Contains("no connection", StringComparison.Ordinal));
        Assert.DoesNotContain(host.Log, l => l.Contains("127.0.0.1:9", StringComparison.Ordinal));

        // New settings count at once.
        host.Settings.Current = new() { Seerr = address };
        Assert.True((bool)(await host.GetJsonAsync("/v1/me"))["known"]!);
    }

    [Fact]
    public async Task ASlowSeerrIsGivenUpOn()
    {
        await using var host = await CompanionHost.StartAsync(limits: new() { Timeout = TimeSpan.FromMilliseconds(300) });
        await host.GetJsonAsync("/v1/me");
        host.Seerr.Delay = TimeSpan.FromSeconds(5);
        var waited = Stopwatch.StartNew();
        await host.GetErrorAsync("/v1/search?query=" + Uri.EscapeDataString(CompanionHost.SecretSearch), 424, "seerr_unreachable");
        Assert.True(waited.Elapsed < TimeSpan.FromSeconds(4));
    }

    [Fact]
    public async Task OtherErrorsOfSeerrAreErrorsOfSeerr()
    {
        await using var host = await CompanionHost.StartAsync();
        await host.GetJsonAsync("/v1/me");
        var search = "/v1/search?query=" + Uri.EscapeDataString(CompanionHost.SecretSearch);
        foreach (var trouble in new[]
        {
            Results.StatusCode(500),
            Results.Content("<html>Sign in</html>", "text/html"),
            Results.Redirect("https://login.example.com/"),
            Results.Content("{\"results\": 7}", "application/json"),
            Results.Content(string.Empty, "application/json"),
        })
        {
            host.Seerr.Trouble = _ => trouble;
            await host.GetErrorAsync(search, 424, "seerr_error");
        }

        // From a proxy in front of it.
        host.Seerr.Trouble = _ => Results.StatusCode(502);
        await host.GetErrorAsync(search, 424, "seerr_unreachable");
        host.Seerr.Trouble = null;
        await host.GetJsonAsync(search);
    }

    [Theory]
    [InlineData("/v1/search", "query")]
    [InlineData("/v1/search?query=%20", "query")]
    [InlineData("/v1/search?query=x&page=0", "page")]
    [InlineData("/v1/search?query=x&page=501", "page")]
    [InlineData("/v1/search?query=x&page=one", "page")]
    [InlineData("/v1/search?query=x&language=german", "language")]
    [InlineData("/v1/titles/film/1", "type")]
    [InlineData("/v1/titles/movie/abc", "tmdbId")]
    [InlineData("/v1/titles/movie/-1", "tmdbId")]
    [InlineData("/v1/titles/movie/1?region=de", "region")]
    [InlineData("/v1/requests?filter=mine", "filter")]
    [InlineData("/v1/requests?limit=51", "limit")]
    [InlineData("/v1/arrivals?since=yesterday", "since")]
    [InlineData("/v1/arrivals?since=2026-12-28", "since")]
    [InlineData("/v1/discover/coming-soon?type=all", "type")]
    [InlineData("/v1/discover/trending?type=tv", "type")]
    [InlineData("/v1/discover/service/x", "id")]
    [InlineData("/v1/discover/services?region=DE&region=US", "region")]
    [InlineData("/v1/trends?limit=0", "limit")]
    public async Task WrongParametersAreNamed(string path, string field)
    {
        await using var host = await CompanionHost.StartAsync();
        var error = await host.GetErrorAsync(path, 400, "invalid_request");
        Assert.Equal(field, (string?)error["details"]!["field"]);
    }

    [Fact]
    public async Task OnePersonCannotTakeThePluginFromTheOthers()
    {
        await using var host = await CompanionHost.StartAsync(personLimits: new() { CallsInABurst = 3, CallsPerSecond = 1 });
        for (var i = 0; i < 3; i++)
        {
            await host.GetJsonAsync("/FoyarrCompanion/capabilities");
        }

        using var answer = await host.GetAsync("/FoyarrCompanion/capabilities");
        Assert.Equal(HttpStatusCode.TooManyRequests, answer.StatusCode);
        Assert.InRange(int.Parse(answer.Headers.GetValues("Retry-After").Single()), 1, 5);
        await host.GetJsonAsync("/FoyarrCompanion/capabilities", CompanionHost.AlexId);
        using var image = await host.GetAsync("/v1/images/poster/a.jpg");
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
    }

    [Fact]
    public async Task ABugIsAnsweredWithoutDetails()
    {
        await using var host = await CompanionHost.StartAsync();
        host.Library.Language = null!;
        var error = await host.GetErrorAsync("/v1/search?query=x", 500, "internal_error");
        Assert.DoesNotContain("Exception", error.ToJsonString(), StringComparison.Ordinal);
        Assert.Contains(host.Log, l => l.StartsWith("Error FoyarrCompanion", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheConnectionTestIsForAdmins()
    {
        await using var host = await CompanionHost.StartAsync();
        using var answer = await host.SendAsync(
            HttpMethod.Post, "/FoyarrCompanion/settings/test", CompanionHost.SamId.ToString("N"), new { address = "", apiKey = "" });
        Assert.Equal(HttpStatusCode.Forbidden, answer.StatusCode);
    }

    [Fact]
    public async Task TheConnectionTestSaysWhatIsWrong()
    {
        await using var host = await CompanionHost.StartAsync();
        var address = host.Seerr.Address.ToString();
        async Task<JsonNode> TestAsync(string? typed, string? key)
        {
            using var answer = await host.SendAsync(
                HttpMethod.Post, "/FoyarrCompanion/settings/test", "admin:" + CompanionHost.SamId.ToString("N"), new { address = typed, apiKey = key });
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            return JsonNode.Parse(await answer.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        }

        async Task<string?> ResultAsync(string? typed, string? key) => (string?)(await TestAsync(typed, key))["result"];

        var good = await TestAsync(address, FakeSeerrServer.Key);
        Assert.Equal("ok", (string?)good["result"]);
        Assert.Equal("3.5.2", (string?)good["version"]);
        Assert.False((bool)good["imagesOff"]!);
        Assert.Equal("ok", await ResultAsync(null, null));
        Assert.Equal("ok", await ResultAsync(address, ""));
        Assert.Equal("key_rejected", await ResultAsync(address, "wrong"));
        Assert.Equal("key_rejected", await ResultAsync(address, "two words"));
        Assert.Equal("bad_address", await ResultAsync("not an address", "x"));

        // The saved key is not sent to any other address.
        Assert.Equal("no_key", await ResultAsync("http://other.example.com", ""));
        var away = await TestAsync("http://127.0.0.1:9", "x");
        Assert.Equal("unreachable", (string?)away["result"]);
        Assert.Equal("no connection", (string?)away["reason"]);

        // A failed test of another address says nothing about the saved one.
        await CapabilitiesUntilAsync(host, "ok");

        host.Seerr.CacheImages = false;
        host.Seerr.MediaServerType = 1;
        host.Seerr.Version = new(2, 7, 3);
        var odd = await TestAsync(address, FakeSeerrServer.Key);
        Assert.True((bool)odd["imagesOff"]! && (bool)odd["otherServer"]! && (bool)odd["tooOld"]!);
        host.Seerr.Initialized = false;
        Assert.Equal("not_set_up", await ResultAsync(address, FakeSeerrServer.Key));

        // Something else answers there: it does not get to see the key.
        host.Seerr.Calls.Clear();
        host.Seerr.Trouble = _ => Results.Content("<html></html>", "text/html");
        Assert.Equal("not_seerr", await ResultAsync(address, FakeSeerrServer.Key));
        Assert.All(host.Seerr.Calls, c => Assert.Null(c.ApiKey));
    }

    [Fact]
    public void EveryClientIsMadeWithoutRedirectsCookiesAndProxies()
    {
        using var handler = SeerrClient.CreateHandler();
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.False(handler.UseProxy);
    }
}

public static class Repository
{
    public static string File(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !System.IO.File.Exists(Path.Combine(directory.FullName, "FoyarrCompanion.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory!.FullName, name);
    }
}
