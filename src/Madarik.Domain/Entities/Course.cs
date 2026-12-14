using Madarik.Domain.Common;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;

namespace Madarik.Domain.Entities;

public sealed class Course : AuditableEntity, IEditVersioned
{
    public Guid EditVersion { get; set; }

    public string TitleEn { get; private set; } = string.Empty;
    public string TitleAr { get; private set; } = string.Empty;
    public string Slug { get; private set; } = string.Empty;
    public string SlugAr { get; private set; } = string.Empty;
    public string DescriptionEn { get; private set; } = string.Empty;
    public string DescriptionAr { get; private set; } = string.Empty;
    /// <summary>The two titles and the two descriptions after ArabicSearchNormalizer; catalog search matches against it.</summary>
    public string SearchText { get; private set; } = string.Empty;
    public decimal Price { get; private set; }
    public string ThumbnailUrl { get; private set; } = string.Empty;
    public string PromoVideoEmbedUrl { get; private set; } = string.Empty;
    [DenormalizedCounter] public int EnrolledStudentsCount { get; private set; }
    [DenormalizedCounter] public int ReviewsCount { get; private set; }
    /// <summary>
    /// The sum of the lessons' durations (whole minutes, rounded down), the one length every page shows. Derived, never
    /// typed: <see cref="SetDurationFromLessons"/> after every lesson change, so an open course form is not made stale.
    /// </summary>
    [DenormalizedCounter] public int TotalDurationMinutes { get; private set; }
    [DenormalizedCounter] public bool IsPopular { get; private set; }   // featured from the list, not from the edit form
    public string? AdminReviewNotes { get; private set; }

    /// <summary>Lessons open in order: a student cannot open a lesson before completing the ones before it.</summary>
    public bool SequentialLectures { get; private set; }

    /// <summary>The course has a final project: it shows to the student in the classroom with its description, and the student submits its repository for review.</summary>
    public bool CapstoneEnabled { get; private set; }
    public string? CapstoneBriefEn { get; private set; }
    public string? CapstoneBriefAr { get; private set; }

    public const int CapstoneBriefMinLength = 20;
    public const int CapstoneBriefMaxLength = 2000;

    public void SetLearningRules(bool sequentialLectures, bool capstoneEnabled, string? capstoneBriefEn, string? capstoneBriefAr)
    {
        var briefEn = string.IsNullOrWhiteSpace(capstoneBriefEn) ? null : capstoneBriefEn.Trim();
        var briefAr = string.IsNullOrWhiteSpace(capstoneBriefAr) ? null : capstoneBriefAr.Trim();
        if (capstoneEnabled && (briefEn is null || briefAr is null))
            throw new BusinessRuleException(
                "A final project needs a brief in both languages.",
                "المشروع النهائي يحتاج وصفاً باللغتين.");

        SequentialLectures = sequentialLectures;
        CapstoneEnabled = capstoneEnabled;
        CapstoneBriefEn = briefEn;
        CapstoneBriefAr = briefAr;
    }

    public void SetAdminReviewNotes(string? notes)
    {
        AdminReviewNotes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
    }
    public CourseStatus Status { get; private set; } = CourseStatus.Draft;

    public Guid CategoryId { get; private set; }
    public Category? Category { get; private set; }

    public Guid InstructorProfileId { get; private set; }
    public InstructorProfile? InstructorProfile { get; private set; }

    private readonly List<CourseSection> _sections = new();
    public IReadOnlyCollection<CourseSection> Sections => _sections.AsReadOnly();

    private readonly List<CourseReview> _reviews = new();
    public IReadOnlyCollection<CourseReview> Reviews => _reviews.AsReadOnly();

    private readonly List<Enrollment> _enrollments = new();
    public IReadOnlyCollection<Enrollment> Enrollments => _enrollments.AsReadOnly();

    private Course() { }

    public Course(
        string titleEn,
        string titleAr,
        string slug,
        string descriptionEn,
        string descriptionAr,
        decimal price,
        string thumbnailUrl,
        string promoVideoEmbedUrl,
        Guid categoryId,
        Guid instructorProfileId,
        bool isPopular = false,
        int enrolledStudentsCount = 0,
        int totalDurationMinutes = 0,
        CourseStatus status = CourseStatus.Draft)
    {
        UpdateDetails(
            titleEn, titleAr, slug,
            descriptionEn, descriptionAr,
            price, thumbnailUrl, promoVideoEmbedUrl,
            categoryId, instructorProfileId,
            isPopular);

        // A starting value for seeding and tests only; the first lesson change replaces it with the lessons' sum.
        TotalDurationMinutes = Math.Max(0, totalDurationMinutes);
        EnrolledStudentsCount = Math.Max(0, enrolledStudentsCount);
        Status = status;
        SetArabicSlug(titleAr);
    }

