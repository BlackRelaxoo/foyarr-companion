using System.Net;
using System.Text.Json.Nodes;
using FoyarrCompanion.FakeSeerr;

namespace FoyarrCompanion.ServerTests;

/// <summary>
/// The packaged plugin in a real Jellyfin. One test, step by step, because each step needs the one before and
/// Jellyfin takes a while to start. Seerr is still the fake one.
/// </summary>
public class JellyfinTests(JellyfinServer jellyfin) : IClassFixture<JellyfinServer>
{
    private const string Plugin = "Plugins/6a1f1c0e-5d5b-4b7e-9d0a-3c1f7e2b8a46";

    private static void Step(string name) => TestContext.Current.SendDiagnosticMessage(name);

    [Fact]
    public async Task ThePluginWorksInJellyfin()
    {
        Assert.SkipUnless(JellyfinServer.IsPossible, "Set COMPANION_TEST_JELLYFIN to a Jellyfin image to run this.");
        var seerr = jellyfin.Seerr;
        var (admin, sam) = (jellyfin.AdminToken, jellyfin.SamToken);

        Step("The app recognises a missing plugin by a 404 without an answer of ours");
        Assert.Equal(HttpStatusCode.NotFound, jellyfin.BeforeInstalling.Status);
        Assert.DoesNotContain("Foyarr", jellyfin.BeforeInstalling.Body, StringComparison.Ordinal);

        Step("Jellyfin has loaded the version of the package");
        var plugins = await jellyfin.GetJsonAsync("Plugins", admin);
        var plugin = plugins.AsArray().Single(p => (string?)p!["Name"] == "Foyarr Companion")!;
        Assert.Equal("Active", (string?)plugin["Status"]);
        Assert.Equal(jellyfin.PluginVersion, (string?)plugin["Version"]);

        Step("Nothing without signing in, and nothing while it is not set up");
        Assert.Equal(HttpStatusCode.Unauthorized, (await jellyfin.SendAsync(HttpMethod.Get, "FoyarrCompanion/capabilities", null)).Status);
        var capabilities = await jellyfin.GetJsonAsync("FoyarrCompanion/capabilities", sam);
        Assert.Equal("not_configured", (string?)capabilities["seerr"]!["status"]);

        Step("The settings page is there");
        var pages = await jellyfin.GetJsonAsync("web/ConfigurationPages", admin);
        Assert.Contains(pages.AsArray(), p => (string?)p!["Name"] == "Foyarr Companion");
        foreach (var page in new[] { "Foyarr%20Companion", "FoyarrCompanionSettings.js" })
        {
            var (status, body) = await jellyfin.SendAsync(HttpMethod.Get, "web/ConfigurationPage?name=" + page, null);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.NotEmpty(body);
        }

        Step("The connection test is for admins and does not save anything");
        var typed = new { address = jellyfin.SeerrAddress, apiKey = FakeSeerrServer.Key };
        Assert.Equal(HttpStatusCode.Forbidden, (await jellyfin.SendAsync(HttpMethod.Post, "FoyarrCompanion/settings/test", sam, typed)).Status);
        Assert.Equal("ok", (string?)(await jellyfin.PostJsonAsync("FoyarrCompanion/settings/test", admin, typed))["result"]);
        Assert.Equal(string.Empty, (string?)(await jellyfin.GetJsonAsync(Plugin + "/Configuration", admin))["SeerrAddress"]);

        Step("The key is saved and never comes back");
        var configuration = await jellyfin.GetJsonAsync(Plugin + "/Configuration", admin);
        configuration["SeerrAddress"] = jellyfin.SeerrAddress;
        configuration["NewSeerrApiKey"] = FakeSeerrServer.Key;
        await jellyfin.PostAsync(Plugin + "/Configuration", admin, configuration);
        var (_, saved) = await jellyfin.SendAsync(HttpMethod.Get, Plugin + "/Configuration", admin);
        Assert.DoesNotContain(FakeSeerrServer.Key, saved, StringComparison.Ordinal);
        Assert.True((bool)JsonNode.Parse(saved)!["HasSeerrApiKey"]!);
        Assert.Equal(HttpStatusCode.Forbidden, (await jellyfin.SendAsync(HttpMethod.Get, Plugin + "/Configuration", sam)).Status);

        Step("A wrong address is refused and changes nothing");
        configuration["SeerrAddress"] = "this is no address";
        var (refused, _) = await jellyfin.SendAsync(HttpMethod.Post, Plugin + "/Configuration", admin, configuration);
        Assert.InRange((int)refused, 400, 599);
        Assert.Equal(jellyfin.SeerrAddress, (string?)(await jellyfin.GetJsonAsync(Plugin + "/Configuration", admin))["SeerrAddress"]);

        Step("It survives a restart");
        await jellyfin.RestartAsync();
        Assert.Contains(FakeSeerrServer.Key, await jellyfin.ReadFileAsync("/config/plugins/configurations/FoyarrCompanion.xml"), StringComparison.Ordinal);
        for (var i = 0; i < 40 && (string?)capabilities["seerr"]!["status"] != "ok"; i++)
        {
            capabilities = await jellyfin.GetJsonAsync("FoyarrCompanion/capabilities", sam);
            await Task.Delay(250, TestContext.Current.CancellationToken);
        }

        Assert.Equal("ok", (string?)capabilities["seerr"]!["status"]);
        Assert.Equal(7, capabilities["features"]!.AsArray().Count);

        Step("Jellyfin's users are found in Seerr");
        Assert.True((bool)(await jellyfin.GetJsonAsync("FoyarrCompanion/v1/me", sam))["known"]!);
        Assert.False((bool)(await jellyfin.GetJsonAsync("FoyarrCompanion/v1/me", admin))["known"]!);

        Step("An API key is nobody");
        await jellyfin.PostAsync("Auth/Keys?app=Test", admin, null);
        var apiKey = (string)(await jellyfin.GetJsonAsync("Auth/Keys", admin))["Items"]![0]!["AccessToken"]!;
        var nobody = await jellyfin.GetJsonAsync("FoyarrCompanion/v1/me", apiKey, HttpStatusCode.Forbidden);
        Assert.Equal("no_user", (string?)nobody["error"]!["code"]);

        Step("The library: what is here, and what this person may see of it");
        var matrix = seerr.AddTitle(Film(603, "The Matrix"));
        var hidden = seerr.AddTitle(Film(900, "Only For Admins"));
        var missing = seerr.AddTitle(Film(901, "Not Here"));
        var show = seerr.AddTitle(new FakeTitle
        {
            Id = 1399,
            IsMovie = false,
            Title = "Running Show",
            Date = "2024-01-01",
            Seasons = [new(1, "2024-01-01", 3), new(2, "2025-01-01", 10)],
            LastAired = (2, 10),
        });
        seerr.Pages[1] = [hidden, matrix, null, show, missing];
        var found = (await jellyfin.GetJsonAsync("FoyarrCompanion/v1/search?query=anything", sam))["items"]!.AsArray();
        Assert.Equal(["available", "available", "partly_available", "none"], found.Select(i => (string?)i!["availability"]));
        Assert.Equal([false, true, true, false], found.Select(i => i!["jellyfinItemId"] is not null));
        var matrixId = (string?)found[1]!["jellyfinItemId"];
        Assert.StartsWith("The Matrix", (string?)(await jellyfin.GetJsonAsync($"Items/{matrixId}", sam))["Name"], StringComparison.Ordinal);
        var trends = await jellyfin.GetJsonAsync("FoyarrCompanion/v1/trends", sam);
        Assert.Equal([2, 3], trends["items"]!.AsArray().Select(i => (int)i!["rank"]!));

        Step("Episodes are counted, also two in one file");
        var seasons = (await jellyfin.GetJsonAsync("FoyarrCompanion/v1/titles/series/1399", sam))["seasons"]!.AsArray();
        Assert.Equal([3, 2], seasons.Select(s => (int)s!["episodes"]!["here"]!));
        Assert.Equal(["available", "partly_available"], seasons.Select(s => (string?)s!["state"]));

        Step("Requests count for the person");
        var request = await jellyfin.PostJsonAsync(
            "FoyarrCompanion/v1/requests", sam, new { type = "movie", tmdbId = 901 }, HttpStatusCode.Created);
        Assert.Equal("waiting", (string?)request["state"]);
        Assert.Equal(jellyfin.SamId, seerr.Requests.Single().By.JellyfinUserId);
        var again = await jellyfin.PostJsonAsync(
            "FoyarrCompanion/v1/requests", sam, new { type = "movie", tmdbId = 603 }, HttpStatusCode.Conflict);
        Assert.Equal("already_available", (string?)again["error"]!["code"]);
        Assert.Single((await jellyfin.GetJsonAsync("FoyarrCompanion/v1/requests", sam))["items"]!.AsArray());

        Step("Pictures");
        using (var image = await jellyfin.SendRawAsync(HttpMethod.Get, "FoyarrCompanion/v1/images/poster/a.jpg", sam))
        {
            Assert.Equal(HttpStatusCode.OK, image.StatusCode);
            Assert.Equal("image/jpeg", image.Content.Headers.ContentType?.MediaType);
            Assert.True(image.Headers.CacheControl?.Private);
        }

        Step("Jellyfin's own API description still works");
        Assert.Equal(HttpStatusCode.OK, (await jellyfin.SendAsync(HttpMethod.Get, "api-docs/openapi.json", null)).Status);

        Step("A Seerr that is away does not hurt");
        seerr.Trouble = _ => Microsoft.AspNetCore.Http.Results.StatusCode(503);
        var error = await jellyfin.GetJsonAsync("FoyarrCompanion/v1/search?query=something%20private", sam, HttpStatusCode.FailedDependency);
        Assert.Equal("seerr_unreachable", (string?)error["error"]!["code"]);
        Assert.Equal(HttpStatusCode.OK, (await jellyfin.SendAsync(HttpMethod.Get, "System/Info", sam)).Status);

        Step("The log says nothing it should not");
        var log = await jellyfin.LogAsync();
        Assert.Contains("Loaded plugin: Foyarr Companion", log, StringComparison.Ordinal);
        Assert.DoesNotContain(FakeSeerrServer.Key, log, StringComparison.Ordinal);
        Assert.DoesNotContain("private", log, StringComparison.Ordinal);
        Assert.DoesNotContain("Foyarr Companion could not answer", log, StringComparison.Ordinal);

        Step("Switched off, it is gone");
        await jellyfin.PostAsync($"{Plugin}/{jellyfin.PluginVersion}/Disable", admin, null);
        await jellyfin.RestartAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await jellyfin.SendAsync(HttpMethod.Get, "FoyarrCompanion/capabilities", sam)).Status);
    }

    private static FakeTitle Film(int id, string title) => new()
    {
        Id = id,
        IsMovie = true,
        Title = title,
        Date = "1999-03-31",
        Releases = [new("US", 4, "2009-01-01")],
    };
}
