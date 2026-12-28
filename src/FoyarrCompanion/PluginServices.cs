using FoyarrCompanion.Api;
using FoyarrCompanion.Core;
using FoyarrCompanion.Library;
using FoyarrCompanion.Seerr;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FoyarrCompanion;

/// <summary>Jellyfin calls this while it starts.</summary>
public sealed class PluginServices : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<ISettingsSource, PluginSettings>();
        serviceCollection.AddSingleton<ILibrary, JellyfinLibrary>();
        AddCompanion(serviceCollection);
    }

    /// <summary>Everything that does not depend on Jellyfin itself.</summary>
    public static void AddCompanion(IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new SeerrLimits());
        services.TryAddSingleton(new PersonLimits());
        services.AddHttpClient(SeerrClient.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(SeerrClient.CreateHandler)

            // These would write addresses with what somebody searched for into the log.
            .RemoveAllLoggers();
        services.AddSingleton<SeerrGate>();
        services.AddSingleton<SeerrHealth>();
        services.AddSingleton<SeerrClient>();
        services.AddSingleton<SeerrStore>();
        services.AddSingleton<People>();
        services.AddSingleton<Titles>();
        services.AddSingleton<Requests>();
        services.AddSingleton<Discover>();
        services.AddSingleton<Trends>();
        services.AddSingleton<Images>();
        services.AddSingleton<ConnectionTest>();
        services.AddSingleton<PersonLimiter>();
        services.AddSingleton<Capabilities>();
        services.AddHostedService(provider => provider.GetRequiredService<Capabilities>());
    }
}
