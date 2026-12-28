using FoyarrCompanion.Core;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FoyarrCompanion.Api;

/// <summary>For the settings page in Jellyfin's dashboard, not for the app. Admins only.</summary>
[Route("FoyarrCompanion/settings")]
[Authorize(Policy = Policies.RequiresElevation)]
public sealed class SettingsController(ConnectionTest test) : CompanionController
{
    [HttpPost("test")]
    public Task<IActionResult> Test([FromBody] TestInput? input)
        => AnswerAsync(c => test.RunAsync(input?.Address, input?.ApiKey, c));

    public sealed record TestInput(string? Address, string? ApiKey);
}
