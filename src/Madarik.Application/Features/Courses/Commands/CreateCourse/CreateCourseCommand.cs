using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Models;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Commands.CreateCourse;

public sealed record InitialLectureInputDto(
    string TitleEn,
    string TitleAr,
    string DurationFormatted,
    bool IsFreePreview);

public sealed record InitialSectionInputDto(
    string TitleEn,
    string TitleAr,
    IReadOnlyList<InitialLectureInputDto> Lectures);

public sealed record CreateCourseCommand : ICommand<Guid>, IInvalidatesPublicCache
{
    public required string TitleEn { get; init; }
    public required string TitleAr { get; init; }
    public string? CustomSlugEn { get; init; }
    public string? CustomSlugAr { get; init; }
    public required string DescriptionEn { get; init; }
    public required string DescriptionAr { get; init; }
    public required decimal Price { get; init; }
    public FileUpload? ThumbnailUpload { get; init; }
    public string? FallbackThumbnailUrl { get; init; }
    public required string PromoVideoEmbedUrl { get; init; }
    public required Guid CategoryId { get; init; }
    public Guid? TargetInstructorProfileId { get; init; }
    /// <summary>Admin only (ignored for anyone else). Not popular unless the admin ticks it: the default used to be true.</summary>
    public bool IsPopular { get; init; }
    public IReadOnlyList<InitialSectionInputDto> InitialSections { get; init; } = Array.Empty<InitialSectionInputDto>();
}

