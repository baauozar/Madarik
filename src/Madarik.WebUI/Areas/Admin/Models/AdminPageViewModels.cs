using System.ComponentModel.DataAnnotations;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Blog.DTOs;
using Madarik.Application.Features.Courses.DTOs;
using Madarik.Application.Features.Instructors.DTOs;
using Madarik.Domain.Enums;

using Madarik.WebUI.Helpers;

namespace Madarik.WebUI.Areas.Admin.Models;

public sealed class RejectApplicationFormViewModel
{
    [RequiredId]
    public Guid ApplicationId { get; set; }

    [Required(ErrorMessage = "Val_Required")]
    [MinLength(5)]
    [MaxLength(1000)]
    public string Reason { get; set; } = string.Empty;
}

public sealed class AdminApplicationsPageViewModel
{
    public IReadOnlyList<InstructorApplicationItemDto> Items { get; init; } = Array.Empty<InstructorApplicationItemDto>();
    public InstructorApplicationStatus? FilterStatus { get; init; }
    public int CurrentPage { get; init; } = 1;
    public int TotalPages { get; init; } = 1;
}

public sealed class AdminCoursesPageViewModel
{
    public IReadOnlyList<CourseWithCurriculumDto> Courses { get; init; } = Array.Empty<CourseWithCurriculumDto>();
    public IReadOnlyList<CategoryHierarchyDto> AllCategories { get; init; } = Array.Empty<CategoryHierarchyDto>();
    public IReadOnlyList<InstructorCardDto> AllInstructors { get; init; } = Array.Empty<InstructorCardDto>();
    public CourseStatus? FilterStatus { get; init; }
    public int CurrentPage { get; init; } = 1;
    public int TotalPages { get; init; } = 1;
}

/// <summary>The articles page: one page of articles (not just the last 20) and the categories for a new article form.</summary>
public sealed record AdminBlogPageViewModel(
    PagedResultDto<BlogPostSummaryDto> Posts,
    IReadOnlyList<CategoryHierarchyDto> Categories);
