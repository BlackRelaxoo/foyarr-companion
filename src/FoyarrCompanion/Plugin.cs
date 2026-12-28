using FoyarrCompanion.Core;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace FoyarrCompanion;

public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>Never changes: Jellyfin recognises the plugin by it.</summary>
    public static readonly Guid PluginId = new("6a1f1c0e-5d5b-4b7e-9d0a-3c1f7e2b8a46");

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    public static Plugin? Instance { get; private set; }

    public override Guid Id => PluginId;

    public override string Name => Capabilities.Name;

    public override string Description => "Lets the Foyarr TV app reach Seerr through Jellyfin.";

    public override void UpdateConfiguration(BasePluginConfiguration configuration)
    {
        ((PluginConfiguration)configuration).CompleteFrom(Configuration);
        base.UpdateConfiguration(configuration);
    }

    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new() { Name = Name, EmbeddedResourcePath = "FoyarrCompanion.Web.settings.html" },
        new() { Name = "FoyarrCompanionSettings.js", EmbeddedResourcePath = "FoyarrCompanion.Web.settings.js" },
    ];
}
