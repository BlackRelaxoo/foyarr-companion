using FoyarrCompanion.Core;

namespace FoyarrCompanion;

/// <summary>The settings as Jellyfin has them saved.</summary>
public sealed class PluginSettings : ISettingsSource
{
    private readonly Lock _lock = new();
    private PluginConfiguration? _from;
    private CompanionSettings _current = new();

    public PluginSettings()
    {
        // Jellyfin creates the plugin before anybody can ask for a service of it.
        if (Plugin.Instance is { } plugin)
        {
            plugin.ConfigurationChanged += (_, _) => Changed?.Invoke();
        }
    }

    public event Action? Changed;

    public CompanionSettings Current
    {
        get
        {
            var configuration = Plugin.Instance?.Configuration;
            lock (_lock)
            {
                if (!ReferenceEquals(configuration, _from))
                {
                    _from = configuration;
                    _current = configuration?.ToSettings() ?? new();
                }

                return _current;
            }
        }
    }
}
