using System.Globalization;
using System.Text.Json;
using FoyarrCompanion.Contract;
using FoyarrCompanion.Core;
using FoyarrCompanion.Library;
using Microsoft.AspNetCore.Http;

namespace FoyarrCompanion.Api;

/// <summary>
/// Reads and checks what the app sends. By hand, because a wrong value has to be answered with the error of
/// docs/API.md and not with that of ASP.NET.
/// </summary>
public static class Input
{
    private const int LongestBody = 16 * 1024;
    private const int MostSeasons = 100;
    private const int HighestSeason = 10000;

    public static string? Language(IQueryCollection query)
        => Text(query, "language") is not { } language ? null
            : InputPatterns.Language().IsMatch(language) ? language
            : throw ApiException.Invalid("language", "Expected a language such as de or de-DE.");

    public static string? Region(IQueryCollection query)
        => Text(query, "region") is not { } region ? null
            : InputPatterns.Region().IsMatch(region) ? region
            : throw ApiException.Invalid("region", "Expected a region such as DE.");

    public static int Number(IQueryCollection query, string name, int otherwise, int min, int max)
        => Text(query, name) is not { } text ? otherwise : Number(text, name, min, max);

    public static int Number(string? text, string name, int min, int max)
        => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= min && number <= max
            ? number
            : throw ApiException.Invalid(name, FormattableString.Invariant($"Expected a number from {min} to {max}."));

    public static TitleType Type(string? text, string field = "type") => text switch
    {
        "movie" => TitleType.Movie,
        "series" => TitleType.Series,
        _ => throw ApiException.Invalid(field, "Expected movie or series."),
    };

    public static TitleType TypeOrMovie(IQueryCollection query)
        => Text(query, "type") is { } type ? Type(type) : TitleType.Movie;

    /// <returns><c>null</c> for "all".</returns>
    public static TitleType? TypeOrAll(IQueryCollection query)
        => Text(query, "type") switch
        {
            null or "all" => null,
            "movie" => TitleType.Movie,
            "series" => TitleType.Series,
            _ => throw ApiException.Invalid("type", "Expected all, movie or series."),
        };

    public static TitleKey Title(string? type, string? tmdbId) => new(Type(type), Number(tmdbId, "tmdbId", 1, int.MaxValue));

    public static string Query(IQueryCollection query)
        => Text(query, "query")?.Trim() is { Length: > 0 and <= 200 } text
            ? text
            : throw ApiException.Invalid("query", "Expected 1 to 200 characters.");

    public static bool OnlyOpen(IQueryCollection query) => Text(query, "filter") switch
    {
        null or "all" => false,
        "open" => true,
        _ => throw ApiException.Invalid("filter", "Expected open or all."),
    };

    public static DateTimeOffset? Since(IQueryCollection query)
        => Text(query, "since") is not { } text ? null
            : text.Contains('T', StringComparison.Ordinal)
                && DateTimeOffset.TryParse(
                    text,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var since)
                ? since
                : throw ApiException.Invalid("since", "Expected a time such as 2026-12-28T09:00:00Z.");

    public static async Task<NewRequestInput> NewRequestAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        using var body = await BodyAsync(request, cancellationToken).ConfigureAwait(false);
        var root = body.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw ApiException.Invalid("body", "Expected a JSON object.");
        }

        var type = Type(root.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null);
        var tmdbId = root.TryGetProperty("tmdbId", out var i) && i.ValueKind == JsonValueKind.Number && i.TryGetInt32(out var id) && id > 0
            ? id
            : throw ApiException.Invalid("tmdbId", "Expected TMDB's number of the title.");
        var hasSeasons = root.TryGetProperty("seasons", out var seasons) && seasons.ValueKind != JsonValueKind.Null;
        if (type == TitleType.Movie)
        {
            return hasSeasons
                ? throw ApiException.Invalid("seasons", "A film has no seasons.")
                : new(new(type, tmdbId), false, []);
        }

        if (hasSeasons && seasons.ValueKind == JsonValueKind.String && seasons.GetString() == "all")
        {
            return new(new(type, tmdbId), true, []);
        }

        if (hasSeasons && seasons.ValueKind == JsonValueKind.Array && seasons.GetArrayLength() is > 0 and <= MostSeasons)
        {
            var numbers = seasons.EnumerateArray()
                .Select(s => s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var n) && n is >= 0 and <= HighestSeason ? n : -1)
                .ToList();
            if (!numbers.Contains(-1))
            {
                return new(new(type, tmdbId), false, numbers.Distinct().Order().ToList());
            }
        }

        throw ApiException.Invalid("seasons", "Expected \"all\" or a list of 1 to 100 season numbers.");
    }

    private static async Task<JsonDocument> BodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        // One byte more than allowed tells a body that is too long from one that just fits.
        var buffer = new byte[LongestBody + 1];
        var length = 0;
        int read;
        do
        {
            read = await request.Body.ReadAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
            length += read;
        }
        while (read > 0 && length < buffer.Length);

        try
        {
            return length > LongestBody
                ? throw ApiException.Invalid("body", "The body is too long.")
                : JsonDocument.Parse(buffer.AsMemory(0, length));
        }
        catch (JsonException)
        {
            throw ApiException.Invalid("body", "Expected JSON.");
        }
    }

    /// <summary>An empty parameter counts as missing.</summary>
    private static string? Text(IQueryCollection query, string name)
    {
        var values = query[name];
        return values.Count > 1 ? throw ApiException.Invalid(name, "Only one value is possible.")
            : string.IsNullOrEmpty(values) ? null
            : values.ToString();
    }
}
