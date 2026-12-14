using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Commands.Curriculum;

public sealed record CreateCourseSectionCommand(
    Guid CourseId,
    string TitleEn,
    string TitleAr,
    int DisplayOrder) : ICommand<Guid>, IInvalidatesPublicCache;

public sealed class CreateCourseSectionCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser) : ICommandHandler<CreateCourseSectionCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateCourseSectionCommand request, CancellationToken ct)
    {
        var course = await dbContext.Courses
            .AsNoTracking()
            .Include(c => c.InstructorProfile)
            .FirstOrDefaultAsync(c => c.Id == request.CourseId, ct);

        if (course is null)
            throw new NotFoundException(nameof(Course), request.CourseId);

        if (!currentUser.CanManageCourse(course))
            throw new NotFoundException(nameof(Course), request.CourseId);

        int order = request.DisplayOrder;
        if (order <= 0)
        {
            var maxOrder = await dbContext.CourseSections
                .Where(s => s.CourseId == request.CourseId)
                .Select(s => (int?)s.DisplayOrder)
                .MaxAsync(ct) ?? 0;
            order = maxOrder + 1;
        }

        var section = new CourseSection(request.CourseId, request.TitleEn, request.TitleAr, order);
        await dbContext.CourseSections.AddAsync(section, ct);
        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, course.Id, ct);
        await dbContext.SaveChangesAsync(ct);
        return section.Id;
    }
}

public sealed record CreateCourseLectureCommand(
    Guid CourseSectionId,
    string TitleEn,
    string TitleAr,
    string DurationFormatted,
    bool IsFreePreview,
    int DisplayOrder,
    string? VideoEmbedUrl = null) : ICommand<Guid>, IInvalidatesPublicCache;

public sealed class CreateCourseLectureCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    CourseCompletionService completion) : ICommandHandler<CreateCourseLectureCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateCourseLectureCommand request, CancellationToken ct)
    {
        var section = await dbContext.CourseSections
            .AsNoTracking()
            .Include(s => s.Course)
                .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(s => s.Id == request.CourseSectionId, ct);

        if (section?.Course is null)
            throw new NotFoundException(nameof(CourseSection), request.CourseSectionId);

        if (!currentUser.CanManageCourse(section.Course))
            throw new NotFoundException(nameof(CourseSection), request.CourseSectionId);

        int order = request.DisplayOrder;
        if (order <= 0)
        {
            var maxOrder = await dbContext.CourseLectures
                .Where(l => l.CourseSectionId == request.CourseSectionId)
                .Select(l => (int?)l.DisplayOrder)
                .MaxAsync(ct) ?? 0;
            order = maxOrder + 1;
        }

        var lecture = new CourseLecture(
            request.CourseSectionId,
            request.TitleEn,
            request.TitleAr,
            request.DurationFormatted,
            order,
            request.IsFreePreview);

        // The link is converted to the safe Embed form (watch/youtu.be/vimeo.com are accepted)
        if (VideoEmbedAllowlist.TryNormalize(request.VideoEmbedUrl, out var embed))
            lecture.UpdateVideoUrl(embed);

        await dbContext.CourseLectures.AddAsync(lecture, ct);
        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, section.CourseId, ct);
        await dbContext.SaveChangesAsync(ct);
        await dbContext.RefreshCourseDurationAsync(section.CourseId, ct);

        await completion.RecalculateCourseAsync(section.CourseId, ct);
        return lecture.Id;
    }
}

/// <summary>Edit a section's title and order (only deleting it was available before).</summary>
public sealed record UpdateCourseSectionCommand(Guid SectionId, string TitleEn, string TitleAr, int DisplayOrder, byte[]? RowVersion)
    : ICommand<bool>, IInvalidatesPublicCache;

public sealed class UpdateCourseSectionCommandValidator : AbstractValidator<UpdateCourseSectionCommand>
{
    public UpdateCourseSectionCommandValidator()
    {
        RuleFor(x => x.SectionId).NotEqual(Guid.Empty);
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(180);
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(180);
        RuleFor(x => x.DisplayOrder).InclusiveBetween(0, 1000);
    }
}

