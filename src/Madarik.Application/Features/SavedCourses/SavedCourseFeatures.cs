using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.SavedCourses;

// Saved courses. Private to the account: the button state is filled in after load, never in a cached page, so
// none of these commands touch the public cache.

public enum SaveCourseOutcome
{
    Saved,
    /// <summary>Already in the list: pressing "Save" again changes nothing.</summary>
    AlreadySaved,
    /// <summary>The list holds <see cref="SavedCourse.MaxPerStudent"/> courses: nothing was added.</summary>
    ListFull,
    /// <summary>Enrolled already: the card offers "Continue learning", not "Save".</summary>
    AlreadyEnrolled
}

/// <summary>Adds a published course to the signed-in student's saved list. Unknown or unpublished: not found.</summary>
public sealed record SaveCourseCommand(Guid CourseId) : ICommand<SaveCourseOutcome>;

public sealed class SaveCourseCommandValidator : AbstractValidator<SaveCourseCommand>
{
    public SaveCourseCommandValidator() => RuleFor(x => x.CourseId).Id();
}

public sealed class SaveCourseCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<SaveCourseCommand, SaveCourseOutcome>
{
    public async ValueTask<SaveCourseOutcome> Handle(SaveCourseCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId) ||
            !await dbContext.Courses.AnyAsync(c => c.Id == request.CourseId && c.Status == CourseStatus.Published, ct))
            throw new NotFoundException(nameof(Course), request.CourseId);

        if (await dbContext.Enrollments.AnyAsync(e => e.StudentUserId == userId && e.CourseId == request.CourseId, ct))
            return SaveCourseOutcome.AlreadyEnrolled;
        if (await dbContext.SavedCourses.AnyAsync(s => s.StudentUserId == userId && s.CourseId == request.CourseId, ct))
            return SaveCourseOutcome.AlreadySaved;
        if (await dbContext.SavedCourses.CountAsync(s => s.StudentUserId == userId, ct) >= SavedCourse.MaxPerStudent)
            return SaveCourseOutcome.ListFull;

        dbContext.SavedCourses.Add(new SavedCourse(userId, request.CourseId));
        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A double click: the unique (student, course) index took the first post; this one is the same answer.
            // Only when that row is really there: any other failure is rethrown, not reported as saved.
            dbContext.ResetTracking();
            if (await dbContext.SavedCourses.AnyAsync(s => s.StudentUserId == userId && s.CourseId == request.CourseId, ct))
                return SaveCourseOutcome.AlreadySaved;
            throw;
        }
        return SaveCourseOutcome.Saved;
    }
}

/// <summary>
/// Removes a course from the signed-in student's own list. A course that is not in their list, including one only
/// another student saved, is reported as not found.
/// </summary>
public sealed record RemoveSavedCourseCommand(Guid CourseId) : ICommand<bool>;

public sealed class RemoveSavedCourseCommandValidator : AbstractValidator<RemoveSavedCourseCommand>
{
    public RemoveSavedCourseCommandValidator() => RuleFor(x => x.CourseId).Id();
}

public sealed class RemoveSavedCourseCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<RemoveSavedCourseCommand, bool>
{
    public async ValueTask<bool> Handle(RemoveSavedCourseCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var saved = await dbContext.SavedCourses
            .FirstOrDefaultAsync(s => s.StudentUserId == userId && s.CourseId == request.CourseId, ct)
            ?? throw new NotFoundException(nameof(SavedCourse), request.CourseId);

        dbContext.SavedCourses.Remove(saved);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

public sealed record SavedCourseItemDto(
    Guid CourseId,
    string Slug,
    string TitleEn,
    string TitleAr,
    string ThumbnailUrl,
    string InstructorNameEn,
    string InstructorNameAr,
    int TotalDurationMinutes,
    decimal Price,
    DateTime SavedAtUtc)
{
    /// <summary>The Arabic course address (/courses/{SlugAr}); empty = the English slug serves both.</summary>
    public string? SlugAr { get; init; }
}

/// <summary>
/// The student's saved list: published courses only, newest saved first, 20 a page. A course that was unpublished
/// is kept silently and shows again if it returns; a course the student enrolled in is left out.
/// </summary>
public sealed record GetMySavedCoursesQuery(int Page = 1) : IQuery<PagedResultDto<SavedCourseItemDto>>
{
    public const int PageSize = 20;
}

public sealed class GetMySavedCoursesQueryValidator : AbstractValidator<GetMySavedCoursesQuery>
{
    public GetMySavedCoursesQueryValidator() => RuleFor(x => x.Page).InclusiveBetween(1, 10_000);
}

public sealed class GetMySavedCoursesQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMySavedCoursesQuery, PagedResultDto<SavedCourseItemDto>>
{
    public async ValueTask<PagedResultDto<SavedCourseItemDto>> Handle(GetMySavedCoursesQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var query = SavedCourseReads.Visible(dbContext, userId);

        var total = await query.CountAsync(ct);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)GetMySavedCoursesQuery.PageSize));
        var page = Math.Min(request.Page, pages);

