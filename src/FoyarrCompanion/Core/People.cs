using FoyarrCompanion.Contract;
using FoyarrCompanion.Seerr;

namespace FoyarrCompanion.Core;

/// <summary>How Seerr sees the person who asks.</summary>
public sealed class People(SeerrClient seerr, SeerrStore store)
{
    public static bool CanRequest(SeerrUser user, TitleType type)
        => user.Has(SeerrPermission.Request | (type == TitleType.Movie ? SeerrPermission.RequestMovie : SeerrPermission.RequestSeries));

    public async Task<MeAnswer> GetMeAsync(Guid jellyfinUserId, CancellationToken cancellationToken)
    {
        // Somebody opens this right after the admin changed something for them.
        var user = await store.FindPersonAsync(jellyfinUserId, cancellationToken, TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        if (user is null)
        {
            return MeAnswer.Unknown;
        }

        var quotas = seerr.GetQuotasAsync(user.Id, cancellationToken);
        var settings = store.GetSeerrSettingsAsync(cancellationToken);
        await Task.WhenAll(quotas, settings).ConfigureAwait(false);
        return new MeAnswer(
            true,
            new(CanRequest(user, TitleType.Movie), CanRequest(user, TitleType.Series)),
            new(IsAutoApproved(user, SeerrPermission.AutoApproveMovie), IsAutoApproved(user, SeerrPermission.AutoApproveSeries)),
            settings.Result.PartialRequestsEnabled == false,
            new(Quota(quotas.Result.Movie), Quota(quotas.Result.Tv)));
    }

    public async Task<QuotaAnswer?> GetQuotaAsync(int seerrUserId, TitleType type, CancellationToken cancellationToken)
    {
        var quotas = await seerr.GetQuotasAsync(seerrUserId, cancellationToken).ConfigureAwait(false);
        return Quota(type == TitleType.Movie ? quotas.Movie : quotas.Tv);
    }

    private static bool IsAutoApproved(SeerrUser user, SeerrPermission forType)
        => user.Has(SeerrPermission.AutoApprove | forType | SeerrPermission.ManageRequests);

    private static QuotaAnswer? Quota(SeerrQuota? quota)
    {
        if (quota?.Limit is not > 0)
        {
            return null;
        }

        var used = Math.Max(quota.Used ?? 0, 0);
        return new QuotaAnswer(
            quota.Limit.Value,
            quota.Days is > 0 ? quota.Days : null,
            used,
            Math.Max(quota.Remaining ?? (quota.Limit.Value - used), 0));
    }
}
