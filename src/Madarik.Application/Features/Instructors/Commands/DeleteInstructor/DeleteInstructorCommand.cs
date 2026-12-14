using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Instructors.Commands.DeleteInstructor
{
    public sealed record DeleteInstructorCommand(Guid InstructorId) : ICommand<bool>, IInvalidatesPublicCache;

    public sealed class DeleteInstructorCommandHandler(IAppDbContext dbContext)
        : ICommandHandler<DeleteInstructorCommand, bool>
    {
        public async ValueTask<bool> Handle(DeleteInstructorCommand request, CancellationToken cancellationToken)
        {
            var instructor = await dbContext.InstructorProfiles
                .FirstOrDefaultAsync(i => i.Id == request.InstructorId, cancellationToken);

            if (instructor is null) return false;

            // The courses of a deleted instructor lose their pages (404): they are moved to another instructor or deleted first.
            if (await dbContext.Courses.AnyAsync(c => c.InstructorProfileId == instructor.Id, cancellationToken))
                throw new BusinessRuleException(
                    "This instructor still has courses. Assign them to another instructor or delete them first.",
                    "لهذا المدرّس دورات. انقلها إلى مدرّس آخر أو احذفها أولاً.");

            instructor.MarkDeleted();
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
    }

    public sealed class DeleteInstructorCommandValidator : AbstractValidator<DeleteInstructorCommand>
    { public DeleteInstructorCommandValidator() => RuleFor(x => x.InstructorId).Id(); }
}