public sealed class UpdateCourseSectionCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser) : ICommandHandler<UpdateCourseSectionCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateCourseSectionCommand request, CancellationToken ct)
    {
        var section = await dbContext.CourseSections
            .Include(s => s.Course)
                .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(s => s.Id == request.SectionId, ct);

        if (section?.Course is null ||
            (!currentUser.CanManageCourse(section.Course)))
            throw new NotFoundException(nameof(CourseSection), request.SectionId);

        dbContext.ExpectRowVersion(section, request.RowVersion);
        section.UpdateDetails(request.TitleEn, request.TitleAr, request.DisplayOrder);
        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, section!.CourseId, ct);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

public sealed record DeleteCourseSectionCommand(Guid SectionId) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class DeleteCourseSectionCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    CourseCompletionService completion) : ICommandHandler<DeleteCourseSectionCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteCourseSectionCommand request, CancellationToken ct)
    {
        var section = await dbContext.CourseSections
            .Include(s => s.Course)
                .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(s => s.Id == request.SectionId, ct);

        if (section?.Course is null)
            throw new NotFoundException(nameof(CourseSection), request.SectionId);

        if (!currentUser.CanManageCourse(section.Course))
            throw new NotFoundException(nameof(CourseSection), request.SectionId);

        // Soft-delete the section and its lessons together (the lessons used to stay orphaned)
        section.MarkDeleted();
        var lectures = await dbContext.CourseLectures.Where(l => l.CourseSectionId == section.Id).ToListAsync(ct);
        foreach (var lec in lectures)
        {
            lec.MarkDeleted();
        }

        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, section.CourseId, ct);
        await dbContext.SaveChangesAsync(ct);
        await dbContext.RefreshCourseDurationAsync(section.CourseId, ct);
        await completion.RecalculateCourseAsync(section.CourseId, ct);
        return true;
    }
}

public sealed record DeleteCourseLectureCommand(Guid LectureId) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class DeleteCourseLectureCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    CourseCompletionService completion) : ICommandHandler<DeleteCourseLectureCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteCourseLectureCommand request, CancellationToken ct)
    {
        var lecture = await dbContext.CourseLectures
            .Include(l => l.CourseSection)
                .ThenInclude(s => s!.Course)
                    .ThenInclude(c => c!.InstructorProfile)
            .FirstOrDefaultAsync(l => l.Id == request.LectureId, ct);

        if (lecture?.CourseSection?.Course is null)
            throw new NotFoundException(nameof(CourseLecture), request.LectureId);

        if (!currentUser.CanManageCourse(lecture.CourseSection.Course))
            throw new NotFoundException(nameof(CourseLecture), request.LectureId);

        lecture.MarkDeleted();
        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, lecture.CourseSection!.CourseId, ct);
        await dbContext.SaveChangesAsync(ct);
        await dbContext.RefreshCourseDurationAsync(lecture.CourseSection.CourseId, ct);
        await completion.RecalculateCourseAsync(lecture.CourseSection.CourseId, ct);
        return true;
    }
}

public sealed class DeleteCourseLectureCommandValidator : AbstractValidator<DeleteCourseLectureCommand>
{ public DeleteCourseLectureCommandValidator() => RuleFor(x => x.LectureId).Id(); }

public sealed class DeleteCourseSectionCommandValidator : AbstractValidator<DeleteCourseSectionCommand>
{ public DeleteCourseSectionCommandValidator() => RuleFor(x => x.SectionId).Id(); }

public sealed class CreateCourseSectionCommandValidator : AbstractValidator<CreateCourseSectionCommand>
{
    public CreateCourseSectionCommandValidator()
    {
        RuleFor(x => x.CourseId).NotEqual(Guid.Empty);
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(180);
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(180);
        RuleFor(x => x.DisplayOrder).GreaterThanOrEqualTo(0);
    }
}

public sealed class CreateCourseLectureCommandValidator : AbstractValidator<CreateCourseLectureCommand>
{
    public CreateCourseLectureCommandValidator()
    {
        RuleFor(x => x.CourseSectionId).NotEqual(Guid.Empty);
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(180);
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(180);
        RuleFor(x => x.DurationFormatted).NotEmpty().MaximumLength(15).Matches(@"^\d{1,3}:\d{2}$");
        RuleFor(x => x.DisplayOrder).GreaterThanOrEqualTo(0);
    }
}
