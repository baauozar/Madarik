using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Instructors.DTOs;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Infrastructure.Repositories;

public sealed class InstructorReadRepository(AppDbContext dbContext) : IInstructorReadRepository
{
    public async Task<IReadOnlyList<InstructorCardDto>> GetAllInstructorsAsync(CancellationToken ct = default)
    {
        return await dbContext.InstructorProfiles
            .AsNoTracking()
            .OrderBy(i => i.FullNameEn)
            .Select(i => new InstructorCardDto(
                i.Id,
                i.FullNameEn,
                i.FullNameAr,
                i.TitleEn,
                i.TitleAr,
                i.BioSummaryEn,
                i.BioSummaryAr,
                i.BioFullEn,
                i.BioFullAr,
                i.PhotoUrl,
                // Public pages count and rate published courses only: drafts were counted as "published courses".
                i.Courses.Where(c => c.Status == CourseStatus.Published).SelectMany(c => c.Reviews).Any()
                    ? (decimal)i.Courses.Where(c => c.Status == CourseStatus.Published).SelectMany(c => c.Reviews).Average(r => r.Rating)
                    : 0m,
                i.Courses.Count(c => c.Status == CourseStatus.Published)))
            .ToListAsync(ct);
    }

    public async Task<InstructorCardDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        return await dbContext.InstructorProfiles
            .AsNoTracking()
            .Where(i => i.Id == id)
            .Select(i => new InstructorCardDto(
                i.Id,
                i.FullNameEn,
                i.FullNameAr,
                i.TitleEn,
                i.TitleAr,
                i.BioSummaryEn,
                i.BioSummaryAr,
                i.BioFullEn,
                i.BioFullAr,
                i.PhotoUrl,
                // Public pages count and rate published courses only: drafts were counted as "published courses".
                i.Courses.Where(c => c.Status == CourseStatus.Published).SelectMany(c => c.Reviews).Any()
                    ? (decimal)i.Courses.Where(c => c.Status == CourseStatus.Published).SelectMany(c => c.Reviews).Average(r => r.Rating)
                    : 0m,
                i.Courses.Count(c => c.Status == CourseStatus.Published)))
            .FirstOrDefaultAsync(ct);
    }
}
