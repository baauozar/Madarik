using FluentValidation;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;

namespace Madarik.Application.Features.Instructors.Commands.CreateInstructor;

public sealed class CreateInstructorCommandValidator : AbstractValidator<CreateInstructorCommand>
{
    public CreateInstructorCommandValidator()
    {
        RuleFor(x => x.FullNameEn).NotEmpty().MaximumLength(InstructorProfileLimits.FullNameMax).PersonName();
        RuleFor(x => x.FullNameAr).NotEmpty().MaximumLength(InstructorProfileLimits.FullNameMax).PersonName();
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(InstructorProfileLimits.TitleMax).NoBidiControls();
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(InstructorProfileLimits.TitleMax).NoBidiControls();
        RuleFor(x => x.BioSummaryEn).NotEmpty().MinimumLength(InstructorProfileLimits.BioSummaryMin).MaximumLength(InstructorProfileLimits.BioSummaryMax).NoBidiControls();
        RuleFor(x => x.BioSummaryAr).NotEmpty().MinimumLength(InstructorProfileLimits.BioSummaryMin).MaximumLength(InstructorProfileLimits.BioSummaryMax).NoBidiControls();
        RuleFor(x => x.BioFullEn).MaximumLength(InstructorProfileLimits.BioFullMax).NoBidiControls();
        RuleFor(x => x.BioFullAr).MaximumLength(InstructorProfileLimits.BioFullMax).NoBidiControls();
        RuleFor(x => x.PhotoUrl!).SiteRelativeImageUrl().When(x => !string.IsNullOrWhiteSpace(x.PhotoUrl));   // empty = no photo
    }
}
