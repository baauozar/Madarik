using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Commands.SetPopular;

/// <summary>
/// Features or unfeatures an existing course on the home page (admin only). The flag could be set only when the admin
/// created a course, so a course made by an instructor could never be featured afterwards.
/// </summary>
public sealed record SetCoursePopularCommand(Guid CourseId, bool IsPopular) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class SetCoursePopularCommandValidator : AbstractValidator<SetCoursePopularCommand>
{
    public SetCoursePopularCommandValidator() => RuleFor(x => x.CourseId).NotEqual(Guid.Empty);
}

public sealed class SetCoursePopularCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : ICommandHandler<SetCoursePopularCommand, bool>
{
    public async ValueTask<bool> Handle(SetCoursePopularCommand request, CancellationToken ct)
    {
        if (!currentUser.IsInRole(AppRoles.Admin))
            throw new UnauthorizedAccessException("Only administrators can feature a course.");

        var course = await dbContext.Courses.FirstOrDefaultAsync(c => c.Id == request.CourseId, ct)
            ?? throw new NotFoundException(nameof(Course), request.CourseId);

        if (course.IsPopular == request.IsPopular)
            return false;   // nothing changed: the public cache stays

        course.SetPopular(request.IsPopular);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}
