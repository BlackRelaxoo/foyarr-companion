using System.Globalization;
using System.Security.Claims;
using FoyarrCompanion.Contract;
using FoyarrCompanion.Core;
using FoyarrCompanion.Seerr;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FoyarrCompanion.Api;

/// <summary>
/// What all endpoints share: Jellyfin's sign-in, who is asking, the time limit and the error answers. Hidden from
/// Jellyfin's API description, so that the plugin cannot get in its way.
/// </summary>
[Authorize]
[ApiExplorerSettings(IgnoreApi = true)]
public abstract class CompanionController : ControllerBase
{
    // Jellyfin's names for its claims; the constants are not part of its plugin libraries.
    private const string UserIdClaim = "Jellyfin-UserId";
    private const string IsApiKeyClaim = "Jellyfin-IsApiKey";

    /// <summary>The app is promised an answer within 15 seconds.</summary>
    private static readonly TimeSpan AnswerWithin = TimeSpan.FromSeconds(14);

    /// <summary>For endpoints that need a person with a user in Seerr.</summary>
    protected Task<IActionResult> AsPersonAsync<T>(
        Func<Guid, SeerrUser, CancellationToken, Task<T>> work, int status = StatusCodes.Status200OK)
        => AnswerAsync(
            async cancellationToken =>
            {
                var user = RequireUser();
                var store = HttpContext.RequestServices.GetRequiredService<SeerrStore>();
                var person = await store.GetPersonAsync(user, cancellationToken).ConfigureAwait(false);
                try
                {
                    return await work(user, person, cancellationToken).ConfigureAwait(false);
                }
                catch (SeerrException e) when (e.Failure == SeerrFailure.UserRejected)
                {
                    // Deleted in Seerr since we looked: look again next time.
                    store.ForgetPerson(user);
                    throw ApiException.UserUnknown();
                }
            },
            status);

    protected Task<IActionResult> AnswerAsync<T>(Func<CancellationToken, Task<T>> work, int status = StatusCodes.Status200OK)
        => GuardAsync(async cancellationToken => Json(await work(cancellationToken).ConfigureAwait(false), status), isImage: false);

    /// <summary>Runs the work and turns everything that can go wrong into an answer of docs/API.md.</summary>
    protected async Task<IActionResult> GuardAsync(Func<CancellationToken, Task<IActionResult>> work, bool isImage)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
        limit.CancelAfter(AnswerWithin);
        try
        {
            HttpContext.RequestServices.GetRequiredService<PersonLimiter>().Count(Caller() ?? Guid.Empty, isImage);
            return await work(limit.Token).ConfigureAwait(false);
        }
        catch (ApiException e)
        {
            return Error(e);
        }
        catch (SeerrException e)
        {
            return Error(e.Failure switch
            {
                SeerrFailure.NotConfigured => ApiException.NotConfigured(),
                SeerrFailure.Unreachable => ApiException.Unreachable(),
                SeerrFailure.KeyRejected => ApiException.KeyRejected(),
                SeerrFailure.UserRejected => ApiException.UserUnknown(),
                SeerrFailure.Busy => ApiException.TooMany(TimeSpan.FromSeconds(5)),
                _ => LoggedSeerrError(e),
            });
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            // Nobody is listening any more.
            return new EmptyResult();
        }
        catch (OperationCanceledException)
        {
            return Error(ApiException.Unreachable());
        }
        catch (Exception e)
        {
            Logger().LogError(e, "Foyarr Companion could not answer {Endpoint}.", HttpContext.GetEndpoint()?.DisplayName);
            return Error(ApiException.Internal());
        }
    }

    protected Guid RequireUser() => Caller() ?? throw ApiException.NoUser();

    protected static JsonResult Json(object? value, int status) => new(value, ContractJson.Options)
    {
        StatusCode = status,
        ContentType = "application/json; charset=utf-8",
    };

    /// <summary>The person the token belongs to, or <c>null</c> for an API key.</summary>
    private Guid? Caller()
    {
        return !string.Equals(User.FindFirstValue(IsApiKeyClaim), "true", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(User.FindFirstValue(UserIdClaim), out var id)
            && id != Guid.Empty
                ? id
                : null;
    }

    private ApiException LoggedSeerrError(SeerrException e)
    {
        Logger().LogWarning("{Reason}", e.Message);
        return ApiException.SeerrError();
    }

    private ILogger Logger()
        => HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("FoyarrCompanion");

    private JsonResult Error(ApiException error)
    {
        if (error.RetryAfter is { } after)
        {
            Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(after.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        Response.Headers.CacheControl = "no-store";
        return Json(new ErrorAnswer(new(error.Code, error.Message, error.Details)), error.Status);
    }
}
