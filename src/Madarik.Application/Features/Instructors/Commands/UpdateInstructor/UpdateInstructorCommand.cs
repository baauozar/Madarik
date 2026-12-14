using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Instructors.Commands.UpdateInstructor;

public sealed record UpdateInstructorCommand(
    Guid InstructorId,
    string FullNameEn,
    string FullNameAr,
    string TitleEn,
    string TitleAr,
    string BioSummaryEn,
    string BioSummaryAr,
    string BioFullEn,
    string BioFullAr,
    string? PhotoUrl,
    byte[]? RowVersion) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class UpdateInstructorCommandValidator : AbstractValidator<UpdateInstructorCommand>
{
    public UpdateInstructorCommandValidator()
    {
        RuleFor(x => x.InstructorId).NotEqual(Guid.Empty);
        RuleFor(x => x.FullNameEn).NotEmpty().MaximumLength(InstructorProfileLimits.FullNameMax).PersonName();
        RuleFor(x => x.FullNameAr).NotEmpty().MaximumLength(InstructorProfileLimits.FullNameMax).PersonName();
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(InstructorProfileLimits.TitleMax).NoBidiControls();
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(InstructorProfileLimits.TitleMax).NoBidiControls();
        RuleFor(x => x.BioSummaryEn).NotEmpty().MinimumLength(InstructorProfileLimits.BioSummaryMin).MaximumLength(InstructorProfileLimits.BioSummaryMax).NoBidiControls();
        RuleFor(x => x.BioSummaryAr).NotEmpty().MinimumLength(InstructorProfileLimits.BioSummaryMin).MaximumLength(InstructorProfileLimits.BioSummaryMax).NoBidiControls();
        RuleFor(x => x.BioFullEn).MaximumLength(InstructorProfileLimits.BioFullMax).NoBidiControls();
        RuleFor(x => x.BioFullAr).MaximumLength(InstructorProfileLimits.BioFullMax).NoBidiControls();
        RuleFor(x => x.PhotoUrl!).SiteRelativeImageUrl().When(x => !string.IsNullOrWhiteSpace(x.PhotoUrl));   // empty keeps the current photo
    }
}

public sealed class UpdateInstructorCommandHandler(IAppDbContext dbContext)
    : ICommandHandler<UpdateInstructorCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateInstructorCommand request, CancellationToken cancellationToken)
    {
        var instructor = await dbContext.InstructorProfiles
            .FirstOrDefaultAsync(i => i.Id == request.InstructorId, cancellationToken);

        if (instructor is null)
            return false;
        dbContext.ExpectRowVersion(instructor, request.RowVersion);

        instructor.UpdateProfile(
            request.FullNameEn,
            request.FullNameAr,
            request.TitleEn,
            request.TitleAr,
            request.BioSummaryEn,
            request.BioSummaryAr,
            request.BioFullEn,
            request.BioFullAr,
            request.PhotoUrl);

        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }
}