        var items = await query
            .OrderByDescending(s => s.SavedAtUtc).ThenByDescending(s => s.Id)
            .Skip((page - 1) * GetMySavedCoursesQuery.PageSize)
            .Take(GetMySavedCoursesQuery.PageSize)
            .Select(s => new SavedCourseItemDto(
                s.CourseId,
                s.Course!.Slug,
                s.Course.TitleEn,
                s.Course.TitleAr,
                s.Course.ThumbnailUrl,
                s.Course.InstructorProfile != null ? s.Course.InstructorProfile.FullNameEn : string.Empty,
                s.Course.InstructorProfile != null ? s.Course.InstructorProfile.FullNameAr : string.Empty,
                s.Course.TotalDurationMinutes,
                s.Course.Price,
                s.SavedAtUtc)
            { SlugAr = s.Course.SlugAr })
            .ToListAsync(ct);

        return new PagedResultDto<SavedCourseItemDto>(items, page, GetMySavedCoursesQuery.PageSize, total, pages);
    }
}

/// <summary>
/// The ids of the courses in the student's visible saved list, to fill in the pressed state of the "Save" buttons after a
/// cached page loads, and the sidebar count (its length).
/// </summary>
/// <summary>
/// The marks a page fills in after load for the signed-in student (pages stay cache-safe): the courses in their saved list
/// and the courses they are enrolled in (the button then shows "enrolled" instead of "save").
/// </summary>
public sealed record MyCourseMarksDto(IReadOnlyList<Guid> Saved, IReadOnlyList<Guid> Enrolled);

public sealed record GetMySavedCourseIdsQuery : IQuery<MyCourseMarksDto>;

public sealed class GetMySavedCourseIdsQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMySavedCourseIdsQuery, MyCourseMarksDto>
{
    /// <summary>A bound on the enrolled ids sent to the page.</summary>
    public const int MaxEnrolled = 500;

    public async ValueTask<MyCourseMarksDto> Handle(GetMySavedCourseIdsQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var saved = await SavedCourseReads.Visible(dbContext, userId)
            .OrderByDescending(s => s.SavedAtUtc)
            .Select(s => s.CourseId)
            .Take(SavedCourse.MaxPerStudent)
            .ToListAsync(ct);
        // A refunded enrolment is soft-deleted, so the query filter leaves it out.
        var enrolled = await dbContext.Enrollments.AsNoTracking()
            .Where(e => e.StudentUserId == userId)
            .OrderByDescending(e => e.EnrolledAtUtc)
            .Select(e => e.CourseId)
            .Take(MaxEnrolled)
            .ToListAsync(ct);
        return new MyCourseMarksDto(saved, enrolled);
    }
}

internal static class SavedCourseReads
{
    /// <summary>Saved, still published, and not enrolled in.</summary>
    public static IQueryable<SavedCourse> Visible(IAppDbContext dbContext, string userId)
        => dbContext.SavedCourses.AsNoTracking()
            .Where(s => s.StudentUserId == userId &&
                        s.Course != null && s.Course.Status == CourseStatus.Published &&
                        !dbContext.Enrollments.Any(e => e.StudentUserId == userId && e.CourseId == s.CourseId));
}
