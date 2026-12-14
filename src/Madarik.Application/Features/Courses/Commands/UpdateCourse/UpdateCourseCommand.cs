using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Models;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Commands.UpdateCourse;

public sealed record UpdateCourseCommand(
    Guid CourseId,
    string TitleEn,
    string TitleAr,
    // A custom link; null or empty = the course link stays as it is (the instructor's form does not send it).
    string? Slug,
    string DescriptionEn,
    string DescriptionAr,
    decimal Price,
    string ThumbnailUrl,
    string PromoVideoEmbedUrl,
    Guid CategoryId,
    // The version the edit form carried: saving an old version is rejected instead of overwriting a newer edit.
    byte[]? RowVersion,
    // Admin only; null = no change (the edit form does not send them, so saving used to wipe the instructor and "featured").
    Guid? InstructorProfileId = null,
    bool? IsPopular = null,
    // A new cover image (optional): it replaces ThumbnailUrl only after the permission check.
    FileUpload? ThumbnailUpload = null,
    // Learning rules (lesson order and final project); null = no change.
    bool? SequentialLectures = null,
    bool? CapstoneEnabled = null,
    string? CapstoneBriefEn = null,
    string? CapstoneBriefAr = null) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class UpdateCourseCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    ISecureFileStorageService fileStorage) : ICommandHandler<UpdateCourseCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateCourseCommand request, CancellationToken cancellationToken)
    {
        var course = await dbContext.Courses
            .Include(c => c.InstructorProfile)
            .FirstOrDefaultAsync(c => c.Id == request.CourseId, cancellationToken);

        if (course is null)
            throw new NotFoundException(nameof(Course), request.CourseId);

        bool isAdmin = currentUser.IsInRole(AppRoles.Admin);
        if (!currentUser.CanManageCourse(course))
            throw new NotFoundException(nameof(Course), request.CourseId);

        dbContext.ExpectRowVersion(course, request.RowVersion);

        var categoryExists = await dbContext.Categories
            .AsNoTracking()
            .AnyAsync(c => c.Id == request.CategoryId, cancellationToken);
        if (!categoryExists)
            throw new NotFoundException(nameof(Category), request.CategoryId);

        var targetInstructorId = course.InstructorProfileId;
        if (isAdmin && request.InstructorProfileId is { } requestedInstructorId && requestedInstructorId != Guid.Empty &&
            requestedInstructorId != course.InstructorProfileId)
        {
            var instructorExists = await dbContext.InstructorProfiles
                .AsNoTracking()
                .AnyAsync(i => i.Id == requestedInstructorId, cancellationToken);
            if (!instructorExists)
                throw new NotFoundException(nameof(InstructorProfile), requestedInstructorId);
            targetInstructorId = requestedInstructorId;
        }

        // "Featured" is the admin's decision alone: an instructor cannot raise their course to the home page, and an ordinary save does not cancel the admin's choice.
        var isPopular = isAdmin && request.IsPopular.HasValue ? request.IsPopular.Value : course.IsPopular;

        // Upload after the ownership and category checks: an instructor who does not own the course cannot write a file to disk.
        var previousThumbnail = course.ThumbnailUrl;
        var thumbnailUrl = request.ThumbnailUrl;
        string? uploadedThumbnail = null;
        if (request.ThumbnailUpload is not { Length: > 0 } &&
            ContentRules.IsUploadedFilePath(request.ThumbnailUrl) &&
            !string.Equals(request.ThumbnailUrl.Trim(), previousThumbnail, StringComparison.Ordinal))
        {
            // An uploaded file becomes a cover only by being uploaded here: a typed path could be another course's cover and would be deleted when the cover is changed later.
            throw new BusinessRuleException(
                "Upload the cover image instead of typing the path of an uploaded file.",
                "ارفع صورة الغلاف بدل كتابة عنوان الملف المرفوع.");
        }

        if (request.ThumbnailUpload is { Length: > 0 } upload)
        {
            thumbnailUrl = uploadedThumbnail = await fileStorage.SaveSecureImageAsync(
                upload.Content, upload.FileName, upload.Length, "courses", cancellationToken);
        }

        try
        {
            course.UpdateDetails(
                request.TitleEn,
                request.TitleAr,
                request.Slug,
                request.DescriptionEn,
                request.DescriptionAr,
                request.Price,
                thumbnailUrl,
                request.PromoVideoEmbedUrl,
                request.CategoryId,
                targetInstructorId,
                isPopular);

            if (request.SequentialLectures.HasValue || request.CapstoneEnabled.HasValue)
            {
                course.SetLearningRules(
                    request.SequentialLectures ?? course.SequentialLectures,
                    request.CapstoneEnabled ?? course.CapstoneEnabled,
                    request.CapstoneBriefEn,
                    request.CapstoneBriefAr);
            }

            if (!isAdmin)
                course.RequireReReviewAfterInstructorEdit();

            // The unique index excludes soft-deleted rows, so the check uses the ordinary query filter (the link of a deleted course is available).
            // The Arabic link is set once, at creation, so an edit can only clash on the English one.
            if (await CourseTitleClash.FindAsync(dbContext, course.Id, course.Slug, slugAr: "", cancellationToken) is { } clash)
                throw clash;

            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch when (uploadedThumbnail is not null)
        {
            // The save failed (an entity rule, a conflict, the database): nobody points to the new file.
            await fileStorage.DeleteUploadedImageAsync(uploadedThumbnail, CancellationToken.None);
            throw;
        }

        // The old cover is no longer used after the save (seeded images in /img are not deleted). Old data may share a file between two courses,
        // so a file that is still another course's cover is not deleted (even a soft-deleted one, since it could be restored).
        if (uploadedThumbnail is not null && previousThumbnail != uploadedThumbnail &&
            !await dbContext.Courses.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(c => c.Id != course.Id && c.ThumbnailUrl == previousThumbnail, CancellationToken.None))
            await fileStorage.DeleteUploadedImageAsync(previousThumbnail, CancellationToken.None);

        return true;
    }
}

