using System.Text.Json;
using System.Xml.Serialization;
using FoyarrCompanion.Core;
using Microsoft.Extensions.Time.Testing;

namespace FoyarrCompanion.Tests;

public class CoreTests
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    [Theory]
    [InlineData("http://seerr.example.com:5055", "http://seerr.example.com:5055/")]
    [InlineData(" seerr.example.com:5055/ ", "http://seerr.example.com:5055/")]
    [InlineData("https://example.com/seerr/api/v1/", "https://example.com/seerr/")]
    [InlineData("http://[fd00::1]:5055", "http://[fd00::1]:5055/")]
    public void AddressesAreTidied(string typed, string expected)
    {
        Assert.True(SeerrAddress.TryParse(typed, out var address));
        Assert.Equal(expected, address.AbsoluteUri);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://example.com")]
    [InlineData("http://sam:secret@example.com")]
    [InlineData("http://example.com/?key=1")]
    [InlineData("http://")]
    public void OtherThingsAreNoAddress(string? typed) => Assert.False(SeerrAddress.TryParse(typed, out _));

    [Fact]
    public async Task TheCacheKeepsAsLongAsTheCallerAllows()
    {
        var time = new FakeTimeProvider();
        var cache = new AsyncCache<string, int>(time, 10);
        var calls = 0;
        Task<int> Load(CancellationToken c) => Task.FromResult(++calls);
        var token = TestContext.Current.CancellationToken;

        Assert.Equal(1, (await cache.GetAsync("a", Minute, Load, token)).Value);
        time.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(1, (await cache.GetAsync("a", Minute, Load, token)).Value);
        Assert.Equal(2, (await cache.GetAsync("a", TimeSpan.FromSeconds(30), Load, token)).Value);
        Assert.Equal(3, (await cache.GetAsync("a", TimeSpan.Zero, Load, token)).Value);
        cache.Clear();
        Assert.Equal(4, (await cache.GetAsync("a", Minute, Load, token)).Value);
    }

    [Fact]
    public async Task PeopleAskingAtOnceShareOneCall()
    {
        var cache = new AsyncCache<string, int>(TimeProvider.System, 10);
        var calls = 0;
        var gate = new TaskCompletionSource();
        async Task<int> Load(CancellationToken c)
        {
            await gate.Task;
            return Interlocked.Increment(ref calls);
        }

        var token = TestContext.Current.CancellationToken;
        using var impatient = new CancellationTokenSource();
        var first = cache.GetAsync("a", Minute, Load, impatient.Token);
        var second = cache.GetAsync("a", Minute, Load, token);
        await impatient.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        gate.SetResult();
        Assert.Equal(1, (await second).Value);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task FailuresAreNotKeptAndAnOldAnswerCanStandIn()
    {
        var time = new FakeTimeProvider();
        var cache = new AsyncCache<string, int>(time, 10);
        var token = TestContext.Current.CancellationToken;
        Task<int> Fail(CancellationToken c) => throw new InvalidOperationException();

        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync("a", Minute, Fail, token));
        await cache.GetAsync("a", Minute, _ => Task.FromResult(7), token);
        time.Advance(TimeSpan.FromHours(1));
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetAsync("a", Minute, Fail, token));
        Assert.Equal(7, (await cache.GetAsync("a", Minute, Fail, token, ifFailed: TimeSpan.FromHours(2))).Value);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => cache.GetAsync("a", Minute, Fail, token, ifFailed: TimeSpan.FromMinutes(30)));
    }

    [Fact]
    public async Task WhatWasForgottenWhileLoadingIsNotKept()
    {
        var cache = new AsyncCache<string, int>(TimeProvider.System, 10);
        var token = TestContext.Current.CancellationToken;
        var gate = new TaskCompletionSource<int>();
        var old = cache.GetAsync("a", Minute, _ => gate.Task, token);
        cache.Remove("a");
        gate.SetResult(1);
        Assert.Equal(1, (await old).Value);
        Assert.Equal(2, (await cache.GetAsync("a", Minute, _ => Task.FromResult(2), token)).Value);
    }

    [Fact]
    public async Task TheCacheDoesNotGrowForEver()
    {
        var cache = new AsyncCache<int, int>(TimeProvider.System, 10);
        var calls = 0;
        for (var i = 0; i < 100; i++)
        {
            await cache.GetAsync(i, Minute, _ => Task.FromResult(++calls), TestContext.Current.CancellationToken);
        }

        await cache.GetAsync(0, Minute, _ => Task.FromResult(++calls), TestContext.Current.CancellationToken);
        Assert.Equal(101, calls);
    }

    [Fact]
    public void TheKeyIsSavedButNeverShown()
    {
        var saved = new PluginConfiguration { SeerrAddress = "http://seerr.example.com:5055", NewSeerrApiKey = " new-key " };
        saved.CompleteFrom(new());
        Assert.Equal("new-key", saved.SeerrApiKey);

        var json = JsonSerializer.Serialize(saved);
        Assert.DoesNotContain("new-key", json, StringComparison.Ordinal);
        Assert.Contains("\"HasSeerrApiKey\":true", json, StringComparison.Ordinal);

        var xml = new StringWriter();
        new XmlSerializer(typeof(PluginConfiguration)).Serialize(xml, saved);
        Assert.Contains("new-key", xml.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("NewSeerrApiKey", xml.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("new-key", saved.ToSettings().ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheSavedKeyStaysUnlessTheAddressChanges()
    {
        var saved = new PluginConfiguration { SeerrAddress = "http://seerr.example.com:5055", SeerrApiKey = "old-key" };

        // What the page sends: it does not know the key.
        var same = JsonSerializer.Deserialize<PluginConfiguration>(
            """{"SeerrAddress":"http://seerr.example.com:5055/","RowsCacheMinutes":9999,"SeerrApiKey":"smuggled"}""")!;
        same.CompleteFrom(saved);
        Assert.Equal("old-key", same.SeerrApiKey);
        Assert.Equal(60, same.RowsCacheMinutes);

        var other = new PluginConfiguration { SeerrAddress = "http://other.example.com:5055" };
        other.CompleteFrom(saved);
        Assert.Equal(string.Empty, other.SeerrApiKey);
        Assert.Null(other.ToSettings().Seerr);

        Assert.Throws<ArgumentException>(() => new PluginConfiguration { SeerrAddress = "no address at all" }.CompleteFrom(saved));
        Assert.Throws<ArgumentException>(
            () => new PluginConfiguration { SeerrAddress = saved.SeerrAddress, NewSeerrApiKey = "line\nbreak" }.CompleteFrom(saved));
    }
}
