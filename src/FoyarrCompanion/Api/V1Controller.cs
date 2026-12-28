using FoyarrCompanion.Contract;
using FoyarrCompanion.Core;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace FoyarrCompanion.Api;

/// <summary>Version 1 of docs/API.md.</summary>
[Route("FoyarrCompanion/v1")]
public sealed class V1Controller(People people, Titles titles, Requests requests, Discover discover, Trends trends, Images images)
    : CompanionController
{
    [HttpGet("me")]
    public Task<IActionResult> Me() => AnswerAsync(c => people.GetMeAsync(RequireUser(), c));

    [HttpGet("search")]
    public Task<IActionResult> Search() => AsPersonAsync((user, person, c) => discover.SearchAsync(
        Input.Query(Request.Query),
        Page(Discover.LastPage),
        Input.Language(Request.Query),
        user,
        person,
        c));

    [HttpGet("titles/{type}/{tmdbId}")]
    public Task<IActionResult> Title(string type, string tmdbId) => AsPersonAsync((user, person, c) => titles.GetAsync(
        Input.Title(type, tmdbId),
        Input.Language(Request.Query),
        Input.Region(Request.Query),
        user,
        person,
        c));

    [HttpGet("requests")]
    public Task<IActionResult> RequestList() => AsPersonAsync((user, person, c) => requests.ListAsync(
        Input.OnlyOpen(Request.Query),
        Page(10000),
        Input.Number(Request.Query, "limit", 20, 1, 50),
        Input.Language(Request.Query),
        Input.Region(Request.Query),
        user,
        person,
        c));

    [HttpPost("requests")]
    public Task<IActionResult> NewRequest() => AsPersonAsync(
        async (user, person, c) => await requests.CreateAsync(
            await Input.NewRequestAsync(Request, c).ConfigureAwait(false),
            Input.Language(Request.Query),
            Input.Region(Request.Query),
            user,
            person,
            c).ConfigureAwait(false),
        StatusCodes.Status201Created);

    [HttpGet("arrivals")]
    public Task<IActionResult> Arrivals() => AsPersonAsync((user, person, c) => requests.GetArrivalsAsync(
        Input.Since(Request.Query),
        Input.Language(Request.Query),
        user,
        person,
        c));

    [HttpGet("discover/coming-soon")]
    public Task<IActionResult> ComingSoon() => AsPersonAsync((user, person, c) => discover.GetComingSoonAsync(
        Input.TypeOrMovie(Request.Query),
        Page(Discover.LastPage),
        Input.Language(Request.Query),
        user,
        person,
        c));

    [HttpGet("discover/trending")]
    public Task<IActionResult> Trending() => AsPersonAsync((user, person, c) => discover.GetTrendingAsync(
        Input.TypeOrAll(Request.Query),
        Page(Discover.LastPage),
        Input.Language(Request.Query),
        user,
        person,
        c));

    [HttpGet("discover/service/{id}")]
    public Task<IActionResult> PopularOnService(string id) => AsPersonAsync((user, person, c) =>
    {
        _ = Input.Language(Request.Query);
        return discover.GetPopularOnServiceAsync(
            Input.Number(id, "id", 1, int.MaxValue),
            Input.TypeOrMovie(Request.Query),
            Input.Region(Request.Query),
            Page(Discover.LastPage),
            user,
            person,
            c);
    });

    [HttpGet("discover/services")]
    public Task<IActionResult> Services() => AsPersonAsync((_, _, c) => discover.GetServicesAsync(
        Input.TypeOrMovie(Request.Query),
        Input.Region(Request.Query),
        c));

    [HttpGet("trends")]
    public Task<IActionResult> TrendsHere() => AnswerAsync(c => trends.GetAsync(
        Input.TypeOrAll(Request.Query),
        Input.Number(Request.Query, "limit", 10, 1, 50),
        RequireUser(),
        c));

    [HttpGet("images/{size}/{file}")]
    public Task<IActionResult> Image(string size, string file) => GuardAsync(
        async c =>
        {
            var image = await images.GetAsync(size, file, c).ConfigureAwait(false);

            // TMDB never changes a picture under the same name.
            Response.Headers.CacheControl = "private, max-age=604800, immutable";
            Response.Headers.XContentTypeOptions = "nosniff";
            return File(image.Content, image.ContentType);
        },
        isImage: true);

    private int Page(int last) => Input.Number(Request.Query, "page", 1, 1, last);
}
