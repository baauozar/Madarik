using Madarik.Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace Madarik.Infrastructure.Realtime;

/// <summary>
/// Notifications for every signed-in user (student, instructor, admin). The client calls no methods: only the server sends, and the recipient is determined
/// by the user id from the cookie (Clients.User), so a user cannot receive another user's notification. The admins group is joined after a role check.
/// </summary>
/// <remarks>A locked or deleted account is refused by <see cref="RevokedUserHubFilter"/> before reaching here.</remarks>
[Authorize]
public sealed class MadarikNotificationHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (Context.User?.IsInRole(AppRoles.Admin) == true)
            await Groups.AddToGroupAsync(Context.ConnectionId, SignalRNotificationService.AdminsGroup);

        await base.OnConnectedAsync();
    }
}
