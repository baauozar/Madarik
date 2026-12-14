using Madarik.Application.Features.Instructors.DTOs;

namespace Madarik.Application.Common.Interfaces
{
    public interface IInstructorReadRepository
    {
        Task<IReadOnlyList<InstructorCardDto>> GetAllInstructorsAsync(CancellationToken ct = default);
        Task<InstructorCardDto?> GetByIdAsync(Guid id, CancellationToken ct = default);
    }
}
