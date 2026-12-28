using System.Threading.RateLimiting;

namespace FoyarrCompanion.Seerr;

public sealed record SeerrLimits
{
    /// <summary>For one call. The whole answer to the app has its own, longer limit.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);

    public int CallsAtOnce { get; init; } = 6;

    public int ImagesAtOnce { get; init; } = 8;

    public int CallsPerSecond { get; init; } = 15;

    public int CallsInABurst { get; init; } = 60;

    public int CallsWaiting { get; init; } = 200;

    /// <summary>After this many failures in a row the plugin stops asking for <see cref="Pause"/>.</summary>
    public int FailuresBeforePause { get; init; } = 3;

    public TimeSpan Pause { get; init; } = TimeSpan.FromSeconds(10);
}

/// <summary>Keeps the plugin from flooding Seerr: so many calls at once, and so many per second.</summary>
public sealed class SeerrGate : IDisposable
{
    private readonly ConcurrencyLimiter _calls;
    private readonly ConcurrencyLimiter _images;
    private readonly TokenBucketRateLimiter _rate;

    public SeerrGate(SeerrLimits limits)
    {
        _calls = AtOnce(limits.CallsAtOnce, limits.CallsWaiting);
        _images = AtOnce(limits.ImagesAtOnce, limits.CallsWaiting);
        _rate = new TokenBucketRateLimiter(new TokenBucketRateLimiterOptions
        {
            TokenLimit = limits.CallsInABurst,
            TokensPerPeriod = limits.CallsPerSecond,
            ReplenishmentPeriod = TimeSpan.FromSeconds(1),
            QueueLimit = limits.CallsWaiting,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
        });
    }

    public async Task<IDisposable> EnterAsync(string operation, CancellationToken cancellationToken)
    {
        using (var token = await _rate.AcquireAsync(1, cancellationToken).ConfigureAwait(false))
        {
            Check(token, operation);
        }

        return Check(await _calls.AcquireAsync(1, cancellationToken).ConfigureAwait(false), operation);
    }

    /// <summary>Images come from Seerr's own disk and cost it little, so they only count against each other.</summary>
    public async Task<IDisposable> EnterForImageAsync(CancellationToken cancellationToken)
        => Check(await _images.AcquireAsync(1, cancellationToken).ConfigureAwait(false), "image");

    public void Dispose()
    {
        _calls.Dispose();
        _images.Dispose();
        _rate.Dispose();
    }

    private static RateLimitLease Check(RateLimitLease lease, string operation)
    {
        if (lease.IsAcquired)
        {
            return lease;
        }

        lease.Dispose();
        throw new SeerrException(SeerrFailure.Busy, operation, "too many calls are waiting already");
    }

    private static ConcurrencyLimiter AtOnce(int limit, int waiting) => new(new ConcurrencyLimiterOptions
    {
        PermitLimit = limit,
        QueueLimit = waiting,
        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
    });
}
