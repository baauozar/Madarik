using System.Globalization;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.Classroom.Commands;
using Madarik.Application.Features.Classroom.Queries;
using Madarik.Domain.Constants;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Madarik.Infrastructure.Hubs;

/// <summary>
/// Live course lounge. Access = IClassroomAccess.CanAccessClassroomAsync (enrolled student, the course's instructor, or
/// an admin). Messages go through SendCourseChatMessageCommand, so the Mediator pipeline sanitizes and validates them.
/// Locked or deleted accounts are refused by RevokedUserHubFilter before any method here runs. The user is the hub's own
/// Context.UserIdentifier: an HTTP-context accessor can be empty during a long-polling invocation (the student was then
/// told they had no access).
/// </summary>
[Authorize]
public sealed class CourseChatHub(
    IClassroomAccess classroomAccess,
    IRequestThrottle throttle,
    ICourseChatConnections connections,
    ISender sender) : Hub
{
    private static readonly TimeSpan MessageInterval = TimeSpan.FromSeconds(2);

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await connections.RemoveConnectionAsync(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    // The connection's own principal (set at negotiate), never the HTTP-context accessor.
    private bool CallerIsAdmin => Context.User?.IsInRole(AppRoles.Admin) == true;

    public async Task JoinCourseGroup(string courseIdStr)
    {
        var userId = Context.UserIdentifier ?? string.Empty;
        if (!Guid.TryParse(courseIdStr, out var courseId))
            return;

        // Hub calls never reach the HTTP rate limiter (one WebSocket is one request), and each join costs several
        // queries: a few joins per user per window (a page opens one lounge; a reconnect joins it again).
        await TakeMembershipSeatAsync(userId);

        if (!await classroomAccess.CanAccessClassroomAsync(userId, CallerIsAdmin, courseId, Context.ConnectionAborted))
            throw new HubException(CourseChatHubErrors.NotEnrolled);

        // Track before the group: a refund that arrives between the two steps finds the connection registered and removes it, instead of leaving a group member nobody knows about.
        await connections.AddAsync(Context.ConnectionId, courseId, userId);
        await Groups.AddToGroupAsync(Context.ConnectionId, CourseChatGroups.GroupName(courseId), Context.ConnectionAborted);

        // A refund's clean-up that ran between the access check and the group add found nothing to remove, so access is
        // checked once more now that the connection is in the group.
        if (!await classroomAccess.CanAccessClassroomAsync(userId, CallerIsAdmin, courseId, CancellationToken.None))
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, CourseChatGroups.GroupName(courseId), CancellationToken.None);
            await connections.RemoveAsync(Context.ConnectionId, courseId, userId);
            throw new HubException(CourseChatHubErrors.NotEnrolled);
        }

        var recentMessages = await sender.Send(new GetCourseChatHistoryQuery(userId, courseId, CallerIsAdmin), Context.ConnectionAborted);
        await Clients.Caller.SendAsync("LoadCourseChatHistory", recentMessages, Context.ConnectionAborted);
    }

    public async Task LeaveCourseGroup(string courseIdStr)
    {
        if (!Guid.TryParse(courseIdStr, out var courseId))
            return;

        await TakeMembershipSeatAsync(Context.UserIdentifier ?? string.Empty);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, CourseChatGroups.GroupName(courseId), Context.ConnectionAborted);
        await connections.RemoveAsync(Context.ConnectionId, courseId, Context.UserIdentifier ?? string.Empty);
    }

    /// <summary>
    /// One of <see cref="MembershipSeats"/> seats per user in each <see cref="MembershipWindow"/>, shared by joins and
    /// leaves on every connection of that user. Refused with <see cref="CourseChatHubErrors.SlowDown"/>.
    /// </summary>
    private async Task TakeMembershipSeatAsync(string userId)
    {
        for (var seat = 0; seat < MembershipSeats; seat++)
        {
            if ((await throttle.TryAcquireAsync($"chat-membership:{userId}:{seat}", MembershipWindow, Context.ConnectionAborted)).Acquired)
                return;
        }
        throw new HubException(CourseChatHubErrors.SlowDown);
    }

    internal const int MembershipSeats = 10;
    internal static readonly TimeSpan MembershipWindow = TimeSpan.FromSeconds(30);

    public async Task SendMessageToCourse(string courseIdStr, string messageText)
    {
        var userId = Context.UserIdentifier ?? string.Empty;
        if (!Guid.TryParse(courseIdStr, out var courseId) || string.IsNullOrWhiteSpace(messageText))
            return;

        // One message every two seconds per user (distributed IRequestThrottle).
        var gate = await throttle.TryAcquireAsync($"chat:{userId}", MessageInterval, Context.ConnectionAborted);
        if (!gate.Acquired)
            throw new HubException(CourseChatHubErrors.SlowDown);

        CourseChatMessageDto message;
        try
        {
            var preferArabic = CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;
            message = await sender.Send(new SendCourseChatMessageCommand(courseId, userId, messageText, preferArabic, CallerIsAdmin), Context.ConnectionAborted);
        }
        catch (NotFoundException)
        {
            throw new HubException(CourseChatHubErrors.NotEnrolled);
        }
        catch (ValidationException)
        {
            throw new HubException(CourseChatHubErrors.MessageLength);
        }

        // The same payload for everyone, except isMine: the sender's connection gets true, the others false, so the page can offer
        // "Report" on other people's messages at once without the hub ever sending a user id. (The sender's other tabs get false;
        // reporting your own message is refused by the command.)
        object Payload(bool isMine) => new
        {
            id = message.Id,
            senderName = message.SenderName,
            messageText = message.MessageText,
            isInstructor = message.IsInstructor,
            isMine,
            sentAt = message.SentAtUtc.ToString("HH:mm"),
            sentAtUtc = message.SentAtUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
        };
        await Clients.GroupExcept(CourseChatGroups.GroupName(courseId), Context.ConnectionId).SendAsync("ReceiveCourseMessage", Payload(false), Context.ConnectionAborted);
        await Clients.Caller.SendAsync("ReceiveCourseMessage", Payload(true), Context.ConnectionAborted);
    }
}

/// <summary>
/// Stable codes in place of English sentences: the page (Scripts/hub-errors.js) shows its own localized text and
/// knows that <see cref="NotEnrolled"/> is permanent (it used to retry forever).
/// </summary>
public static class CourseChatHubErrors
{
    public const string NotEnrolled = "not-enrolled";
    public const string SlowDown = "slow-down";
    public const string MessageLength = "message-length";
}
