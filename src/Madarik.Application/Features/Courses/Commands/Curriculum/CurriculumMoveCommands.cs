using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Commands.Curriculum;

/// <summary>One step up or down in the outline (the builder's "Move up" / "Move down" menu items).</summary>
public enum MoveDirection
{
    Up = -1,
    Down = 1
}

/// <summary>
/// Moves a section one place up or down in its course. The section's siblings are renumbered 1..n first, so typed or
/// duplicate orders from older data never block a move. Returns false at the edge (nothing changes).
/// </summary>
public sealed record MoveSectionCommand(Guid SectionId, MoveDirection Direction, byte[]? RowVersion)
    : ICommand<bool>, IInvalidatesPublicCache;

public sealed class MoveSectionCommandValidator : AbstractValidator<MoveSectionCommand>
{
    public MoveSectionCommandValidator()
    {
        RuleFor(x => x.SectionId).Id();
        RuleFor(x => x.Direction).IsInEnum();
    }
}

public sealed class MoveSectionCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<MoveSectionCommand, bool>
{
    public async ValueTask<bool> Handle(MoveSectionCommand request, CancellationToken ct)
    {
        var section = await dbContext.CourseSections
            .Include(s => s.Course)
                .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(s => s.Id == request.SectionId, ct);

        if (section?.Course is null || !currentUser.CanManageCourse(section.Course))
            throw new NotFoundException(nameof(CourseSection), request.SectionId);

        dbContext.ExpectRowVersion(section, request.RowVersion);

        var siblings = await dbContext.CourseSections
            .Where(s => s.CourseId == section.CourseId)
            .OrderBy(s => s.DisplayOrder).ThenBy(s => s.Id)
            .ToListAsync(ct);
        if (!CurriculumOrder.Swap(siblings, section, request.Direction))
            return false;
        for (var i = 0; i < siblings.Count; i++)
            siblings[i].SetDisplayOrder(i + 1);

        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, section.CourseId, ct);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

/// <summary>
/// Moves a lesson one place up or down inside its section (renumbering the section 1..n first). Returns false at the
/// edge of the section.
/// </summary>
public sealed record MoveLessonCommand(Guid LectureId, MoveDirection Direction, byte[]? RowVersion)
    : ICommand<bool>, IInvalidatesPublicCache;

public sealed class MoveLessonCommandValidator : AbstractValidator<MoveLessonCommand>
{
    public MoveLessonCommandValidator()
    {
        RuleFor(x => x.LectureId).Id();
        RuleFor(x => x.Direction).IsInEnum();
    }
}

public sealed class MoveLessonCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<MoveLessonCommand, bool>
{
    public async ValueTask<bool> Handle(MoveLessonCommand request, CancellationToken ct)
    {
        var lecture = await dbContext.CourseLectures
            .Include(l => l.CourseSection)
                .ThenInclude(s => s!.Course)
                    .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(l => l.Id == request.LectureId, ct);

        var course = lecture?.CourseSection?.Course;
        if (lecture is null || course is null || !currentUser.CanManageCourse(course))
            throw new NotFoundException(nameof(CourseLecture), request.LectureId);

        dbContext.ExpectRowVersion(lecture, request.RowVersion);

        var siblings = await dbContext.CourseLectures
            .Where(l => l.CourseSectionId == lecture.CourseSectionId)
            .OrderBy(l => l.DisplayOrder).ThenBy(l => l.Id)
            .ToListAsync(ct);
        if (!CurriculumOrder.Swap(siblings, lecture, request.Direction))
            return false;
        for (var i = 0; i < siblings.Count; i++)
            siblings[i].SetDisplayOrder(i + 1);

        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, course.Id, ct);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

internal static class CurriculumOrder
{
    /// <summary>Swaps <paramref name="item"/> with its neighbour in <paramref name="direction"/>; false at the edge.</summary>
    public static bool Swap<T>(List<T> ordered, T item, MoveDirection direction) where T : class
    {
        var index = ordered.IndexOf(item);
        var target = index + (int)direction;
        if (index < 0 || target < 0 || target >= ordered.Count)
            return false;
        (ordered[index], ordered[target]) = (ordered[target], ordered[index]);
        return true;
    }
}
