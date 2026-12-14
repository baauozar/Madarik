using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Entities;
using Mediator;

namespace Madarik.Application.Features.Classroom.Commands;

/// <summary>
/// A message in the course's live lounge. It used to be written from the Hub straight to IAppDbContext (no validation or cleaning),
/// and the "instructor" badge was given to any account with the Instructor role, even a student in someone else's course.
/// The sender is the hub's own user: <see cref="UserId"/> and <see cref="SenderIsAdmin"/> come from the connection's
/// principal, and the name from the directory by that id (the HTTP-context user can be empty during long polling, which
/// sent messages as "Guest" and refused a non-enrolled admin).
/// </summary>
public sealed record SendCourseChatMessageCommand(Guid CourseId, string UserId, string MessageText, bool PreferArabicName, bool SenderIsAdmin = false)
    : ICommand<CourseChatMessageDto>;

/// <param name="Id">The stored message id: the page merges history and live messages by it.</param>
public sealed record CourseChatMessageDto(Guid Id, string SenderName, string MessageText, bool IsInstructor, DateTime SentAtUtc);

public sealed class SendCourseChatMessageCommandValidator : AbstractValidator<SendCourseChatMessageCommand>
{
    public SendCourseChatMessageCommandValidator()
    {
        RuleFor(x => x.CourseId).NotEqual(Guid.Empty);
        RuleFor(x => x.UserId).NotEmpty().MaximumLength(450);
        RuleFor(x => x.MessageText).NotEmpty().MaximumLength(1000);
    }
}

public sealed class SendCourseChatMessageCommandHandler(
    IAppDbContext dbContext,
    IClassroomAccess classroomAccess,
    IUserDirectory userDirectory) : ICommandHandler<SendCourseChatMessageCommand, CourseChatMessageDto>
{
    public async ValueTask<CourseChatMessageDto> Handle(SendCourseChatMessageCommand request, CancellationToken ct)
    {
        if (!await classroomAccess.CanAccessClassroomAsync(request.UserId, request.SenderIsAdmin, request.CourseId, ct))
            throw new NotFoundException(nameof(Course), request.CourseId);

        // The badge goes to whoever manages this specific course (its owner or the admin), not to everyone with the Instructor role.
        var isInstructor = await classroomAccess.CanModerateCourseAsync(request.UserId, request.SenderIsAdmin, request.CourseId, ct);
        var (nameEn, nameAr) = await userDirectory.GetDisplayNamesAsync(request.UserId, ct);
        var senderName = (request.PreferArabicName ? nameAr : nameEn) is { Length: > 0 } preferred
            ? preferred
            : FirstNonBlank(nameEn, nameAr) ?? (request.PreferArabicName ? "طالب" : "Student");
        var text = request.MessageText.Trim();

        var message = new CourseChatRoomMessage(request.CourseId, request.UserId, senderName, text, isInstructor);
        await dbContext.CourseChatMessages.AddAsync(message, ct);
        await dbContext.SaveChangesAsync(ct);

        return new CourseChatMessageDto(message.Id, senderName, text, isInstructor, message.CreatedAtUtc);
    }

    private static string? FirstNonBlank(params string?[] names)
    {
        foreach (var name in names)
            if (!string.IsNullOrWhiteSpace(name))
                return name;
        return null;
    }
}
