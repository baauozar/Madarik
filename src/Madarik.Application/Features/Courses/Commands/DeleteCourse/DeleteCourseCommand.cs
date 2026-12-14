using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Commands.DeleteCourse;

public sealed record DeleteCourseCommand(Guid CourseId) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class DeleteCourseCommandValidator : AbstractValidator<DeleteCourseCommand>
{
    public DeleteCourseCommandValidator()
    {
        RuleFor(x => x.CourseId).NotEqual(Guid.Empty);
    }
}

public sealed class DeleteCourseCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser) : ICommandHandler<DeleteCourseCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteCourseCommand request, CancellationToken cancellationToken)
    {
        var course = await dbContext.Courses
            .Include(c => c.InstructorProfile)
            .FirstOrDefaultAsync(c => c.Id == request.CourseId, cancellationToken);

        if (course is null)
            throw new NotFoundException(nameof(Course), request.CourseId);

        if (!currentUser.CanManageCourse(course))
        {
            throw new NotFoundException(nameof(Course), request.CourseId);
        }

        // A published course that visitors see: the instructor cannot take it down alone; the admin archives or deletes it.
        if (course.Status == CourseStatus.Published && !currentUser.IsAdmin)
            throw new BusinessRuleException(
                "A published course can only be removed by an admin. Ask an admin to archive it.",
                "الدورة المنشورة لا يحذفها إلا المدير. اطلب منه أرشفتها.");

        // A course with enrolled students is not deleted: deleting used to hide content they paid for, and their certificates. Archiving stops sales and keeps their access.
        var activeStudents = await dbContext.Enrollments.CountAsync(e => e.CourseId == course.Id, cancellationToken);
        if (activeStudents > 0)
            throw new BusinessRuleException(
                $"This course has {activeStudents} enrolled student(s). Archive it instead of deleting.",
                "في هذه الدورة طلاب ملتحقون. استخدم الأرشفة بدل الحذف.");

        course.MarkDeleted();
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }
}
