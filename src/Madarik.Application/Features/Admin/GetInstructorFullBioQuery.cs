// Simple reads for admin pages.
// They return DTOs with only the fields the page shows, not Domain entities.
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Admin;

/// <summary>The instructor's full bio and current image (so the short edit form does not replace them). null = not found.</summary>
public sealed record GetInstructorFullBioQuery(Guid InstructorId) : IQuery<InstructorFullBioDto?>;

public sealed record InstructorFullBioDto(string? BioFullEn, string? BioFullAr, string? PhotoUrl);

public sealed class GetInstructorFullBioQueryHandler(IAppDbContext dbContext)
    : IQueryHandler<GetInstructorFullBioQuery, InstructorFullBioDto?>
{
    public async ValueTask<InstructorFullBioDto?> Handle(GetInstructorFullBioQuery request, CancellationToken ct)
        => await dbContext.InstructorProfiles
            .AsNoTracking()
            .Where(i => i.Id == request.InstructorId)
            .Select(i => new InstructorFullBioDto(i.BioFullEn, i.BioFullAr, i.PhotoUrl))
            .FirstOrDefaultAsync(ct);
}

public sealed class GetInstructorFullBioQueryValidator : AbstractValidator<GetInstructorFullBioQuery>
{ public GetInstructorFullBioQueryValidator() => RuleFor(x => x.InstructorId).Id(); }
