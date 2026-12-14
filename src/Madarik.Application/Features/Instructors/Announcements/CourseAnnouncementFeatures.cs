// Course announcements. Deleting checks the ownership of the announcement's own course, not the courseId that was sent (otherwise an instructor could delete another's announcement).
using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Notices;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Events;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Instructors.Announcements;

public sealed record CourseAnnouncementItemDto(
    Guid Id,
    Guid CourseId,
    string CourseTitleEn,
    string CourseTitleAr,
    string Title,
    string Content,
    bool IsPinned,
    DateTime CreatedAtUtc);

// ═══════════════════════ Read ═══════════════════════

public sealed record GetInstructorAnnouncementsQuery : IQuery<IReadOnlyList<CourseAnnouncementItemDto>>;

public sealed class GetInstructorAnnouncementsQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetInstructorAnnouncementsQuery, IReadOnlyList<CourseAnnouncementItemDto>>
{
    public async ValueTask<IReadOnlyList<CourseAnnouncementItemDto>> Handle(GetInstructorAnnouncementsQuery request, CancellationToken ct)
    {
        var isAdmin = currentUser.IsInRole(AppRoles.Admin);
        var userId = currentUser.UserId ?? string.Empty;

        return await dbContext.CourseAnnouncements
            .AsNoTracking()
            .Where(a => a.Course != null && (isAdmin || (a.Course.InstructorProfile != null && a.Course.InstructorProfile.ApplicationUserId == userId)))
            .OrderByDescending(a => a.IsPinned)
            .ThenByDescending(a => a.CreatedAtUtc)
            .Take(200)
            .Select(a => new CourseAnnouncementItemDto(
                a.Id, a.CourseId, a.Course!.TitleEn, a.Course.TitleAr, a.Title, a.Content, a.IsPinned, a.CreatedAtUtc))
            .ToListAsync(ct);
    }
}

// ═══════════════════════ Publish an announcement ═══════════════════════

public sealed record CreateCourseAnnouncementCommand(Guid CourseId, string Title, string Content, bool IsPinned) : ICommand<Guid>;

public sealed class CreateCourseAnnouncementCommandValidator : AbstractValidator<CreateCourseAnnouncementCommand>
{
    public CreateCourseAnnouncementCommandValidator()
    {
        RuleFor(x => x.CourseId).NotEqual(Guid.Empty);
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Content).NotEmpty().MaximumLength(4000);
    }
}

public sealed class CreateCourseAnnouncementCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IClassroomAccess classroomAccess,
    IRealtimeNotificationService notifications,
    IUserDirectory userDirectory,
    IOptions<AppOptions> appOptions)
    : ICommandHandler<CreateCourseAnnouncementCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateCourseAnnouncementCommand request, CancellationToken ct)
    {
        await classroomAccess.EnsureCourseInstructorAsync(currentUser.UserId ?? string.Empty, request.CourseId, ct);

        var announcement = new CourseAnnouncement(request.CourseId, request.Title.Trim(), request.Content.Trim(), request.IsPinned);
        await dbContext.CourseAnnouncements.AddAsync(announcement, ct);

        var course = await dbContext.Courses.AsNoTracking()
            .Where(c => c.Id == request.CourseId)
            .Select(c => new { c.TitleEn, c.TitleAr, c.Slug })
            .FirstAsync(ct);
        var studentIds = await dbContext.Enrollments
            .AsNoTracking()
            .Where(e => e.CourseId == request.CourseId)
            .Select(e => e.StudentUserId)
            .Distinct()
            .ToListAsync(ct);

        // An email to each enrolled student in their language (through the Outbox, with the announcement in the same transaction): an offline student used to not know about the announcement.
        foreach (var contact in await userDirectory.GetContactsAsync(studentIds, ct))
        {
            var ar = contact.PrefersArabic ?? false;
            var classroomUrl = appOptions.Value.BuildAbsoluteUrl($"/student/classroom/{course.Slug}", ar);
            await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildGenericNotificationEmail(
                contact.Email,
                ar ? $"إعلان في «{course.TitleAr}»: {announcement.Title}" : $"Announcement in {course.TitleEn}: {announcement.Title}",
                eyebrow: ar ? "إعلان الدورة" : "Course announcement",
                heading: announcement.Title,
                bodyText: announcement.Content,
                ctaLabel: ar ? "فتح قاعة الدراسة" : "Open the classroom",
                ctaUrl: classroomUrl,
                isArabic: ar), ct);
        }

        var noticeEn = $"{course.TitleEn}: {announcement.Title}";
        var noticeAr = $"{course.TitleAr}: {announcement.Title}";
        NoticeInbox.Add(dbContext, studentIds, "CourseAnnouncement", noticeEn, noticeAr, $"/student/classroom/{course.Slug}", request.CourseId);

        await dbContext.SaveChangesAsync(ct);

        // One real-time notification to all connected students.
        await notifications.NotifyUsersAsync(studentIds, "CourseAnnouncement", noticeEn, noticeAr, ct);

        return announcement.Id;
    }
}

