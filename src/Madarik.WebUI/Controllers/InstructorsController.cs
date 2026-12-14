using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Instructors.Queries.GetAllInstructors;
using Madarik.Application.Features.Instructors.Queries.GetInstructorCourses;
using Madarik.WebUI.Models.Instructors;
using Madarik.WebUI.Services;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace Madarik.WebUI.Controllers;

[AllowAnonymous] // public pages; everything else requires sign-in (fallback policy)
public sealed class InstructorsController(
    ISender sender,
    IInstructorReadRepository instructorReadRepository) : MadarikControllerBase
{
    [HttpGet("instructors")]
    [OutputCache(PolicyName = PublicOutputCache.Policy)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var model = await sender.Send(new GetAllInstructorsQuery(), ct);
        return View(model);
    }

    [HttpGet("instructors/{id:guid}")]
    [OutputCache(PolicyName = PublicOutputCache.Policy)]
    public async Task<IActionResult> Details([FromRoute] Guid id, CancellationToken ct)
    {
        // {id:guid} also accepts the N/B/P/X forms and surrounding spaces: each was a 200 under its own cache key.
        var canonicalId = id.ToString("D");
        if (!string.Equals(RouteData.Values["id"] as string, canonicalId, StringComparison.Ordinal))
            return LocalRedirectPermanent($"{Request.PathBase.ToUriComponent()}/instructors/{canonicalId}{Request.QueryString.ToUriComponent()}");

        var profile = await instructorReadRepository.GetByIdAsync(id, ct);
        if (profile is null)
            return NotFound();

        var courses = await sender.Send(new GetInstructorCoursesQuery(id), ct);
        return View(new InstructorProfileViewModel(profile, courses));
    }
}
