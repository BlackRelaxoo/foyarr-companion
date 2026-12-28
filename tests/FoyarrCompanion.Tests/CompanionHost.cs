using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using FoyarrCompanion.Api;
using FoyarrCompanion.Contract;
using FoyarrCompanion.Core;
using FoyarrCompanion.FakeSeerr;
using FoyarrCompanion.Library;
using FoyarrCompanion.Seerr;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace FoyarrCompanion.Tests;

/// <summary>The plugin's real endpoints and services, with a fake Seerr and in place of Jellyfin only its sign-in and library.</summary>
public sealed class CompanionHost : IAsyncDisposable
{
    public static readonly Guid SamId = new("11111111111111111111111111111111");
    public static readonly Guid AlexId = new("22222222222222222222222222222222");
    public static readonly Guid StrangerId = new("99999999999999999999999999999999");

    /// <summary>Searched for in tests; must never be in a log.</summary>
    public const string SecretSearch = "something private";

    private readonly WebApplication _app;
    private readonly LogCollector _log;

    private CompanionHost(WebApplication app, LogCollector log, FakeSeerrServer seerr, FakeTimeProvider time, FakeLibrary library, FakeSettings settings)
    {
        _app = app;
        _log = log;
        Seerr = seerr;
        Time = time;
        Library = library;
        Settings = settings;
        Address = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
    }

    public Uri Address { get; }

    public FakeSeerrServer Seerr { get; }

    public FakeTimeProvider Time { get; }

    public FakeLibrary Library { get; }

    public FakeSettings Settings { get; }

    public IReadOnlyCollection<string> Log => _log.Lines;

    /// <summary>The admin of Seerr, number 1. Nothing may ever count for them by accident.</summary>
    public FakeUser Admin => Seerr.Users[0];

    public FakeUser Sam => Seerr.Users[1];

    public FakeUser Alex => Seerr.Users[2];

    public static async Task<CompanionHost> StartAsync(
        Version? seerrVersion = null, SeerrLimits? limits = null, PersonLimits? personLimits = null, bool configured = true)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero));
        var seerr = await FakeSeerrServer.StartAsync(time);
        seerr.Version = seerrVersion ?? seerr.Version;
        seerr.AddUser(null, permissions: 2);
        seerr.AddUser(SamId);
        seerr.AddUser(AlexId);

        var library = new FakeLibrary();
        var settings = new FakeSettings
        {
            Current = new() { Seerr = configured ? new(seerr.Address, FakeSeerrServer.Key) : null },
        };
        var log = new LogCollector();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders().AddProvider(log).SetMinimumLevel(LogLevel.Trace);

        // ASP.NET itself writes the address of every request into the log at this level. Jellyfin turns that off.
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddSingleton(limits ?? new SeerrLimits());
        builder.Services.AddSingleton(personLimits ?? new PersonLimits());
        builder.Services.AddSingleton<ILibrary>(library);
        builder.Services.AddSingleton<ISettingsSource>(settings);
        PluginServices.AddCompanion(builder.Services);
        builder.Services
            .AddMvc()
            .ConfigureApplicationPartManager(parts => parts.ApplicationParts.Clear())
            .AddApplicationPart(typeof(Plugin).Assembly)

            // As Jellyfin sets it. The plugin's answers must not care.
            .AddJsonOptions(o => o.JsonSerializerOptions.PropertyNamingPolicy = null);
        builder.Services.AddAuthentication("Jellyfin").AddScheme<AuthenticationSchemeOptions, FakeSignIn>("Jellyfin", null);
        builder.Services.AddAuthorization(o => o.AddPolicy(Policies.RequiresElevation, p => p.RequireRole("Administrator")));
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();

        // The plugin looks at Seerr when it starts. Tests begin after that, so that they do not depend on who is faster.
        for (var i = 0; configured && i < 500 && app.Services.GetRequiredService<SeerrHealth>().Last.State != SeerrState.Ok; i++)
        {
            await Task.Delay(10);
        }

        return new CompanionHost(app, log, seerr, time, library, settings);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        await Seerr.DisposeAsync();

        // Whatever a test did: nothing secret in the log.
        foreach (var line in _log.Lines)
        {
            Assert.DoesNotContain(FakeSeerrServer.Key, line, StringComparison.Ordinal);
            Assert.DoesNotContain("@example.com", line, StringComparison.Ordinal);
            Assert.DoesNotContain(SecretSearch, Uri.UnescapeDataString(line), StringComparison.Ordinal);
        }

        // And people were never mixed up by a cookie.
        Assert.All(Seerr.Calls, call => Assert.Null(call.Cookie));
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? token, object? body = null)
    {
        using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { BaseAddress = Address };
        using var request = new HttpRequestMessage(method, path.StartsWith("/v1", StringComparison.Ordinal) ? "/FoyarrCompanion" + path : path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("MediaBrowser", $"Token=\"{token}\"");
        }

        if (body is not null)
        {
            request.Content = body as HttpContent ?? JsonContent.Create(body);
        }

        var response = await client.SendAsync(request);
        if (response.Content.Headers.ContentType?.MediaType == "application/json")
        {
            // Whatever a test did: nothing secret in an answer.
            var text = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(FakeSeerrServer.Key, text, StringComparison.Ordinal);
            Assert.DoesNotContain("@example.com", text, StringComparison.Ordinal);
            Assert.DoesNotContain(Seerr.Address.Authority, text, StringComparison.Ordinal);
        }

        return response;
    }

    public Task<HttpResponseMessage> GetAsync(string path, Guid? user = null)
        => SendAsync(HttpMethod.Get, path, (user ?? SamId).ToString("N"));

    public async Task<JsonNode> GetJsonAsync(string path, Guid? user = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await GetAsync(path, user);
        return await ReadAsync(response, expected);
    }

    public async Task<JsonNode> PostJsonAsync(string path, object body, Guid? user = null, HttpStatusCode expected = HttpStatusCode.Created)
    {
        using var response = await SendAsync(HttpMethod.Post, path, (user ?? SamId).ToString("N"), body);
        return await ReadAsync(response, expected);
    }

    /// <summary>Asks and expects this error of docs/API.md.</summary>
    public async Task<JsonNode> GetErrorAsync(string path, int status, string code, Guid? user = null)
        => CheckError(await GetJsonAsync(path, user, (HttpStatusCode)status), code);

    public async Task<JsonNode> PostErrorAsync(object body, int status, string code, Guid? user = null)
        => CheckError(await PostJsonAsync("/v1/requests", body, user, (HttpStatusCode)status), code);

    private static JsonNode CheckError(JsonNode answer, string code)
    {
        var error = answer["error"]!;
        Assert.Equal(code, (string?)error["code"]);
        Assert.False(string.IsNullOrEmpty((string?)error["message"]));
        Assert.True(error.AsObject().ContainsKey("details"));
        return error;
    }

    private static async Task<JsonNode> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(expected == response.StatusCode, $"{(int)response.StatusCode} instead of {(int)expected}: {text}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        return JsonNode.Parse(text)!;
    }

    private sealed class FakeSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var token = Request.Headers.Authorization.ToString().Split('"').ElementAtOrDefault(1);
            if (token is null)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            // The claims Jellyfin 12.4 sets in its CustomAuthenticationHandler.
            var isApiKey = token == "api-key";
            var identity = new ClaimsIdentity(
                [
                    new("Jellyfin-UserId", isApiKey ? Guid.Empty.ToString("N") : token.Replace("admin:", string.Empty)),
                    new("Jellyfin-IsApiKey", isApiKey.ToString()),
                    new(ClaimTypes.Role, isApiKey || token.StartsWith("admin:") ? "Administrator" : "User"),
                ],
                Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}