// ═══════════════════════ Edit an announcement ═══════════════════════

/// <summary>One announcement for its edit page. <see cref="RowVersion"/> goes back with the form (an instructor and an admin may both edit).</summary>
public sealed record CourseAnnouncementEditDto(
    Guid Id,
    Guid CourseId,
    string CourseTitleEn,
    string CourseTitleAr,
    string Title,
    string Content,
    bool IsPinned,
    byte[]? RowVersion);

public sealed record GetCourseAnnouncementForEditQuery(Guid AnnouncementId) : IQuery<CourseAnnouncementEditDto>;

public sealed class GetCourseAnnouncementForEditQueryValidator : AbstractValidator<GetCourseAnnouncementForEditQuery>
{ public GetCourseAnnouncementForEditQueryValidator() => RuleFor(x => x.AnnouncementId).Id(); }

public sealed class GetCourseAnnouncementForEditQueryHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IClassroomAccess classroomAccess)
    : IQueryHandler<GetCourseAnnouncementForEditQuery, CourseAnnouncementEditDto>
{
    public async ValueTask<CourseAnnouncementEditDto> Handle(GetCourseAnnouncementForEditQuery request, CancellationToken ct)
    {
        var item = await dbContext.CourseAnnouncements.AsNoTracking()
            .Where(a => a.Id == request.AnnouncementId)
            .Select(a => new CourseAnnouncementEditDto(
                a.Id, a.CourseId, a.Course!.TitleEn, a.Course.TitleAr, a.Title, a.Content, a.IsPinned, a.RowVersion))
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(CourseAnnouncement), request.AnnouncementId);

        // Ownership is checked on the announcement's own course, never on a value the browser sends.
        await classroomAccess.EnsureCourseInstructorAsync(currentUser.UserId ?? string.Empty, item.CourseId, ct);
        return item;
    }
}

/// <summary>Changes the text and the pin. The students are not told again: the announcement they got stays as it was sent.</summary>
public sealed record UpdateCourseAnnouncementCommand(Guid AnnouncementId, string Title, string Content, bool IsPinned, byte[]? RowVersion)
    : ICommand<bool>;

public sealed class UpdateCourseAnnouncementCommandValidator : AbstractValidator<UpdateCourseAnnouncementCommand>
{
    public UpdateCourseAnnouncementCommandValidator()
    {
        RuleFor(x => x.AnnouncementId).Id();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Content).NotEmpty().MaximumLength(4000);
    }
}

public sealed class UpdateCourseAnnouncementCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IClassroomAccess classroomAccess)
    : ICommandHandler<UpdateCourseAnnouncementCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateCourseAnnouncementCommand request, CancellationToken ct)
    {
        var item = await dbContext.CourseAnnouncements.FirstOrDefaultAsync(a => a.Id == request.AnnouncementId, ct)
            ?? throw new NotFoundException(nameof(CourseAnnouncement), request.AnnouncementId);

        await classroomAccess.EnsureCourseInstructorAsync(currentUser.UserId ?? string.Empty, item.CourseId, ct);

        dbContext.ExpectRowVersion(item, request.RowVersion);
        item.Update(request.Title, request.Content, request.IsPinned);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// ═══════════════════════ Delete an announcement ═══════════════════════

public sealed record DeleteCourseAnnouncementCommand(Guid AnnouncementId) : ICommand<bool>;

public sealed class DeleteCourseAnnouncementCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IClassroomAccess classroomAccess)
    : ICommandHandler<DeleteCourseAnnouncementCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteCourseAnnouncementCommand request, CancellationToken ct)
    {
        var item = await dbContext.CourseAnnouncements.FirstOrDefaultAsync(a => a.Id == request.AnnouncementId, ct)
            ?? throw new NotFoundException(nameof(CourseAnnouncement), request.AnnouncementId);

        // Ownership is checked on the announcement's own course, not on a value the browser sends
        await classroomAccess.EnsureCourseInstructorAsync(currentUser.UserId ?? string.Empty, item.CourseId, ct);

        item.MarkDeleted();
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

public sealed class DeleteCourseAnnouncementCommandValidator : AbstractValidator<DeleteCourseAnnouncementCommand>
{ public DeleteCourseAnnouncementCommandValidator() => RuleFor(x => x.AnnouncementId).Id(); }
