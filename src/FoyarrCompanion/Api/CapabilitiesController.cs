using FoyarrCompanion.Core;
using Microsoft.AspNetCore.Mvc;

namespace FoyarrCompanion.Api;

[Route("FoyarrCompanion")]
public sealed class CapabilitiesController(Capabilities capabilities) : CompanionController
{
    [HttpGet("capabilities")]
    public Task<IActionResult> Get() => AnswerAsync(_ => Task.FromResult(capabilities.Get()));
}
