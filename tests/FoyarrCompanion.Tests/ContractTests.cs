using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FoyarrCompanion.Tests;

/// <summary>Compares the plugin's answers with the examples in docs/API.md: the same fields, no more and no fewer.</summary>
public partial class ContractTests
{
    private static readonly string Contract = File.ReadAllText(Repository.File("docs/API.md"));

    [GeneratedRegex("```json\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex JsonBlock();

    [GeneratedRegex(@"^\| (\d{3}) \| `([a-z_]+)` \|", RegexOptions.Multiline)]
    private static partial Regex ErrorRow();

    /// <summary>The first example after a heading that has this field.</summary>
    private static JsonNode Example(string heading, string field)
    {
        var start = Contract.IndexOf($"\n{heading}\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"docs/API.md has no \"{heading}\"");
        return JsonBlock().Matches(Contract[start..])
            .Select(m => JsonNode.Parse(m.Groups[1].Value)!)
            .First(n => n is JsonObject o && o.ContainsKey(field));
    }

    private static void SameFields(JsonNode? example, JsonNode? answer, string where)
    {
        switch (example, answer)
        {
            case (JsonObject e, JsonObject a):
                Assert.True(
                    e.Select(p => p.Key).Order().SequenceEqual(a.Select(p => p.Key).Order()),
                    $"{where}: [{string.Join(", ", a.Select(p => p.Key))}] instead of [{string.Join(", ", e.Select(p => p.Key))}]");
                foreach (var (key, value) in e)
                {
                    SameFields(value, a[key], $"{where}.{key}");
                }

                break;
            case (JsonArray { Count: > 0 } e, JsonArray a):
                Assert.All(a, item => SameFields(e[0], item, where + "[]"));
                break;
        }
    }

    [Fact]
    public async Task AnswersHaveTheFieldsOfTheExamples()
    {
        await using var host = await CompanionHost.StartAsync();
        var film = host.Seerr.AddTitle(Shows.OldFilm());
        var future = host.Seerr.AddTitle(Shows.FutureFilm());
        var show = host.Seerr.AddTitle(Shows.Series());
        host.Seerr.Pages[1] = [film, future, show];
        host.Sam.MovieQuotaLimit = 5;
        host.Seerr.AddRequest(host.Sam, show, 2, false, 3);
        host.Seerr.MediaOf(show).Downloads.Add(new("a", 100, 40, "downloading", "00:10:00", 3, 1));
        host.Seerr.AddRequest(host.Sam, future, 2);
        host.Library.Add(show, null, (3, 5));

        var list = Example("## Basics", "nextPage");
        var title = Example("## Titles in lists", "availability");
        var release = Example("### `release`", "kind");
        var download = Example("### `download`", "percent");
        var season = Example("### `seasons`", "episodes");
        var detail = title.DeepClone().AsObject();
        foreach (var (key, value) in Example("## One title in detail", "genres").AsObject())
        {
            detail[key] = value?.DeepClone();
        }

        var search = await host.GetJsonAsync("/v1/search?query=x");
        SameFields(list, search, "search");
        Assert.Equal(3, search["items"]!.AsArray().Count);
        Assert.All(search["items"]!.AsArray(), i => SameFields(title, i, "search item"));

        SameFields(Example("## Capabilities", "features"), await host.GetJsonAsync("/FoyarrCompanion/capabilities"), "capabilities");
        SameFields(Example("## Me", "known"), await host.GetJsonAsync("/v1/me"), "me");

        var movie = await host.GetJsonAsync("/v1/titles/movie/700");
        SameFields(detail, movie, "movie");
        SameFields(release, movie["release"], "release");
        var series = await host.GetJsonAsync("/v1/titles/series/1399");
        SameFields(detail, series, "series");
        SameFields(download, series["download"], "download");
        Assert.All(series["seasons"]!.AsArray(), s => SameFields(season, s, "season"));

        var requests = await host.GetJsonAsync("/v1/requests");
        SameFields(Example("## Your requests", "items"), requests, "requests");
        Assert.All(requests["items"]![1]!["seasons"]!.AsArray(), s => SameFields(season, s, "requested season"));

        host.Seerr.Arrive(future);
        var arrivals = await host.GetJsonAsync("/v1/arrivals?since=2026-12-28T00:00:00Z");
        SameFields(Example("## Arrivals", "asOf"), arrivals, "arrivals");

        SameFields(Example("### Streaming services", "region"), await host.GetJsonAsync("/v1/discover/services"), "services");
        var trends = await host.GetJsonAsync("/v1/trends");
        Assert.Single(trends["items"]!.AsArray());
        SameFields(Example("## Trends", "window"), trends, "trends");
        SameFields(Example("## Errors", "error"), await host.GetJsonAsync("/v1/search", null, System.Net.HttpStatusCode.BadRequest), "error");

        var created = await host.PostJsonAsync("/v1/requests", new { type = "movie", tmdbId = 603 });
        SameFields(Example("## Your requests", "items")["items"]![0], created, "new request");
    }

    [Fact]
    public void TheErrorsAreExactlyThoseOfTheContract()
    {
        var used = typeof(FoyarrCompanion.Contract.ApiException)
            .GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(m => m.ReturnType == typeof(FoyarrCompanion.Contract.ApiException))
            .Select(m => (FoyarrCompanion.Contract.ApiException)m.Invoke(null, m.GetParameters()
                .Select(p => p.ParameterType == typeof(string) ? "x" : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)
                .ToArray())!)
            .Select(e => $"{e.Status} {e.Code}")
            .Order(StringComparer.Ordinal);
        var written = ErrorRow().Matches(Contract)
            .Select(m => $"{m.Groups[1].Value} {m.Groups[2].Value}")
            .Order(StringComparer.Ordinal);
        Assert.Equal(written, used);
    }
}
