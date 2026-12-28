namespace FoyarrCompanion.Contract;

/// <summary>An answer from the error table of docs/API.md.</summary>
public sealed class ApiException(int status, string code, string message, object? details = null, TimeSpan? retryAfter = null)
    : Exception(message)
{
    public int Status { get; } = status;

    public string Code { get; } = code;

    public object? Details { get; } = details;

    public TimeSpan? RetryAfter { get; } = retryAfter;

    public static ApiException Invalid(string field, string message)
        => new(400, "invalid_request", message, new FieldDetails(field));

    public static ApiException NoUser()
        => new(403, "no_user", "This token is an API key and belongs to no person.");

    public static ApiException UserUnknown()
        => new(403, "user_unknown", "This Jellyfin user is not known to Seerr.");

    public static ApiException NotAllowed(TitleType type)
        => new(403, "not_allowed", type == TitleType.Movie
            ? "This person may not request films in Seerr."
            : "This person may not request series in Seerr.");

    public static ApiException QuotaExceeded(QuotaAnswer? quota)
        => new(403, "quota_exceeded", "The person's quota in Seerr does not cover this request.", quota);

    public static ApiException Blocked()
        => new(403, "blocked", "The title is on Seerr's blocklist.");

    public static ApiException ImageNotFound()
        => new(404, "image_not_found", "There is no such image, or Seerr's image cache is off.");

    public static ApiException AlreadyAvailable()
        => new(409, "already_available", "This is on the server already.");

    public static ApiException AlreadyRequested()
        => new(409, "already_requested", "This has been requested already.");

    public static ApiException NotConfigured()
        => new(424, "seerr_not_configured", "No Seerr address or API key is saved in the plugin.");

    public static ApiException Unreachable()
        => new(424, "seerr_unreachable", "Seerr cannot be reached or did not answer in time.");

    public static ApiException KeyRejected()
        => new(424, "seerr_key_rejected", "Seerr does not accept the saved API key.");

    public static ApiException SeerrError()
        => new(424, "seerr_error", "Seerr answered with an error.");

    public static ApiException TooMany(TimeSpan retryAfter)
        => new(429, "too_many_requests", "Too many requests.", null, retryAfter);

    public static ApiException Internal()
        => new(500, "internal_error", "Something went wrong in the plugin. Jellyfin's log says more.");
}