public sealed class CreateCourseCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    ISecureFileStorageService fileStorageService,
    TimeProvider timeProvider) : ICommandHandler<CreateCourseCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateCourseCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new NotFoundException(nameof(InstructorProfile), "Anonymous");

        var categoryExists = await dbContext.Categories
            .AsNoTracking()
            .AnyAsync(c => c.Id == request.CategoryId, cancellationToken);
        if (!categoryExists)
            throw new NotFoundException(nameof(Category), request.CategoryId);

        Guid resolvedInstructorProfileId;
        if (currentUser.IsInRole(AppRoles.Admin) &&
            request.TargetInstructorProfileId.HasValue &&
            request.TargetInstructorProfileId.Value != Guid.Empty)
        {
            var targetExists = await dbContext.InstructorProfiles
                .AsNoTracking()
                .AnyAsync(i => i.Id == request.TargetInstructorProfileId.Value, cancellationToken);
            if (!targetExists)
                throw new NotFoundException(nameof(InstructorProfile), request.TargetInstructorProfileId.Value);

            resolvedInstructorProfileId = request.TargetInstructorProfileId.Value;
        }
        else
        {
            var myProfile = await dbContext.InstructorProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(i => i.ApplicationUserId == currentUser.UserId, cancellationToken);
            if (myProfile is null)
                throw new NotFoundException(nameof(InstructorProfile), currentUser.UserId);

            resolvedInstructorProfileId = myProfile.Id;
        }

        // Decide the status from the user's permissions (the admin publishes directly, anyone else saves a draft)
        // Every new course starts as a draft, even if the admin created it, so the public never sees a course with no sections or lessons.
        // Publishing happens from the course management screen after passing the quality gate (at least one section + one lesson).
        var initialStatus = CourseStatus.Draft;

        // An uploaded file becomes a cover only by being uploaded here (a typed path could be another instructor's course cover)
        if (request.ThumbnailUpload is not { Length: > 0 } && ContentRules.IsUploadedFilePath(request.FallbackThumbnailUrl))
            throw new BusinessRuleException(
                "Upload the cover image instead of typing the path of an uploaded file.",
                "ارفع صورة الغلاف بدل كتابة عنوان الملف المرفوع.");

        // Pick the default image if no alternative link was sent
        var defaultThumb = string.IsNullOrWhiteSpace(request.FallbackThumbnailUrl)
            ? "/img/courses/course-architecture.svg"
            : request.FallbackThumbnailUrl.Trim();

        // The links the course will store (the entity's own rule), so the duplicate check tests the stored values: a typed
        // link of symbols only used to pass the check and then fall back to an unchecked title link.
        var slugEn = Course.SlugToStore(request.CustomSlugEn, request.TitleEn.Trim());
        var slugAr = Course.ArabicSlugToStore(request.CustomSlugAr, request.TitleAr.Trim());

        // Before uploading the cover: a duplicate link used to fail the save with a 500 error from the unique index and leave the uploaded image orphaned.
        // The index excludes soft-deleted rows, so the check uses the ordinary query filter. An empty Arabic link is never a duplicate
        // (the unique index skips it).
        // The refusal names the title that collided, so the form marks that field (the form has no link field).
        if (await CourseTitleClash.FindAsync(dbContext, null, slugEn, slugAr, cancellationToken) is { } clash)
            throw clash;

        string thumbnailUrl = defaultThumb;

        string? uploadedThumbnail = null;
        if (request.ThumbnailUpload is { Length: > 0 } upload)
        {
            thumbnailUrl = uploadedThumbnail = await fileStorageService.SaveSecureImageAsync(
                upload.Content,
                upload.FileName,
                upload.Length,
                "courses",
                cancellationToken);
        }

        Course course;
        try
        {
            course = new Course(
                request.TitleEn,
                request.TitleAr,
                slugEn,
                request.DescriptionEn,
                request.DescriptionAr,
                request.Price,
                thumbnailUrl,
                request.PromoVideoEmbedUrl,
                request.CategoryId,
                resolvedInstructorProfileId,
                currentUser.IsInRole(AppRoles.Admin) && request.IsPopular,
                enrolledStudentsCount: 0,
                status: initialStatus);

            course.SetArabicSlug(slugAr);

            await dbContext.Courses.AddAsync(course, cancellationToken);
            var lessonDurations = new List<string?>();

            if (request.InitialSections is { Count: > 0 })
            {
                int secOrder = 1;
                foreach (var secInput in request.InitialSections)
                {
                    if (string.IsNullOrWhiteSpace(secInput.TitleEn) && string.IsNullOrWhiteSpace(secInput.TitleAr))
                        continue;

                    var section = new CourseSection(
                        course.Id,
                        string.IsNullOrWhiteSpace(secInput.TitleEn) ? secInput.TitleAr : secInput.TitleEn,
                        string.IsNullOrWhiteSpace(secInput.TitleAr) ? secInput.TitleEn : secInput.TitleAr,
                        secOrder++);

                    await dbContext.CourseSections.AddAsync(section, cancellationToken);

                    if (secInput.Lectures is { Count: > 0 })
                    {
                        int lecOrder = 1;
                        foreach (var lecInput in secInput.Lectures)
                        {
                            if (string.IsNullOrWhiteSpace(lecInput.TitleEn) && string.IsNullOrWhiteSpace(lecInput.TitleAr))
                                continue;

                            var lecture = new CourseLecture(
                                section.Id,
                                string.IsNullOrWhiteSpace(lecInput.TitleEn) ? lecInput.TitleAr : lecInput.TitleEn,
                                string.IsNullOrWhiteSpace(lecInput.TitleAr) ? lecInput.TitleEn : lecInput.TitleAr,
                                string.IsNullOrWhiteSpace(lecInput.DurationFormatted) ? "05:00" : lecInput.DurationFormatted,
                                lecOrder++,
                                lecInput.IsFreePreview);

                            await dbContext.CourseLectures.AddAsync(lecture, cancellationToken);
                            lessonDurations.Add(lecture.DurationFormatted);
                        }
                    }
                }
            }

            course.SetDurationFromLessons(lessonDurations);

            course.AddDomainEvent(new CourseCreatedDomainEvent(
                course.Id,
                course.TitleEn,
                course.TitleAr,
                slugEn,
                slugAr,
                course.Price,
                timeProvider.GetUtcNow().UtcDateTime));

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch when (uploadedThumbnail is not null)
        {
            // The save failed (a rule in the entity, a race on the unique link, the database): nothing points at the new file.
            await fileStorageService.DeleteUploadedImageAsync(uploadedThumbnail, CancellationToken.None);
            throw;
        }

        return course.Id;
    }
}
