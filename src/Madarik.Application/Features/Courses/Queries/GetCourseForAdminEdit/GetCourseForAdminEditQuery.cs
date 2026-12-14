using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Courses.DTOs;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Courses.Queries.GetCourseForAdminEdit;

// The admin's "Edit details" form (/admin/courses/{id}/edit): the same fields as the instructor's detail form, for a course in any
// status (a deleted course stays hidden by the soft-delete filter). Admin only: anyone else, owner included, gets "not found".

/// <summary>A course as loaded into the admin edit form.</summary>
/// <param name="RowVersion">The course's form token (its EditVersion): the form posts it back and the update rejects a stale one.</param>
public sealed record AdminCourseEditDto(
    Guid Id,
    CourseStatus Status,
    string Slug,
    string TitleEn,
    string TitleAr,
    string DescriptionEn,
    string DescriptionAr,
    decimal Price,
    string ThumbnailUrl,
    string PromoVideoEmbedUrl,
    Guid CategoryId,
    bool SequentialLectures,
    bool CapstoneEnabled,
    string? CapstoneBriefEn,
    string? CapstoneBriefAr,
    string InstructorNameEn,
    string InstructorNameAr,
    byte[] RowVersion) : ICourseDetailsFields;

public sealed record GetCourseForAdminEditQuery(Guid CourseId) : IQuery<AdminCourseEditDto>;

public sealed class GetCourseForAdminEditQueryHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser) : IQueryHandler<GetCourseForAdminEditQuery, AdminCourseEditDto>
{
    public async ValueTask<AdminCourseEditDto> Handle(GetCourseForAdminEditQuery request, CancellationToken ct)
    {
        if (!currentUser.IsAdmin) throw new NotFoundException(nameof(Course), request.CourseId);

        var course = await dbContext.Courses
            .AsNoTracking()
            .Where(c => c.Id == request.CourseId)
            .Select(c => new
            {
                c.Id,
                c.Status,
                c.Slug,
                c.TitleEn,
                c.TitleAr,
                c.DescriptionEn,
                c.DescriptionAr,
                c.Price,
                c.ThumbnailUrl,
                c.PromoVideoEmbedUrl,
                c.CategoryId,
                c.SequentialLectures,
                c.CapstoneEnabled,
                c.CapstoneBriefEn,
                c.CapstoneBriefAr,
                c.EditVersion,
                InstructorNameEn = c.InstructorProfile == null ? "" : c.InstructorProfile.FullNameEn,
                InstructorNameAr = c.InstructorProfile == null ? "" : c.InstructorProfile.FullNameAr
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(Course), request.CourseId);

        return new AdminCourseEditDto(
            course.Id, course.Status, course.Slug, course.TitleEn, course.TitleAr, course.DescriptionEn, course.DescriptionAr,
            course.Price, course.ThumbnailUrl, course.PromoVideoEmbedUrl, course.CategoryId, course.SequentialLectures,
            course.CapstoneEnabled, course.CapstoneBriefEn, course.CapstoneBriefAr,
            course.InstructorNameEn, course.InstructorNameAr, course.EditVersion.ToByteArray());
    }
}

public sealed class GetCourseForAdminEditQueryValidator : AbstractValidator<GetCourseForAdminEditQuery>
{ public GetCourseForAdminEditQueryValidator() => RuleFor(x => x.CourseId).Id(); }
