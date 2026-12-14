using Madarik.Application.Features.Courses.DTOs;
using Madarik.Application.Features.Instructors.DTOs;

namespace Madarik.WebUI.Models.Instructors;

/// <summary>The instructor profile page: the person and the published courses they teach.</summary>
public sealed record InstructorProfileViewModel(InstructorCardDto Instructor, IReadOnlyList<CourseCardDto> Courses);
