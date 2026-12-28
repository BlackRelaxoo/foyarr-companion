using FoyarrCompanion.Contract;
using FoyarrCompanion.Seerr;

namespace FoyarrCompanion.Core;

public sealed class Images(SeerrClient seerr, SeerrStore store)
{
    private const string Path = "/FoyarrCompanion/v1/images/";

    private static readonly Dictionary<string, string> Sizes = new(StringComparer.Ordinal)
    {
        ["poster"] = "w300_and_h450_face",
        ["poster-large"] = "w600_and_h900_bestv2",
        ["backdrop"] = "w1280",
        ["backdrop-large"] = "w1920_and_h800_multi_faces",
        ["logo"] = "w92",
    };

    /// <summary>The path for the app, or <c>null</c> if there is no picture or Seerr keeps none.</summary>
    public static string? PathOf(string size, string? tmdbPath, SeerrPublicSettings settings)
    {
        var file = tmdbPath?.TrimStart('/');
        return settings.CacheImages && file is not null && InputPatterns.ImageFile().IsMatch(file) ? $"{Path}{size}/{file}" : null;
    }

    public async Task<SeerrImage> GetAsync(string size, string file, CancellationToken cancellationToken)
    {
        if (!Sizes.TryGetValue(size, out var tmdbSize) || !InputPatterns.ImageFile().IsMatch(file))
        {
            throw ApiException.ImageNotFound();
        }

        var settings = await store.GetSeerrSettingsAsync(cancellationToken).ConfigureAwait(false);
        return (settings.CacheImages ? await seerr.GetImageAsync(tmdbSize, file, cancellationToken).ConfigureAwait(false) : null)
            ?? throw ApiException.ImageNotFound();
    }
}
