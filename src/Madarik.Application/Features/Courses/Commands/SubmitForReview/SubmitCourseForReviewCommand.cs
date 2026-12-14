using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Events;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Courses.Commands.SubmitForReview;

public sealed record SubmitCourseForReviewCommand(Guid CourseId) : ICommand<bool>;

public sealed class SubmitCourseForReviewCommandValidator : AbstractValidator<SubmitCourseForReviewCommand>
{
    public SubmitCourseForReviewCommandValidator()
    {
        RuleFor(x => x.CourseId).NotEqual(Guid.Empty);
    }
}

public sealed class SubmitCourseForReviewCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IUserDirectory userDirectory,
    IRealtimeNotificationService notifications,
    IOptions<AppOptions> appOptions) : ICommandHandler<SubmitCourseForReviewCommand, bool>
{
    public async ValueTask<bool> Handle(SubmitCourseForReviewCommand request, CancellationToken cancellationToken)
    {
        var ct = cancellationToken;
        var course = await dbContext.Courses
            .Include(c => c.InstructorProfile)
            .Include(c => c.Sections)
                .ThenInclude(s => s.Lectures)
            .FirstOrDefaultAsync(c => c.Id == request.CourseId, ct);

        if (course is null)
            throw new NotFoundException(nameof(Course), request.CourseId);

        if (!currentUser.CanManageCourse(course))
        {
            throw new NotFoundException(nameof(Course), request.CourseId);
        }

        course.SubmitForReview(); // the quality gate and the transition rule are inside the entity

        var sections = course.Sections.Count;
        var lessons = course.Sections.Sum(s => s.Lectures.Count);
        foreach (var adminEmail in await userDirectory.GetEmailsInRoleAsync(AppRoles.Admin, ct))
        {
            var ar = await userDirectory.PrefersArabicAsync(adminEmail, ct) ?? false;
            var title = ar ? course.TitleAr : course.TitleEn;
            await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildGenericNotificationEmail(
                adminEmail,
                ar ? $"دورة بانتظار المراجعة: {title}" : $"Course pending review: {title}",
                eyebrow: ar ? "قائمة مراجعة الدورات" : "Course review queue",
                heading: title,
                bodyText: ar
                    ? $"أُرسلت دورة لمراجعة النشر (عدد الأقسام: {sections}، عدد الدروس: {lessons})."
                    : $"A course was submitted for publication review ({sections} sections, {lessons} lessons).",
                ctaLabel: ar ? "فتح قائمة المراجعة" : "Open review queue",
                ctaUrl: appOptions.Value.BuildAbsoluteUrl("/admin/courses?status=PendingReview", ar),
                isArabic: ar), ct);
        }

        await dbContext.SaveChangesAsync(ct);
        await notifications.BroadcastToAdminsAsync("CourseSubmittedForReview",
            $"New course pending review: {course.TitleEn}", $"دورة جديدة بانتظار المراجعة: {course.TitleAr}", ct);
        return true;
    }
}
