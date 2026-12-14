using System.ComponentModel.DataAnnotations;
using Madarik.WebUI.Helpers;

namespace Madarik.WebUI.Areas.Instructor.Models;

public sealed class CreateSectionFormViewModel
{
    [RequiredId]
    public Guid CourseId { get; set; }

    [Required, StringLength(160, MinimumLength = 3)]
    public string TitleEn { get; set; } = string.Empty;

    [Required, StringLength(160, MinimumLength = 3)]
    public string TitleAr { get; set; } = string.Empty;

    [Range(0, 200)]
    public int DisplayOrder { get; set; } // 0 = added automatically after the last section
}

public sealed class CreateLectureFormViewModel
{
    [RequiredId]
    public Guid CourseId { get; set; }

    [RequiredId]
    public Guid CourseSectionId { get; set; }

    [Required, MaxLength(180)]
    public string TitleEn { get; set; } = string.Empty;

    [Required, MaxLength(180)]
    public string TitleAr { get; set; } = string.Empty;

    // Same pattern as CreateCourseLectureCommandValidator, so a bad value is reported under the field.
    [Required, MaxLength(15), RegularExpression(@"^\d{1,3}:\d{2}$", ErrorMessage = "Val_Duration")]
    public string DurationFormatted { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? VideoEmbedUrl { get; set; }

    public bool IsFreePreview { get; set; }

    [Range(0, 500)]
    public int DisplayOrder { get; set; } // 0 = added automatically after the last lesson in the section
}

public sealed record InstructorCurriculumPageViewModel(
    IReadOnlyList<CourseWithCurriculumDto> MyCourses,
    CourseWithCurriculumDto? ActiveCourse,
    CreateSectionFormViewModel SectionForm,
    CreateLectureFormViewModel LectureForm)
{
    public InstructorCurriculumPageViewModel(
        IReadOnlyList<CourseWithCurriculumDto> myCourses,
        CourseWithCurriculumDto? activeCourse)
        : this(myCourses, activeCourse, new CreateSectionFormViewModel(), new CreateLectureFormViewModel())
    {
    }

    /// <summary>False for an account without an instructor profile: the empty state offers no "create course".</summary>
    public bool CanCreateCourses { get; init; } = true;
}
