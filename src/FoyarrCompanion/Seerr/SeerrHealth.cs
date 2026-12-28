using FoyarrCompanion.Contract;
using Microsoft.Extensions.Logging;

namespace FoyarrCompanion.Seerr;

/// <summary>What the last calls said about Seerr, and whether to leave it alone for a moment.</summary>
public sealed class SeerrHealth(SeerrLimits limits, TimeProvider time, ILogger<SeerrHealth> logger)
{
    private readonly Lock _lock = new();
    private SeerrState _state = SeerrState.Unknown;
    private DateTimeOffset? _changedOrConfirmed;
    private DateTimeOffset _pausedUntil;
    private int _failuresInARow;

    public (SeerrState State, DateTimeOffset? At) Last
    {
        get
        {
            lock (_lock)
            {
                return (_state, _changedOrConfirmed);
            }
        }
    }

    /// <summary>Seerr was just out of reach several times: say so at once instead of letting everybody wait.</summary>
    public bool IsPaused
    {
        get
        {
            lock (_lock)
            {
                return time.GetUtcNow() < _pausedUntil;
            }
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            _state = SeerrState.Unknown;
            _changedOrConfirmed = null;
            _pausedUntil = default;
            _failuresInARow = 0;
        }
    }

    public void Answered() => Set(SeerrState.Ok, null);

    public void KeyRejected() => Set(SeerrState.KeyRejected, "it does not accept the API key");

    public void Unreachable(string reason) => Set(SeerrState.Unreachable, reason);

    private void Set(SeerrState state, string? reason)
    {
        bool changed;
        lock (_lock)
        {
            changed = _state != state;
            _state = state;
            _changedOrConfirmed = time.GetUtcNow();
            _failuresInARow = state == SeerrState.Unreachable ? _failuresInARow + 1 : 0;
            _pausedUntil = _failuresInARow >= limits.FailuresBeforePause ? time.GetUtcNow() + limits.Pause : default;
        }

        if (!changed)
        {
            return;
        }

        if (state == SeerrState.Ok)
        {
            logger.LogInformation("Seerr answers.");
        }
        else
        {
            logger.LogWarning("Seerr cannot be used right now: {Reason}.", reason);
        }
    }
}
