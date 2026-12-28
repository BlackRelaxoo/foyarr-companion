using FoyarrCompanion.Seerr;

namespace FoyarrCompanion.Core;

public enum TestResult
{
    Ok,
    NoAddress,
    BadAddress,
    NoKey,
    Unreachable,
    NotSeerr,
    KeyRejected,
    NotSetUp,
    Error,
}

/// <param name="Reason">In English, for "unreachable": what went wrong.</param>
/// <param name="ImagesOff">Seerr's image cache is off, so the app gets no pictures.</param>
/// <param name="OtherServer">Seerr is connected to Plex or Emby and cannot know Jellyfin's users.</param>
/// <param name="TooOld">Older than the oldest Seerr that was looked at.</param>
public sealed record TestAnswer(
    TestResult Result, string? Version = null, string? Reason = null, bool ImagesOff = false, bool OtherServer = false, bool TooOld = false);

/// <summary>"Test connection" on the settings page.</summary>
public sealed class ConnectionTest(SeerrClient seerr, ISettingsSource settings)
{
    private static readonly Version OldestSeerr = new(3, 0);

    /// <param name="address">As typed; empty means the saved one.</param>
    /// <param name="key">As typed; empty means the saved one, which is only ever sent to the saved address.</param>
    public async Task<TestAnswer> RunAsync(string? address, string? key, CancellationToken cancellationToken)
    {
        var saved = settings.Current.Seerr;
        Uri target;
        if (string.IsNullOrWhiteSpace(address))
        {
            if (saved is null)
            {
                return new(TestResult.NoAddress);
            }

            target = saved.Address;
        }
        else if (!SeerrAddress.TryParse(address, out target))
        {
            return new(TestResult.BadAddress);
        }

        key = key?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            if (saved is null || saved.Address != target)
            {
                return new(TestResult.NoKey);
            }

            key = saved.ApiKey;
        }
        else if (!SeerrAddress.IsPossibleKey(key))
        {
            return new(TestResult.KeyRejected);
        }

        var connection = new SeerrConnection(target, key);
        string? version = null;
        try
        {
            // The first two need no key, so it is not sent to something that is not Seerr.
            var withoutKey = connection with { ApiKey = string.Empty };
            version = (await seerr.GetStatusAsync(withoutKey, cancellationToken).ConfigureAwait(false)).Version;
            if (string.IsNullOrWhiteSpace(version))
            {
                return new(TestResult.NotSeerr);
            }

            var seerrSettings = await seerr.GetPublicSettingsAsync(withoutKey, cancellationToken).ConfigureAwait(false);
            if (seerrSettings.Initialized == false)
            {
                return new(TestResult.NotSetUp, version);
            }

            await seerr.CheckKeyAsync(connection, cancellationToken).ConfigureAwait(false);
            return new(
                TestResult.Ok,
                version,
                ImagesOff: !seerrSettings.CacheImages,
                OtherServer: !seerrSettings.UsesJellyfin,
                TooOld: System.Version.TryParse(version.TrimStart('v').Split('-')[0], out var number) && number < OldestSeerr);
        }
        catch (SeerrException e)
        {
            return e.Failure switch
            {
                SeerrFailure.Unreachable => new(TestResult.Unreachable, version, e.Reason),

                // Something refuses before Seerr is asked for a key: a sign-in page in front of it, for example.
                SeerrFailure.KeyRejected when version is not null => new(TestResult.KeyRejected, version),
                SeerrFailure.KeyRejected or SeerrFailure.NotSeerr => new(TestResult.NotSeerr, version),
                _ => new(version is null && e.Status is 404 or 405 ? TestResult.NotSeerr : TestResult.Error, version, e.Reason),
            };
        }
    }
}
