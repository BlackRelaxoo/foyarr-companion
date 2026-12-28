namespace FoyarrCompanion.Core;

public sealed record Cached<T>(T Value, DateTimeOffset LoadedAt);

/// <summary>
/// A small cache for answers of Seerr. Callers say how old an answer may be; people asking for the same thing
/// at the same time share one call. Failures are never kept.
/// </summary>
public sealed class AsyncCache<TKey, TValue>(TimeProvider time, int capacity)
    where TKey : notnull
{
    /// <summary>A shared call goes on when the person who started it leaves, but not for ever.</summary>
    private static readonly TimeSpan LongestLoad = TimeSpan.FromSeconds(30);

    private readonly Lock _lock = new();
    private readonly Dictionary<TKey, Cached<TValue>> _values = [];
    private readonly Dictionary<TKey, Task<Cached<TValue>>> _loading = [];

    /// <param name="ifFailed">If loading fails, an answer up to this old is still good enough.</param>
    public async Task<Cached<TValue>> GetAsync(
        TKey key,
        TimeSpan maxAge,
        Func<CancellationToken, Task<TValue>> load,
        CancellationToken cancellationToken,
        TimeSpan? ifFailed = null)
    {
        Cached<TValue>? old;
        Task<Cached<TValue>>? loading;
        TaskCompletionSource<Cached<TValue>>? mine = null;
        lock (_lock)
        {
            if (_values.TryGetValue(key, out old) && maxAge > TimeSpan.Zero && Age(old) < maxAge)
            {
                return old;
            }

            // "Not older than now" must not join a call that began before.
            if (maxAge <= TimeSpan.Zero || !_loading.TryGetValue(key, out loading))
            {
                mine = new(TaskCreationOptions.RunContinuationsAsynchronously);
                loading = mine.Task;
                _loading[key] = loading;
            }
        }

        if (mine is not null)
        {
            _ = LoadAsync(key, mine, load);
        }

        try
        {
            return await loading.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (old is not null && ifFailed is not null && Age(old) < ifFailed && !cancellationToken.IsCancellationRequested)
        {
            return old;
        }
    }

    public void Remove(TKey key)
    {
        lock (_lock)
        {
            _values.Remove(key);
            _loading.Remove(key);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _values.Clear();
            _loading.Clear();
        }
    }

    private TimeSpan Age(Cached<TValue> cached) => time.GetUtcNow() - cached.LoadedAt;

    private async Task LoadAsync(TKey key, TaskCompletionSource<Cached<TValue>> result, Func<CancellationToken, Task<TValue>> load)
    {
        // So that nobody holds the lock or waits while the call is being prepared.
        await Task.Yield();
        try
        {
            using var limit = new CancellationTokenSource(LongestLoad);
            var startedAt = time.GetUtcNow();
            var cached = new Cached<TValue>(await load(limit.Token).ConfigureAwait(false), startedAt);
            lock (_lock)
            {
                // Removed or replaced in the meantime: what we have may be out of date already.
                if (_loading.TryGetValue(key, out var current) && current == result.Task)
                {
                    _loading.Remove(key);
                    _values[key] = cached;
                    MakeRoom();
                }
            }

            result.SetResult(cached);
        }
        catch (Exception e)
        {
            lock (_lock)
            {
                if (_loading.TryGetValue(key, out var current) && current == result.Task)
                {
                    _loading.Remove(key);
                }
            }

            result.SetException(e);

            // Everybody may have left; then nobody else looks at the exception.
            _ = result.Task.Exception;
        }
    }

    private void MakeRoom()
    {
        if (_values.Count <= capacity)
        {
            return;
        }

        foreach (var key in _values.OrderBy(v => v.Value.LoadedAt).Take(Math.Max(1, capacity / 10)).Select(v => v.Key).ToList())
        {
            _values.Remove(key);
        }
    }
}
