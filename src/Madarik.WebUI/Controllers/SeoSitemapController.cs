using System.Text;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Domain.Enums;
using Madarik.WebUI.Formatting;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.WebUI.Controllers;

[AllowAnonymous]
public sealed class SeoSitemapController(
    IAppDbContext dbContext,
    IOptions<AppOptions> appOptions) : MadarikControllerBase
{
    [HttpGet("/sitemap.xml")]
    [OutputCache(PolicyName = PublicOutputCache.Policy)]
    public async Task<IActionResult> Sitemap(CancellationToken ct)
    {
        var pages = new List<SitemapPage>
        {
            new(SeoLinks.ForPath("/")),
            new(SeoLinks.ForPath("/courses")),
            new(SeoLinks.ForPath("/instructors")),
            new(SeoLinks.ForPath("/blog")),
            new(SeoLinks.ForPath("/about-us")),
            new(SeoLinks.ForPath("/contact")),
            new(SeoLinks.ForPath("/privacy")),
            new(SeoLinks.ForPath("/terms"))
        };

        var courses = await dbContext.Courses
            .AsNoTracking()
            .Where(c => c.Status == CourseStatus.Published)
            .OrderBy(c => c.Slug)
            .Select(c => new { c.Slug, c.SlugAr, Modified = c.LastModifiedAtUtc ?? c.CreatedAtUtc })
            .ToListAsync(ct);
        pages.AddRange(courses.Select(c => new SitemapPage(SeoLinks.ForCourse(c.Slug, c.SlugAr), c.Modified)));

        var posts = await dbContext.BlogPosts
            .AsNoTracking()
            .OrderBy(b => b.Slug)
            .Select(b => new { b.Slug, b.PublishedAtUtc })
            .ToListAsync(ct);
        pages.AddRange(posts.Select(p => new SitemapPage(SeoLinks.ForPath($"/blog/{p.Slug}"), p.PublishedAtUtc)));

        return Content(SitemapBuilder.Build(appOptions.Value.PublicBaseUrl, pages), "application/xml", Encoding.UTF8);
    }
}