public sealed class UpdateCourseCommandValidator : AbstractValidator<UpdateCourseCommand>
{
    public UpdateCourseCommandValidator()
    {
        RuleFor(x => x.CourseId).NotEqual(Guid.Empty);
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(180);
        RuleFor(x => x.TitleAr).NotEmpty().MaximumLength(180);
        RuleFor(x => x.Slug).MaximumLength(180);
        RuleFor(x => x.DescriptionEn).NotEmpty().MinimumLength(20).MaximumLength(4000);
        RuleFor(x => x.DescriptionAr).NotEmpty().MinimumLength(20).MaximumLength(4000);
        RuleFor(x => x.Price).GreaterThanOrEqualTo(0m).LessThanOrEqualTo(10000m);
        RuleFor(x => x.CategoryId).NotEqual(Guid.Empty);
        RuleFor(x => x.ThumbnailUrl).SiteRelativeImageUrl();
        RuleFor(x => x.PromoVideoEmbedUrl)
            .NotEmpty()
            .Must(VideoEmbedAllowlist.IsAllowed)
            .WithText("Val_PromoVideoUrl", "Promo video URL must start with https://www.youtube-nocookie.com/embed/ or https://player.vimeo.com/video/.");
        When(x => x.CapstoneEnabled == true, () =>
        {
            RuleFor(x => x.CapstoneBriefEn).NotEmpty().Length(Course.CapstoneBriefMinLength, Course.CapstoneBriefMaxLength);
            RuleFor(x => x.CapstoneBriefAr).NotEmpty().Length(Course.CapstoneBriefMinLength, Course.CapstoneBriefMaxLength);
        });
        RuleFor(x => x.CapstoneBriefEn).MaximumLength(Course.CapstoneBriefMaxLength);
        RuleFor(x => x.CapstoneBriefAr).MaximumLength(Course.CapstoneBriefMaxLength);
        When(x => x.ThumbnailUpload is not null, () =>
        {
            RuleFor(x => x.ThumbnailUpload!.Length)
                .GreaterThan(0)
                .LessThanOrEqualTo(5 * 1024 * 1024)
                .WithText("Val_ThumbnailSize", "Thumbnail image size must not exceed 5 MB.");
        });
    }
}
