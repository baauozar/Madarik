using Madarik.Application.Common.Caching;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Madarik.Infrastructure.ShareImages;

/// <summary>
/// Draws the share image of each published course once, in both languages, and again only when what the card shows changes.
/// It checks every minute (a small query over published courses), so a course gets its image within a minute of being
/// published; until then the page keeps its current image. Drawing never runs on a request thread.
/// </summary>
public sealed class CourseShareImageWorker(
    IServiceScopeFactory scopeFactory,
    CourseShareImageStore store,
    ILogger<CourseShareImageWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>At most this many images per pass, so a first run over a large catalogue never holds a CPU for long.</summary>
    private const int MaxPerPass = 40;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RenderMissingAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Course share images: the pass failed; it runs again in a minute.");
            }
            await Task.Delay(Interval, stoppingToken);
        }
    }

    /// <summary>One pass: draws what is missing or out of date and returns how many images were written.</summary>
    public async Task<int> RenderMissingAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var courses = await db.Courses
            .AsNoTracking()
            .Where(c => c.Status == CourseStatus.Published)
            .OrderBy(c => c.Id)
            .Select(c => new
            {
                c.Id,
                c.TitleEn,
                c.TitleAr,
                CategoryEn = c.Category != null ? c.Category.NameEn : "",
                CategoryAr = c.Category != null ? c.Category.NameAr : "",
                InstructorEn = c.InstructorProfile != null ? c.InstructorProfile.FullNameEn : "",
                InstructorAr = c.InstructorProfile != null ? c.InstructorProfile.FullNameAr : "",
                Lessons = c.Sections.SelectMany(s => s.Lectures).Count(),
                c.TotalDurationMinutes,
                c.Price,
                c.ThumbnailUrl
            })
            .ToListAsync(ct);

        var written = 0;
        foreach (var course in courses)
        {
            foreach (var arabic in new[] { true, false })
            {
                if (written >= MaxPerPass)
                    break;
                var card = new CourseShareCard(
                    arabic,
                    arabic ? course.TitleAr : course.TitleEn,
                    arabic ? course.CategoryAr : course.CategoryEn,
                    arabic ? course.InstructorAr : course.InstructorEn,
                    course.Lessons,
                    course.TotalDurationMinutes,
                    course.Price,
                    Cover: null,
                    CoverIsSvg: false);
                var fingerprint = store.Fingerprint(card, course.ThumbnailUrl);
                if (store.IsCurrent(course.Id, arabic, fingerprint))
                    continue;

                var (coverFile, coverIsSvg) = store.ResolveCover(course.ThumbnailUrl);
                var cover = coverFile is not null ? await File.ReadAllBytesAsync(coverFile, ct) : null;
                var png = CourseShareImageRenderer.Render(card with { Cover = cover, CoverIsSvg = coverIsSvg });
                await store.SaveAsync(course.Id, arabic, fingerprint, png, ct);
                written++;
            }
        }

        // A course that left the catalogue (deleted, unpublished, archived) leaves no image behind.
        var removed = store.RemoveAllExcept(courses.Select(c => c.Id).ToHashSet());
        if (written > 0 || removed > 0)
        {
            logger.LogInformation("Course share images: {Written} drawn, {Removed} removed.", written, removed);
            // Pages stored for visitors still name the old image: clear them once per pass.
            if (scope.ServiceProvider.GetService<IPublicCacheInvalidator>() is { } invalidator)
                await invalidator.InvalidatePublicAsync(ct);
        }
        return written;
    }
}
