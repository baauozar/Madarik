using Madarik.Application.Features.Home.Queries.GetHomePage;
using Madarik.WebUI.Middlewares;
using Madarik.WebUI.Models;
using Madarik.WebUI.Services;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace Madarik.WebUI.Controllers;

[AllowAnonymous] // public pages; everything else requires sign-in (fallback policy)
public sealed class HomeController(ISender sender) : MadarikControllerBase
{
    [HttpGet]
    [ServesHead] // uptime monitors and link checkers send HEAD /; the page only reads
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var model = await sender.Send(new GetHomePageQuery(), ct);
        return View(model);
    }

    [HttpGet("about-us")]
    [OutputCache(PolicyName = PublicOutputCache.Policy)]
    public IActionResult About() => View();

    [HttpGet("privacy")]
    [OutputCache(PolicyName = PublicOutputCache.Policy)]
    public IActionResult Privacy() => View();

    [HttpGet("terms")]
    [OutputCache(PolicyName = PublicOutputCache.Policy)]
    public IActionResult Terms() => View();

    /// <summary>The thank-you page after the contact form is sent.</summary>
    [HttpGet("thank-you")]
    public IActionResult ThankYou()
    {
        var model = new StatusPageViewModel(
            Text("Ctl_SiteHome_MessageReceived"),
            Text("Ctl_SiteHome_ThanksForContactingMadarikAcademyYour"),
            Text("Ctl_SiteHome_BackToHome"),
            "/",
            StatusTone.Success,
            Text("InstructorsDetails_BrowseCourses"),
            "/courses");

        return View("StatusPage", model);
    }
}
