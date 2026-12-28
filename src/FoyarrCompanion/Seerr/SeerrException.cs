namespace FoyarrCompanion.Seerr;

public enum SeerrFailure
{
    /// <summary>No address or key saved.</summary>
    NotConfigured,

    /// <summary>No connection, or no answer in time.</summary>
    Unreachable,

    KeyRejected,

    /// <summary>The key is fine, but Seerr no longer has the person it was asked for.</summary>
    UserRejected,

    /// <summary>Seerr refused it for this person; <see cref="SeerrException.SeerrMessage"/> says why.</summary>
    Forbidden,

    /// <summary>The same request exists already.</summary>
    Duplicate,

    /// <summary>What answers there is not Seerr.</summary>
    NotSeerr,

    /// <summary>The plugin itself holds back: too many calls are waiting.</summary>
    Busy,

    /// <summary>Any other error of Seerr.</summary>
    Error,
}

/// <summary>
/// A failed call to Seerr. The message is safe for the log: it names the kind of call, never its content.
/// </summary>
public sealed class SeerrException(SeerrFailure failure, string operation, string reason, int? status = null, string? seerrMessage = null)
    : Exception($"Seerr, {operation}: {reason}")
{
    public SeerrFailure Failure { get; } = failure;

    public string Reason { get; } = reason;

    public int? Status { get; } = status;

    /// <summary>What Seerr wrote. Only to tell its refusals apart; not for logs or the app.</summary>
    public string? SeerrMessage { get; } = seerrMessage;
}
