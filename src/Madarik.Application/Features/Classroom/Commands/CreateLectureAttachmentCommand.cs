using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Classroom.Commands;

public sealed record CreateLectureAttachmentCommand(
    Guid CourseLectureId,
    string TitleEn,
    string TitleAr,
    string FileUrl,
    long FileSizeBytes = 0) : ICommand<Guid>, IInvalidatesPublicCache;

public sealed class CreateLectureAttachmentCommandValidator : AbstractValidator<CreateLectureAttachmentCommand>
{
    public CreateLectureAttachmentCommandValidator(IOptions<ClassroomOptions> classroomOptions, IOptions<AppOptions> appOptions)
    {
        var hosts = classroomOptions.Value.AllowedAttachmentHosts;
        var ownHost = AttachmentHostPolicy.HostOf(appOptions.Value.PublicBaseUrl);

        RuleFor(x => x.CourseLectureId).NotEqual(Guid.Empty);
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(180);
        RuleFor(x => x.FileUrl)
            .NotEmpty()
            .MaximumLength(500)
            .Must(IsSafeHttpsAttachmentUrl)
            .WithText("Val_AttachmentHttps", "Attachment link must be an absolute https:// URL without a user name or password.")
            .Must(url => AttachmentHostPolicy.IsAllowed(url, hosts, ownHost))
            .WithText("Val_AttachmentHost", "Attachment links must point to an approved file host ({0}).", string.Join(", ", hosts));
    }

    public static bool IsSafeHttpsAttachmentUrl(string? fileUrl)
    {
        if (string.IsNullOrWhiteSpace(fileUrl) || fileUrl.Length > 500)
            return false;

        if (!Uri.TryCreate(fileUrl.Trim(), UriKind.Absolute, out var uri))
            return false;

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;

        return string.IsNullOrEmpty(uri.UserInfo);
    }
}

public sealed class CreateLectureAttachmentCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IClassroomAccess classroomAccess)
    : ICommandHandler<CreateLectureAttachmentCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateLectureAttachmentCommand request, CancellationToken ct)
    {
        var lecture = await dbContext.CourseLectures
            .Include(l => l.CourseSection)
            .FirstOrDefaultAsync(l => l.Id == request.CourseLectureId, ct);

        if (lecture?.CourseSection is null)
            throw new NotFoundException(nameof(CourseLecture), request.CourseLectureId);

        await classroomAccess.EnsureCourseInstructorAsync(
            currentUser.UserId ?? string.Empty,
            lecture.CourseSection.CourseId,
            ct);

        var attachment = new LectureAttachment(
            request.CourseLectureId,
            request.TitleEn,
            request.TitleAr,
            request.FileUrl.Trim(),
            request.FileSizeBytes);

        await dbContext.LectureAttachments.AddAsync(attachment, ct);
        await dbContext.RequireReReviewIfInstructorEditAsync(currentUser, lecture.CourseSection.CourseId, ct);
        await dbContext.SaveChangesAsync(ct);
        return attachment.Id;
    }
}

/// <summary>
/// Lecture attachments redirect students from a signed download link, so a malicious instructor could otherwise turn it into
/// a phishing redirect. Checked when the link is saved and again at download time.
/// </summary>
public static class AttachmentHostPolicy
{
    public static string? HostOf(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : null;

    public static bool IsAllowed(string? url, IEnumerable<string> allowedHosts, string? ownHost)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return false;

        var host = uri.Host;
        bool Matches(string allowed) =>
            !string.IsNullOrWhiteSpace(allowed) &&
            (host.Equals(allowed, StringComparison.OrdinalIgnoreCase) ||
             host.EndsWith("." + allowed, StringComparison.OrdinalIgnoreCase));

        return (ownHost is not null && Matches(ownHost)) || allowedHosts.Any(Matches);
    }
}