public sealed class FakeSettings : ISettingsSource
{
    private CompanionSettings _current = new();

    public event Action? Changed;

    public CompanionSettings Current
    {
        get => _current;
        set
        {
            _current = value;
            Changed?.Invoke();
        }
    }
}

public sealed class FakeLibrary : ILibrary
{
    private readonly Dictionary<TitleKey, (Guid Id, HashSet<Guid>? OnlyFor, Dictionary<int, int> Episodes)> _titles = [];

    public string Language { get; set; } = "en";

    public string Country { get; set; } = "US";

    public Guid Add(FakeTitle title, Guid[]? onlyFor = null, params (int Season, int Episodes)[] episodes)
    {
        var id = Guid.NewGuid();
        _titles[new(title.IsMovie ? TitleType.Movie : TitleType.Series, title.Id)] =
            (id, onlyFor?.ToHashSet(), episodes.ToDictionary(e => e.Season, e => e.Episodes));
        return id;
    }

    public IReadOnlyDictionary<TitleKey, Guid> Find(IReadOnlyCollection<LibraryTitle> titles, Guid? visibleTo)
        => titles
            .Select(t => t.Key)
            .Distinct()
            .Where(k => _titles.TryGetValue(k, out var t) && (visibleTo is null || t.OnlyFor?.Contains(visibleTo.Value) != false))
            .ToDictionary(k => k, k => _titles[k].Id);

    public IReadOnlyDictionary<int, int>? CountEpisodes(LibraryTitle series)
        => _titles.TryGetValue(series.Key, out var title) ? title.Episodes : null;
}

public sealed class LogCollector : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _lines = [];

    public IReadOnlyCollection<string> Lines => _lines;

    public ILogger CreateLogger(string categoryName) => new Collector(_lines, categoryName);

    public void Dispose()
    {
    }

    private sealed class Collector(ConcurrentQueue<string> lines, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {exception}");
    }
}
