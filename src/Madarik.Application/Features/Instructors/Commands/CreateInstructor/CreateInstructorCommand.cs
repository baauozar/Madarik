using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Mediator;

namespace Madarik.Application.Features.Instructors.Commands.CreateInstructor;

public sealed record CreateInstructorCommand(
    string FullNameEn,
    string FullNameAr,
    string TitleEn,
    string TitleAr,
    string BioSummaryEn,
    string BioSummaryAr,
    string BioFullEn,
    string BioFullAr,
    string? PhotoUrl,
    string? ApplicationUserId = null) : ICommand<Guid>, IInvalidatesPublicCache;

public sealed class CreateInstructorCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<CreateInstructorCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateInstructorCommand request, CancellationToken cancellationToken)
    {
        var instructor = new InstructorProfile(
            request.FullNameEn,
            request.FullNameAr,
            request.TitleEn,
            request.TitleAr,
            request.BioSummaryEn,
            request.BioSummaryAr,
            request.BioFullEn,
            request.BioFullAr,
            request.PhotoUrl,
            request.ApplicationUserId);

        await dbContext.InstructorProfiles.AddAsync(instructor, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        return instructor.Id;
    }
}
