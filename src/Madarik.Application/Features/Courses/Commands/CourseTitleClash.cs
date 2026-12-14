using FluentValidation.Results;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Microsoft.EntityFrameworkCore;
using ValidationException = Madarik.Application.Common.Exceptions.ValidationException;

namespace Madarik.Application.Features.Courses.Commands;

/// <summary>
/// A course's links come from its titles, and each link is unique. When one is taken, the refusal is a field error on the
/// title it came from (TitleEn or TitleAr), so the form marks that field instead of speaking of a link it does not show.
/// The unique indexes exclude soft-deleted rows, so the check uses the ordinary query filter; an empty Arabic link never
/// collides (the index skips it).
/// </summary>
internal static class CourseTitleClash
{
    public static async Task<ValidationException?> FindAsync(IAppDbContext dbContext, Guid? exceptCourseId, string slugEn, string slugAr,
        CancellationToken ct)
    {
        var others = dbContext.Courses.Where(c => exceptCourseId == null || c.Id != exceptCourseId);
        var failures = new List<ValidationFailure>();
        // Both links share one address space (/courses/{slug} matches either column), so each is checked against both
        // columns: an Arabic link equal to another course's English link would make that address open the wrong course.
        if (await others.AnyAsync(c => c.Slug == slugEn || c.SlugAr == slugEn, ct))
            failures.Add(new ValidationFailure("TitleEn",
                ValidationText.Get("Val_CourseTitleEnTaken", "Another course already has this English title. Change the title.")));
        if (slugAr.Length > 0 && await others.AnyAsync(c => c.SlugAr == slugAr || c.Slug == slugAr, ct))
            failures.Add(new ValidationFailure("TitleAr",
                ValidationText.Get("Val_CourseTitleArTaken", "Another course already has this Arabic title. Change the title.")));
        return failures.Count == 0 ? null : new ValidationException(failures);
    }
}
