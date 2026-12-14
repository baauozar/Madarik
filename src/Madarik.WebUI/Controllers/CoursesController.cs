using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Courses;
using Madarik.Application.Features.Courses.Commands.CreateReview;
using Madarik.Application.Features.Courses.Commands.DeleteMyReview;
using Madarik.Application.Features.Courses.DTOs;
using Madarik.Application.Features.Courses.Queries.GetCourseDetails;
using Madarik.Application.Features.Courses.Queries.GetCoursesCatalog;
using Madarik.Domain.Exceptions;
using Madarik.WebUI.Extensions;
using Madarik.WebUI.Formatting;
using Madarik.WebUI.Helpers;
using Madarik.WebUI.Services;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.RateLimiting;

namespace Madarik.WebUI.Controllers;

public sealed class CoursesController(
    ISender sender,
    ICurrentUser currentUser) : MadarikControllerBase
{
    [AllowAnonymous]
    [HttpGet("/courses")]
    [OutputCache(PolicyName = PublicOutputCache.Policy)]
    [EnableRateLimiting(RateLimitingExtensions.SearchPolicy)] // limits only requests with ?q=
    public async Task<IActionResult> Index(
        // Query only: MVC would also bind a form body sent with the GET, which the cache key never sees.
        [FromQuery] string? category,
        [FromQuery] string? q,
        [FromQuery] string? sort,
        [FromQuery] string? price,
        [FromQuery] int page = 1,
        CancellationToken ct = default)
    {
        var model = await sender.Send(new GetCoursesCatalogQuery(category, q, Math.Max(1, page),
            Sort: CatalogOptions.ParseSort(sort), Price: CatalogOptions.ParsePrice(price)), ct);

        // A made-up category or a page past the last one is a valid 200 page, but each value would be one more cache entry.
        var unknownCategory = !string.IsNullOrWhiteSpace(category) &&
                              !model.Categories.Any(c => string.Equals(c.Slug, category, StringComparison.Ordinal));
        if (unknownCategory || model.CurrentPage != page)
            PublicOutputCache.DoNotStore(HttpContext);

        // Sorted or price-filtered lists repeat the catalogue: kept out of the index, links still followed, canonical /courses.
        if (model.Sort != CatalogSort.Newest || model.Price != CatalogPrice.Any)
            ViewData["NoIndexFollow"] = true;

        return View(model);
    }

    [AllowAnonymous]
    [HttpGet("/courses/live-search")]
    [EnableRateLimiting(RateLimitingExtensions.SearchPolicy)] // anonymous, uncached, four-column LIKE search on every keystroke
    [CountsEveryRequestAsSearch]                               // clearing the box or picking a category still reaches the database
    public async Task<IActionResult> LiveSearch(
        [FromQuery] string? category,
        [FromQuery] string? q,
        [FromQuery] string? sort,
        [FromQuery] string? price,
        [FromQuery] int page = 1,
        CancellationToken ct = default)
    {
        var model = await sender.Send(new GetCoursesCatalogQuery(category, q, Math.Max(1, page),
            Sort: CatalogOptions.ParseSort(sort), Price: CatalogOptions.ParsePrice(price)), ct);

        // Same address as _CourseCard: the Arabic page links to /courses/{SlugAr} (catalog.js adds ?culture= when needed).
        var items = model.Courses.Select(c => new
        {
            id = c.Id,
            slug = c.Slug,
            href = SeoLinks.CoursePath(c.Slug, c.SlugAr),
            title = CultureFormatter.Pick(c.TitleEn, c.TitleAr),
            categoryName = CultureFormatter.Pick(c.CategoryNameEn, c.CategoryNameAr),
            instructorName = CultureFormatter.Pick(c.InstructorNameEn, c.InstructorNameAr),
            instructorAvatar = c.InstructorAvatarUrl,
            thumbnailUrl = c.ThumbnailUrl,
            formattedPrice = CultureFormatter.FormatPrice(c.Price),
            isFree = c.Price <= 0, // same rule as _CourseCard; the client no longer compares the text with "$0"
            formattedLength = DurationFormatter.Format(c.TotalDurationMinutes, (k, a) => Text(k, a)),
            enrolledCount = CultureFormatter.FormatNumber(c.EnrolledStudentsCount),
            reviewsCount = CultureFormatter.FormatNumber(c.ReviewsCount)
        }).ToList();

        return Json(new
        {
            totalCount = model.TotalCoursesCount,
            currentPage = model.CurrentPage,
            totalPages = model.TotalPages,
            courses = items
        });
    }

    [AllowAnonymous]
    [HttpGet("/courses/{slug}")]
    [OutputCache(PolicyName = PublicOutputCache.Policy)]
    public async Task<IActionResult> Details([FromRoute] string slug, CancellationToken ct)
    {
        var model = await sender.Send(new GetCourseDetailsQuery(slug), ct);
        if (model is null)
            return NotFound();

        // The lookup forgives spaces, case and SQL collation quirks; only the stored slug is served (and cached).
        var redirect = SeoLinks.CourseRedirectPath(slug, model.Slug, model.SlugAr, QueryCulture.Of(HttpContext), IsRtl);
        if (redirect is not null)
        {
            // Every branch rewrites the culture pair, so an encoded key (cultur%65=en) leaves as ?culture= and the target needs no second hop.
            var query = QueryCulture.Replace(Request.Query, redirect.AddEnglishQuery ? QueryCulture.English : QueryCulture.Of(HttpContext));
            return LocalRedirectPermanent(LocalUrl.Encode(Request.PathBase.ToUriComponent() + redirect.Path + query.ToUriComponent()));
        }

        // An already enrolled user sees "continue learning" instead of "enroll now" (the public cache is for visitors only, so nothing leaks)
        if (!string.IsNullOrEmpty(currentUser.UserId))
        {
            var viewer = await sender.Send(new GetCourseViewerStateQuery(model.Id), ct);
            ViewData["IsEnrolled"] = viewer.IsEnrolled;
            ViewData["ViewerState"] = viewer;
        }

        return View(model);
    }

    [Authorize]
    [HttpPost("/courses/{slug}/review")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddReview(
         string slug,
         Guid courseId,
         int rating,
         string comment,
         CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;

        // A rating of 9 used to be clamped silently to 5
        if (rating is < 1 or > 5)
        {
            SetNotice(TempData, Text("Ctl_SiteCourses_RatingMustBeBetween1And"), ToastKind.Warning);
            return RedirectToAction(nameof(Details), new { slug });
        }

        // The enrollment check and duplicate prevention (through ReviewerUserId) happen inside the handler
        var hadPreviousReview = (await sender.Send(new GetCourseViewerStateQuery(courseId), ct)).HasReviewed;

        var activeDisplayName = await currentUser.GetDisplayNameAsync(IsRtl, ct);

        try
        {
            await sender.Send(new CreateCourseReviewCommand(
                courseId,
                userId,
                activeDisplayName,
                rating,
                comment?.Trim() ?? string.Empty), ct);
        }
        catch (BusinessRuleException ex)
        {
            SetNotice(TempData, IsRtl ? ex.MessageAr : ex.MessageEn, ToastKind.Warning);
            return RedirectToAction(nameof(Details), new { slug });
        }


        TempData["ToastNotice"] = hadPreviousReview
            ? Text("Ctl_SiteCourses_YourCourseReviewHasBeenUpdated")
            : Text("Ctl_SiteCourses_ThankYouYourVerifiedCourseReview");

        return RedirectToAction(nameof(Details), new { slug });
    }

    /// <summary>
    /// "Delete my review". The author check, the live enrolment and the rating recount are inside the
    /// handler; anyone else's review, a second delete or a refunded student is not found (404).
    /// </summary>
    [Authorize]
    [HttpPost("/courses/{slug}/review/delete")]
    [EnableRateLimiting("forms")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteMyReview(string slug, Guid reviewId, CancellationToken ct)
    {
        await sender.Send(new DeleteMyCourseReviewCommand(reviewId), ct);

        Notify(Text("Ctl_SiteCourses_YourReviewWasDeleted"), ToastKind.Success);
        return RedirectToAction(nameof(Details), new { slug });
    }
}
