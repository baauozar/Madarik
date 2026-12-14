using Madarik.Application.Common.Options;
using Madarik.Application.Features.Blog.Commands.CreateBlogComment;
using Madarik.Application.Features.Blog.Queries.GetBlogFeed;
using Madarik.Application.Features.Blog.Queries.GetBlogPostDetails;
using Madarik.Application.Features.Blog.Queries.GetBlogPosts;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.Formatting;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Models.Blog;
using Madarik.WebUI.Services;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Madarik.WebUI.Controllers;

[AllowAnonymous] // public pages; everything else requires sign-in (fallback policy)
public sealed class BlogController(ISender sender, IOptions<AppOptions> appOptions) : MadarikControllerBase
{
    /// <summary>The journal as an Atom feed in the page language (Arabic, or English with ?culture=en), cached like the journal.</summary>
    [HttpGet("blog/feed")]
    [OutputCache(PolicyName = PublicOutputCache.Policy)]
    public async Task<IActionResult> Feed(CancellationToken ct)
    {
        var posts = await sender.Send(new GetBlogFeedQuery(), ct);
        var xml = AtomFeed.Build(SeoLinks.BaseUrl(appOptions.Value.PublicBaseUrl), IsRtl,
            Text("Feed_Title"), Text("Feed_Subtitle"), posts, UtcNow);
        return Content(xml, AtomFeed.ContentType);
    }

    [HttpGet("blog")]
    [OutputCache(PolicyName = PublicOutputCache.Policy)]
    [EnableRateLimiting(RateLimitingExtensions.SearchPolicy)] // limits only requests with ?s=
    public async Task<IActionResult> Index([FromQuery] string? s, CancellationToken ct, [FromQuery] int page = 1)
    {
        var posts = await sender.Send(new GetBlogPostsQuery(s, page), ct);
        // A page past the last one (or below 1) is clamped to a real page: served, but every such number would otherwise
        // be one more full copy of that page in the cache.
        if (posts.CurrentPage != page)
            PublicOutputCache.DoNotStore(HttpContext);
        ViewData["SearchQuery"] = s;
        return View(posts);
    }

    [HttpGet("blog/{slug}")]
    public async Task<IActionResult> Details([FromRoute] string slug, CancellationToken ct)
    {
        // Note: Not cached because it embeds the comment anti-forgery form
        var post = await sender.Send(new GetBlogPostDetailsQuery(slug), ct);
        if (post is null)
            return NotFound();

        // Same canonical rule as the course pages: the lookup forgives spaces and case, the address does not.
        var canonicalPath = SeoLinks.BlogRedirectPath(slug, post.Slug);
        if (canonicalPath is not null)
            return LocalRedirectPermanent(LocalUrl.Encode(Request.PathBase.ToUriComponent() + canonicalPath + Request.QueryString.ToUriComponent()));

        return View(post);
    }

    [HttpPost("blog/post-comment")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PostComment(BlogCommentFormViewModel model, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(model.WebsiteHoneypot))
            return RedirectToAction(nameof(Details), new { slug = model.Slug });

        if (!ModelState.IsValid)
        {
            // The article again, with the error under its field and the typed comment kept (it used to redirect
            // with a toast and an empty form).
            var post = await sender.Send(new GetBlogPostDetailsQuery(model.Slug), ct);
            if (post is null)
                return NotFound();
            Response.StatusCode = StatusCodes.Status400BadRequest;
            ViewData["PageUrl"] = "/blog/" + Uri.EscapeDataString(post.Slug);   // the language link goes to the article, not to this POST address
            return View(nameof(Details), post);
        }

        await sender.Send(new CreateBlogCommentCommand(model.BlogPostId, model.Name, model.Email, model.Message, model.ParentCommentId), ct);
        TempData["CommentNotice"] = Text("Ctl_Blog_CommentPending");
        return RedirectToAction(nameof(Details), new { slug = model.Slug });
    }
}
