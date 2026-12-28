using System.Reflection;
using FoyarrCompanion.Contract;
using FoyarrCompanion.Seerr;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FoyarrCompanion.Core;

/// <summary>What the plugin can do right now. Answers at once and looks after Seerr in the background.</summary>
public sealed class Capabilities : IHostedService
{
    public const string Name = "Foyarr Companion";

    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(5);

    /// <summary>The app asks again after an error; then it should hear soon that Seerr is back.</summary>
    private static readonly TimeSpan FailureFreshFor = TimeSpan.FromSeconds(10);

    private readonly SeerrClient _seerr;
    private readonly SeerrStore _store;
    private readonly SeerrHealth _health;
    private readonly ISettingsSource _settings;
    private readonly TimeProvider _time;
    private readonly ILogger<Capabilities> _logger;
    private int _isChecking;
    private volatile bool _checkAgain;
    private long _checkedAt;
    private volatile SeerrPublicSettings? _lastSettings;

    public Capabilities(
        SeerrClient seerr, SeerrStore store, SeerrHealth health, ISettingsSource settings, TimeProvider time, ILogger<Capabilities> logger)
    {
        _seerr = seerr;
        _store = store;
        _health = health;
        _settings = settings;
        _time = time;
        _logger = logger;
        settings.Changed += () =>
        {
            health.Reset();
            _lastSettings = null;
            CheckInBackground();
        };
    }

    public static string Version { get; } =
        typeof(Capabilities).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public CapabilitiesAnswer Get()
    {
        if (_settings.Current.Seerr is null)
        {
            return Answer([], SeerrState.NotConfigured);
        }

        var (state, at) = _health.Last;
        var now = _time.GetUtcNow();
        if (at is null
            || now.UtcTicks - Interlocked.Read(ref _checkedAt) >= FreshFor.Ticks
            || (state != SeerrState.Ok && now - at >= FailureFreshFor))
        {
            CheckInBackground();
        }

        var features = new List<string> { "search", "titles", "requests", "arrivals", "discover", "trends" };

        // Not known yet: better a tile without its picture than an app that never asks for one.
        if (_lastSettings?.CacheImages != false)
        {
            features.Add("images");
        }

        return Answer(features, state);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        CheckInBackground();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static CapabilitiesAnswer Answer(IReadOnlyList<string> features, SeerrState state)
        => new(Name, Version, [1], features, new(state));

    private void CheckInBackground()
    {
        _checkAgain = true;
        if (Interlocked.CompareExchange(ref _isChecking, 1, 0) == 0)
        {
            _ = Task.Run(CheckAsync);
        }
    }

    private async Task CheckAsync()
    {
        try
        {
            while (_checkAgain)
            {
                _checkAgain = false;
                if (_settings.Current.Seerr is null)
                {
                    continue;
                }

                Interlocked.Exchange(ref _checkedAt, _time.GetUtcNow().UtcTicks);
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                _lastSettings = await _store.GetSeerrSettingsAsync(limit.Token).ConfigureAwait(false);
                await _seerr.CheckKeyAsync(null, limit.Token).ConfigureAwait(false);
            }
        }
        catch (Exception e) when (e is SeerrException or OperationCanceledException)
        {
            // The state has been noted, and the change was logged there.
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Checking Seerr failed.");
        }
        finally
        {
            Volatile.Write(ref _isChecking, 0);
            if (_checkAgain)
            {
                CheckInBackground();
            }
        }
    }
}
