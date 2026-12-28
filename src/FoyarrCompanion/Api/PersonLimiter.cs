using System.Threading.RateLimiting;
using FoyarrCompanion.Contract;

namespace FoyarrCompanion.Api;

public sealed record PersonLimits
{
    public int CallsInABurst { get; init; } = 120;

    public int CallsPerSecond { get; init; } = 4;

    /// <summary>A page of rows shows many posters at once.</summary>
    public int ImagesInABurst { get; init; } = 800;

    public int ImagesPerSecond { get; init; } = 40;
}

/// <summary>So that one app gone wild cannot take the plugin away from everybody else.</summary>
public sealed class PersonLimiter(PersonLimits limits) : IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _calls = Create(limits.CallsInABurst, limits.CallsPerSecond);
    private readonly PartitionedRateLimiter<Guid> _images = Create(limits.ImagesInABurst, limits.ImagesPerSecond);

    /// <summary>Throws the answer for the app if this was one call too many.</summary>
    public void Count(Guid person, bool isImage)
    {
        using var lease = (isImage ? _images : _calls).AttemptAcquire(person);
        if (!lease.IsAcquired)
        {
            throw ApiException.TooMany(
                lease.TryGetMetadata(MetadataName.RetryAfter, out var after) ? after : TimeSpan.FromSeconds(1));
        }
    }

    public void Dispose()
    {
        _calls.Dispose();
        _images.Dispose();
    }

    private static PartitionedRateLimiter<Guid> Create(int burst, int perSecond)
        => PartitionedRateLimiter.Create<Guid, Guid>(person => RateLimitPartition.GetTokenBucketLimiter(
            person,
            _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = burst,
                TokensPerPeriod = perSecond,
                ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                QueueLimit = 0,
            }));
}
