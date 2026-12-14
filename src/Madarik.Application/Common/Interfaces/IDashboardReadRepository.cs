using Madarik.Application.Features.Courses.DTOs;
using Madarik.Application.Features.Instructors.DTOs;
using Madarik.Domain.Enums;

namespace Madarik.Application.Common.Interfaces
{
    public interface IDashboardReadRepository
    {
        Task<AdminDashboardDto> GetAdminDashboardAsync(CancellationToken ct = default);

        /// <summary>Every category with its course count and row version (cached, tag "categories").</summary>
        Task<IReadOnlyList<CategoryHierarchyDto>> GetAdminCategoriesAsync(CancellationToken ct = default);

        /// <summary>Every instructor for a picker: id, names, course count; no bios (they were read on five admin pages).</summary>
        Task<IReadOnlyList<InstructorCardDto>> GetInstructorOptionsAsync(CancellationToken ct = default);

        /// <summary>All courses for the admin (not only the latest 20), with status filter, search and paging.</summary>
        Task<PagedResultDto<CourseWithCurriculumDto>> GetAdminCoursesPageAsync(
            CourseStatus? status, string? search, int page, int pageSize, CancellationToken ct = default);
        /// <summary>
        /// The instructor's courses for the dashboard and the pickers: course rows with their section and lesson counts,
        /// without the curriculum (<see cref="CourseWithCurriculumDto.Sections"/> is empty). Every instructor page calls it.
        /// </summary>
        Task<InstructorDashboardDto> GetInstructorDashboardAsync(string applicationUserId, CancellationToken ct = default);

        /// <summary>
        /// The dashboard's "Needs you" counts in this instructor's own courses: final projects waiting for review, and
        /// questions neither resolved nor hidden (the question inbox's default filter). Only the dashboard page needs them.
        /// </summary>
        Task<InstructorAttentionCountsDto> GetInstructorAttentionCountsAsync(Guid instructorProfileId, CancellationToken ct = default);

        /// <summary>One of the instructor's courses with its whole curriculum, or null when it is not theirs.</summary>
        Task<CourseWithCurriculumDto?> GetInstructorCourseCurriculumAsync(string applicationUserId, Guid courseId, CancellationToken ct = default);
        Task<StudentDashboardDto> GetStudentDashboardAsync(string studentUserId, CancellationToken ct = default);
    }
}