    public void SetArabicSlug(string? slugAr) => SlugAr = ArabicSlugToStore(slugAr, TitleAr);

    /// <summary>
    /// The one rule for a course's link, used by the entity and by the duplicate check before saving: a typed link is
    /// normalised and must keep a letter or digit; with none typed the stored link stays (an edit never moves a published
    /// address), and a new course takes its English title's link. An empty result is a rule error, never a silent fallback.
    /// </summary>
    public static string SlugToStore(string? requested, string titleEn, string? current = null)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            var custom = BilingualSlugGenerator.GenerateSlug(requested.AsSpan());
            if (custom.Length == 0)
                throw new BusinessRuleException(
                    "The course link needs at least one letter or digit.",
                    "يحتاج رابط الدورة إلى حرف أو رقم واحد على الأقل.");
            return custom;
        }

        if (!string.IsNullOrEmpty(current))
            return current;

        var fromTitle = BilingualSlugGenerator.GenerateSlug((titleEn ?? string.Empty).AsSpan());
        if (fromTitle.Length == 0)
            throw new BusinessRuleException(
                "The English title needs at least one letter or digit to make the course link.",
                "يحتاج العنوان الإنجليزي إلى حرف أو رقم واحد على الأقل ليصنع رابط الدورة.");
        return fromTitle;
    }

    /// <summary>The Arabic address: typed, else from the Arabic title. Empty is allowed (the page then uses the English link).</summary>
    public static string ArabicSlugToStore(string? requested, string titleAr)
        => BilingualSlugGenerator.GenerateSlug((string.IsNullOrWhiteSpace(requested) ? titleAr ?? string.Empty : requested).AsSpan());

    /// <summary>
    /// The admin's decision on the course status (publish, return to draft, archive, or send back for review).
    /// Publishing goes through the quality gate: a course with no section and lesson is not published. Needs Sections and Lectures loaded.
    /// </summary>
    public void ChangeStatusByAdmin(CourseStatus status)
    {
        if (!Enum.IsDefined(status))
            throw new ArgumentOutOfRangeException(nameof(status));

        if (status == CourseStatus.Published && !HasCurriculum())
        {
            throw new BusinessRuleException(
                "A course cannot be published empty. Add at least 1 section and 1 lesson.",
                "لا يمكن نشر دورة فارغة. أضف قسماً واحداً ودرساً واحداً على الأقل.");
        }

        // Rejection notes belong to the draft: after publishing they used to stay visible to the instructor as if they were a rejection of a published course.
        if (status == CourseStatus.Published)
            SetAdminReviewNotes(null);

        Status = status;
    }

    /// <summary>
    /// The instructor may only move a draft or an archived course to "pending review"; publishing and rejecting belong to the admin.
    /// Clears the previous review notes. Needs Sections and Lectures loaded.
    /// </summary>
    public void SubmitForReview()
    {
        if (!HasCurriculum())
        {
            throw new BusinessRuleException(
                "Add at least 1 section and 1 lesson before submitting the course for review.",
                "أضف قسماً واحداً ودرساً واحداً على الأقل قبل إرسال الدورة للمراجعة.");
        }

        if (Status is not (CourseStatus.Draft or CourseStatus.Archived))
        {
            throw new BusinessRuleException(
                "This course is already under review or published.",
                "الدورة قيد المراجعة أو منشورة بالفعل.");
        }

        SetAdminReviewNotes(null);
        Status = CourseStatus.PendingReview;
    }

    /// <summary>
    /// The content gate shared by the instructor's "submit for review" and the admin's "publish": at least one section with a lesson.
    /// Needs Sections and Lectures loaded; the admin pages read it to disable Publish with the reason.
    /// </summary>
    public bool HasCurriculum() => _sections.Any(s => s.Lectures.Count > 0);

    /// <summary>
    /// An instructor's edit to a published course (its data or its curriculum) sends it back to admin review before new students can see it.
    /// Returns true if the status changed. A draft, a course under review and an archived course are not affected.
    /// </summary>
    /// <summary>
    /// The course's content changed in another row (a section, lesson, quiz or attachment): a new EditVersion, so a page opened
    /// before (the admin's review page, whose Publish/Reject post the version) is refused instead of deciding on content it never showed.
    /// The counters never call this, so enrolments, reviews and featuring still leave open forms valid.
    /// </summary>
    public void CurriculumChanged() => EditVersion = Guid.CreateVersion7();

    public bool RequireReReviewAfterInstructorEdit()
    {
        if (Status != CourseStatus.Published)
            return false;
        Status = CourseStatus.PendingReview;
        return true;
    }

    /// <param name="slug">A custom link that is normalised; empty = the current link stays (and on creation it is derived from the English title).</param>
    public void UpdateDetails(
        string titleEn,
        string titleAr,
        string? slug,
        string descriptionEn,
        string descriptionAr,
        decimal price,
        string thumbnailUrl,
        string promoVideoEmbedUrl,
        Guid categoryId,
        Guid instructorProfileId,
        bool isPopular)
    {
        if (string.IsNullOrWhiteSpace(titleEn) || string.IsNullOrWhiteSpace(titleAr))
            throw new BusinessRuleException("A course needs a title in both languages.", "تحتاج الدورة إلى عنوان باللغتين.");

        // Every check first, then the assignments: a refused call leaves the course as it was.
        var slugToStore = SlugToStore(slug, titleEn.Trim(), Slug);
        if (!VideoEmbedAllowlist.TryNormalize(promoVideoEmbedUrl, out var promoEmbed))
            throw new BusinessRuleException(
                "The promo video must be a YouTube or Vimeo link.",
                "يجب أن يكون فيديو التعريف رابطاً من YouTube أو Vimeo.");

        TitleEn = titleEn.Trim();
        TitleAr = titleAr.Trim();
        Slug = slugToStore;
        DescriptionEn = descriptionEn.Trim();
        DescriptionAr = descriptionAr.Trim();
        Price = Math.Max(0, price);
        ThumbnailUrl = thumbnailUrl.Trim();
        PromoVideoEmbedUrl = promoEmbed;
        CategoryId = categoryId;
        InstructorProfileId = instructorProfileId;
        IsPopular = isPopular;
        SearchText = ArabicSearchNormalizer.Combine(TitleEn, TitleAr, DescriptionEn, DescriptionAr);
    }

    /// <summary>
    /// The course length from its lessons' durations ("m:ss" or "h:mm:ss"; an unreadable one counts as 0). Returns true
    /// if it changed.
    /// </summary>
    public bool SetDurationFromLessons(IEnumerable<string?> lessonDurations)
    {
        var minutes = MinutesFromLessons(lessonDurations);
        if (minutes == TotalDurationMinutes)
            return false;
        TotalDurationMinutes = minutes;
        return true;
    }

    /// <summary>Whole minutes (rounded down) of the summed lesson durations; the seeder uses the same rule.</summary>
    public static int MinutesFromLessons(IEnumerable<string?> lessonDurations)
        => (int)(lessonDurations.Sum(d => (long)(CourseLecture.ParseDurationSeconds(d) ?? 0)) / 60);

    /// <summary>Featured on the home page. Admin only (the command checks the role).</summary>
    public void SetPopular(bool isPopular) => IsPopular = isPopular;

    /// <summary>
    /// A course with a mandatory order: every lesson after the first incomplete lesson is locked (in the order of sections, then lessons).
    /// Needs the sections and their lessons loaded.
    /// </summary>
    public IReadOnlySet<Guid> LockedLectureIds(IReadOnlySet<Guid> completedLectureIds)
    {
        var locked = new HashSet<Guid>();
        if (!SequentialLectures)
            return locked;

        var reachedIncomplete = false;
        foreach (var lecture in _sections.OrderBy(s => s.DisplayOrder)
                     .SelectMany(s => s.Lectures.OrderBy(l => l.DisplayOrder).ThenBy(l => l.Id)))
        {
            if (reachedIncomplete)
                locked.Add(lecture.Id);
            else if (!completedLectureIds.Contains(lecture.Id))
                reachedIncomplete = true;
        }

        return locked;
    }

    public void IncrementEnrollment() => EnrolledStudentsCount++;

    /// <summary>Updated after every new or edited review so it matches the count shown on the course page and the cards.</summary>
    public void SetReviewsCount(int count) => ReviewsCount = Math.Max(0, count);
}
