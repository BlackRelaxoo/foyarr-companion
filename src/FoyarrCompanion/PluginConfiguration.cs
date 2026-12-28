using System.Text.Json.Serialization;
using System.Xml.Serialization;
using FoyarrCompanion.Core;
using MediaBrowser.Model.Plugins;

namespace FoyarrCompanion;

/// <summary>
/// What Jellyfin saves for the plugin (as XML) and what its dashboard reads and writes (as JSON). The key is only
/// in the XML: the page can send a new one, but never gets one back.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    public string SeerrAddress { get; set; } = string.Empty;

    [JsonIgnore]
    public string SeerrApiKey { get; set; } = string.Empty;

    /// <summary>Only from the page to the plugin: a new key, or nothing to keep the saved one.</summary>
    [XmlIgnore]
    public string? NewSeerrApiKey { get; set; }

    /// <summary>Only from the plugin to the page.</summary>
    public bool HasSeerrApiKey => !string.IsNullOrEmpty(SeerrApiKey);

    public int ProgressCacheSeconds { get; set; } = 30;

    public int SearchCacheMinutes { get; set; } = 5;

    public int RowsCacheMinutes { get; set; } = 60;

    public int TitlesCacheHours { get; set; } = 24;

    public int TrendsCacheHours { get; set; } = 24;

    /// <summary>Takes over the saved key where the page sent none, and brings everything else into its limits.</summary>
    public void CompleteFrom(PluginConfiguration saved)
    {
        SeerrAddress = Core.SeerrAddress.TryParse(SeerrAddress, out var address) ? address.AbsoluteUri.TrimEnd('/')
            : string.IsNullOrWhiteSpace(SeerrAddress) ? string.Empty
            : throw new ArgumentException("This is not an address of a web server.");

        var key = NewSeerrApiKey?.Trim();
        NewSeerrApiKey = null;
        if (!string.IsNullOrEmpty(key))
        {
            SeerrApiKey = Core.SeerrAddress.IsPossibleKey(key) ? key : throw new ArgumentException("This is not an API key.");
        }
        else
        {
            // The key belongs to the address it was saved with. With another address it could be sent to a stranger.
            var isSameSeerr = Core.SeerrAddress.TryParse(saved.SeerrAddress, out var before) && before == address;
            SeerrApiKey = isSameSeerr ? saved.SeerrApiKey : string.Empty;
        }

        ProgressCacheSeconds = Math.Clamp(ProgressCacheSeconds, 5, 30);
        SearchCacheMinutes = Math.Clamp(SearchCacheMinutes, 1, 60);
        RowsCacheMinutes = Math.Clamp(RowsCacheMinutes, 5, 60);
        TitlesCacheHours = Math.Clamp(TitlesCacheHours, 1, 168);
        TrendsCacheHours = Math.Clamp(TrendsCacheHours, 1, 24);
    }

    public CompanionSettings ToSettings()
        => new()
        {
            Seerr = Core.SeerrAddress.TryParse(SeerrAddress, out var address) && Core.SeerrAddress.IsPossibleKey(SeerrApiKey)
                ? new SeerrConnection(address, SeerrApiKey)
                : null,
            ProgressCache = TimeSpan.FromSeconds(Math.Clamp(ProgressCacheSeconds, 5, 30)),
            SearchCache = TimeSpan.FromMinutes(Math.Clamp(SearchCacheMinutes, 1, 60)),
            RowsCache = TimeSpan.FromMinutes(Math.Clamp(RowsCacheMinutes, 5, 60)),
            TitlesCache = TimeSpan.FromHours(Math.Clamp(TitlesCacheHours, 1, 168)),
            TrendsCache = TimeSpan.FromHours(Math.Clamp(TrendsCacheHours, 1, 24)),
        };
}
