using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using FoyarrCompanion.FakeSeerr;
using Microsoft.AspNetCore.Http;

namespace FoyarrCompanion.ServerTests;

/// <summary>
/// A real Jellyfin in a throwaway container, with a small library, two people and the packaged plugin, installed
/// from a plugin repository just as an admin does it. Needs Docker and the name of an image:
/// COMPANION_TEST_JELLYFIN=jellyfin/jellyfin:12.4. The zip comes from "tools/release.py package --out dist".
/// </summary>
public sealed class JellyfinServer : IAsyncLifetime
{
    /// <summary>Under this name the container reaches the test's fake Seerr.</summary>
    private const string SeerrHost = "seerr.example.com";

    private const string Password = "only-for-this-test";
    private static readonly string? Image = Environment.GetEnvironmentVariable("COMPANION_TEST_JELLYFIN");

    private readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(60),
    };

    private readonly string _folder = Directory.CreateTempSubdirectory("companion-").FullName;
    private string? _container;
    private int _seerrPort;

    public static bool IsPossible => !string.IsNullOrEmpty(Image);

    public Uri Address { get; private set; } = null!;

    public FakeSeerrServer Seerr { get; private set; } = null!;

    public string AdminToken { get; private set; } = null!;

    public string SamToken { get; private set; } = null!;

    public Guid SamId { get; private set; }

    public string PluginVersion { get; private set; } = null!;

    public string SeerrAddress => $"http://{SeerrHost}:{_seerrPort}";

    /// <summary>What Jellyfin answered for the plugin's address before the plugin was there.</summary>
    public (HttpStatusCode Status, string Body) BeforeInstalling { get; private set; }

    public async ValueTask InitializeAsync()
    {
        if (!IsPossible)
        {
            return;
        }

        Seerr = await FakeSeerrServer.StartAsync(url: "http://0.0.0.0:0");
        _seerrPort = Seerr.Address.Port;
        Seerr.AddUser(null, permissions: 2);
        await StartContainerAsync();
        await SetUpAsync();
        await AddLibrariesAsync();
        await InstallPluginAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        if (_container is not null)
        {
            await DockerAsync("rm", "--force", "--volumes", _container);
        }

        if (Seerr is not null)
        {
            await Seerr.DisposeAsync();
        }

        Directory.Delete(_folder, recursive: true);
    }

    public async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpMethod method, string path, string? token, object? body = null)
    {
        using var response = await SendRawAsync(method, path, token, body);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    public async Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string path, string? token, object? body = null)
    {
        using var request = new HttpRequestMessage(method, new Uri(Address, path));
        request.Headers.TryAddWithoutValidation(
            "Authorization",
            "MediaBrowser Client=\"Test\", Device=\"Test\", DeviceId=\"companion-test\", Version=\"1\"" + (token is null ? string.Empty : $", Token=\"{token}\""));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await _http.SendAsync(request);
    }

    public async Task<JsonNode> GetJsonAsync(string path, string token, HttpStatusCode expected = HttpStatusCode.OK)
        => Parse(await SendAsync(HttpMethod.Get, path, token), expected, path);

    public async Task<JsonNode> PostJsonAsync(string path, string token, object body, HttpStatusCode expected = HttpStatusCode.OK)
        => Parse(await SendAsync(HttpMethod.Post, path, token, body), expected, path);

    public async Task RestartAsync()
    {
        var before = await StartedAtAsync();
        await PostAsync("System/Restart", AdminToken, null);
        await WaitAsync("Jellyfin to restart", async () => await StartedAtAsync() is var now && now > before);
        await WaitUntilReadyAsync();
    }

    public async Task<string> LogAsync() => await DockerAsync("logs", _container!);

    public Task<string> ReadFileAsync(string path) => DockerAsync("exec", _container!, "cat", path);

    public async Task PostAsync(string path, string? token, object? body)
    {
        var (status, answer) = await SendAsync(HttpMethod.Post, path, token, body);
        Assert.True((int)status is >= 200 and < 300, $"{path}: {(int)status} {answer}");
    }

    private static JsonNode Parse((HttpStatusCode Status, string Body) answer, HttpStatusCode expected, string path)
    {
        Assert.True(answer.Status == expected, $"{path}: {(int)answer.Status} instead of {(int)expected}: {answer.Body}");
        return JsonNode.Parse(answer.Body)!;
    }

    private static async Task WaitAsync(string what, Func<Task<bool>> isDone)
    {
        var waited = Stopwatch.StartNew();
        while (waited.Elapsed < TimeSpan.FromSeconds(120))
        {
            try
            {
                if (await isDone())
                {
                    return;
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
            {
                // Not up yet.
            }

            await Task.Delay(250);
        }

        throw new TimeoutException("Waited in vain for " + what);
    }

    private static async Task<string> DockerAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return process.ExitCode == 0
            ? (await output + (arguments[0] == "logs" ? await errors : string.Empty)).Trim()
            : throw new InvalidOperationException($"docker {arguments[0]}: {await errors}");
    }

    private async Task<DateTimeOffset> StartedAtAsync()
    {
        // Jellyfin writes this line each time it starts, also when it restarts itself inside the container.
        var log = await LogAsync();
        return new DateTimeOffset(log.Split("Startup complete").Length, TimeSpan.Zero);
    }

    private async Task StartContainerAsync()
    {
        void AddFile(string path)
        {
            var file = Path.Combine(_folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "not really a video");
        }

        AddFile("films/The Matrix (1999) [tmdbid-603]/The Matrix (1999) [tmdbid-603].mkv");
        AddFile("hidden/Only For Admins (2001) [tmdbid-900]/Only For Admins (2001) [tmdbid-900].mkv");
        foreach (var (season, episode) in new[] { (1, "E01"), (1, "E02"), (1, "E03"), (2, "E01-E02") })
        {
            AddFile($"series/Running Show (2024) [tmdbid-1399]/Season {season:00}/Running Show S{season:00}{episode}.mkv");
        }

        _container = await DockerAsync(
            "create",
            "--publish", "127.0.0.1::8096",
            "--add-host", $"{SeerrHost}:host-gateway",
            Image!);
        await DockerAsync("cp", _folder, _container + ":/media-test");
        await DockerAsync("start", _container);
        Address = new Uri($"http://{(await DockerAsync("port", _container, "8096/tcp")).Split('\n')[0]}/");
        await WaitUntilReadyAsync();
    }

    private Task WaitUntilReadyAsync() => WaitAsync("Jellyfin to answer", async () =>
    {
        var (status, body) = await SendAsync(HttpMethod.Get, "System/Info/Public", null);
        return status == HttpStatusCode.OK
            && (string?)JsonNode.Parse(body)!["ProductName"] == "Jellyfin Server"
            && (await SendAsync(HttpMethod.Get, "health", null)).Body == "Healthy";
    });

    private async Task SetUpAsync()
    {
        await WaitAsync("the first user", async () => (await SendAsync(HttpMethod.Get, "Startup/User", null)).Status == HttpStatusCode.OK);
        await PostAsync("Startup/Configuration", null, new { UICulture = "en-US", MetadataCountryCode = "DE", PreferredMetadataLanguage = "de" });
        await PostAsync("Startup/User", null, new { Name = "admin", Password });
        await PostAsync("Startup/Complete", null, null);
        (AdminToken, _) = await SignInAsync("admin");
        await PostAsync("Users/New", AdminToken, new { Name = "sam", Password });
        (SamToken, SamId) = await SignInAsync("sam");
        Seerr.AddUser(SamId);
    }

    private async Task<(string Token, Guid Id)> SignInAsync(string name)
    {
        var answer = await PostJsonAsync("Users/AuthenticateByName", null!, new { Username = name, Pw = Password });
        return ((string)answer["AccessToken"]!, Guid.Parse((string)answer["User"]!["Id"]!));
    }

    private async Task AddLibrariesAsync()
    {
        foreach (var (name, type) in new[] { ("films", "movies"), ("hidden", "movies"), ("series", "tvshows") })
        {
            await PostAsync($"Library/VirtualFolders?name={name}&collectionType={type}&refreshLibrary=false", AdminToken, new
            {
                LibraryOptions = new
                {
                    PathInfos = new[] { new { Path = "/media-test/" + name } },
                    TypeOptions = new[] { "Movie", "Series", "Season", "Episode" }.Select(t => new
                    {
                        Type = t,
                        MetadataFetchers = Array.Empty<string>(),
                        ImageFetchers = Array.Empty<string>(),
                    }),
                },
            });
        }

        await PostAsync("Library/Refresh", AdminToken, null);
        await WaitAsync("the library", async () =>
        {
            var items = await GetJsonAsync("Items?recursive=true&includeItemTypes=Movie,Episode", AdminToken);
            return (int)items["TotalRecordCount"]! == 6;
        });

        var folders = await GetJsonAsync("Library/VirtualFolders", AdminToken);
        var visible = folders.AsArray().Where(f => (string?)f!["Name"] != "hidden").Select(f => (string?)f!["ItemId"]).ToArray();
        var policy = (await GetJsonAsync($"Users/{SamId:N}", AdminToken))["Policy"]!.AsObject();
        policy["EnableAllFolders"] = false;
        policy["EnabledFolders"] = JsonSerializer.SerializeToNode(visible);
        await PostAsync($"Users/{SamId:N}/Policy", AdminToken, policy);
    }

    private async Task InstallPluginAsync()
    {
        BeforeInstalling = await SendAsync(HttpMethod.Get, "FoyarrCompanion/capabilities", SamToken);

        var package = Environment.GetEnvironmentVariable("COMPANION_TEST_PACKAGE") ?? Path.Combine(Root(), "dist");
        var zip = Directory.GetFiles(package, "*.zip").Single();
        var entry = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(package, "manifest-entry.json")))!;
        entry["sourceUrl"] = $"{SeerrAddress}/plugin/{Path.GetFileName(zip)}";
        PluginVersion = (string)entry["version"]!;
        var manifest = new JsonArray(new JsonObject
        {
            ["guid"] = "6a1f1c0e-5d5b-4b7e-9d0a-3c1f7e2b8a46",
            ["name"] = "Foyarr Companion",
            ["overview"] = "Test",
            ["description"] = "Test",
            ["owner"] = "Test",
            ["category"] = "General",
            ["versions"] = new JsonArray(entry),
        }).ToJsonString();
        Seerr.Trouble = context => context.Request.Path.Value switch
        {
            "/plugin/manifest.json" => Results.Text(manifest, "application/json"),
            { } path when path.StartsWith("/plugin/", StringComparison.Ordinal) => Results.File(zip, "application/zip"),
            _ => null,
        };

        await PostAsync("Repositories", AdminToken, new[] { new { Name = "Foyarr", Url = SeerrAddress + "/plugin/manifest.json", Enabled = true } });
        await PostAsync("Packages/Installed/Foyarr%20Companion", AdminToken, null);
        await WaitAsync("the plugin to be installed", async () => (await LogAsync()).Contains("Plugin installed: Foyarr Companion", StringComparison.Ordinal));
        await RestartAsync();
    }

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FoyarrCompanion.slnx")))
        {
            directory = directory.Parent;
        }

        return directory!.FullName;
    }
}
