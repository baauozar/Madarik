using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Madarik.Infrastructure.Realtime;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The whole site and a real WebSocket on the notifications hub (the SignalR JSON protocol spoken by hand). Before the
/// fix an admin whose role was removed stayed in the admins group until the browser reacted to SessionEnded, up to
/// 8 hours for a client that ignored it.
/// </summary>
public sealed class DemotedAdminHubTests(HubNegotiateAccessTests.Site site) : IClassFixture<HubNegotiateAccessTests.Site>
{
    private const char RecordSeparator = '\u001e';

    /// <summary>
    /// Reads every frame in the background (cancelling a WebSocket read would abort the socket); null marks the close.
    /// </summary>
    private static ChannelReader<string?> ReadFrames(WebSocket socket)
    {
        var frames = Channel.CreateUnbounded<string?>();
        _ = Task.Run(async () =>
        {
            var buffer = new byte[8192];
            var text = new StringBuilder();
            try
            {
                while (true)
                {
                    var result = await socket.ReceiveAsync(buffer, CancellationToken.None);
                    if (result.MessageType == WebSocketMessageType.Close)
                        break;
                    text.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                    if (!result.EndOfMessage)
                        continue;
                    // One frame may carry several protocol messages.
                    foreach (var message in text.ToString().Split(RecordSeparator, StringSplitOptions.RemoveEmptyEntries))
                        await frames.Writer.WriteAsync(message);
                    text.Clear();
                }
            }
            catch (Exception ex) when (ex is WebSocketException or IOException or InvalidOperationException or ObjectDisposedException)
            {
                // closed by the server
            }
            frames.Writer.TryWrite(null);
            frames.Writer.TryComplete();
        });
        return frames.Reader;
    }

    /// <summary>True when a message containing <paramref name="needle"/> arrives in time; false on timeout or close.</summary>
    private static async Task<bool> ReceivesAsync(ChannelReader<string?> frames, string needle, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            while (true)
            {
                var message = await frames.ReadAsync(cts.Token);
                if (message is null)
                    return false;
                if (message.Contains(needle, StringComparison.Ordinal))
                    return true;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException)
        {
            return false;
        }
    }

    [Fact]
    public async Task ADemotedAdmin_NoLongerReceivesAdminBroadcasts()
    {
        var adminId = await site.CreateUserAsync(twoFactor: true);
        var client = site.Server.CreateWebSocketClient();
        client.ConfigureRequest = request =>
        {
            request.Headers["X-Test-User"] = adminId;
            request.Headers["X-Test-Role"] = AppRoles.Admin;
            request.Headers["X-Test-Mfa"] = "1";
        };
        using var socket = await client.ConnectAsync(new Uri("wss://localhost/hubs/notifications"), CancellationToken.None);
        var frames = ReadFrames(socket);
        await socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}" + RecordSeparator), WebSocketMessageType.Text, true, CancellationToken.None);
        Assert.True(await ReceivesAsync(frames, "{}", TimeSpan.FromSeconds(10)), "no handshake answer");

        var hub = site.Services.GetRequiredService<IHubContext<MadarikNotificationHub>>();
        var joined = false;
        for (var i = 0; i < 20 && !joined; i++)   // OnConnectedAsync adds the admin to the group right after the handshake
        {
            await hub.Clients.Group(SignalRNotificationService.AdminsGroup).SendAsync("Probe", "before");
            joined = await ReceivesAsync(frames, "before", TimeSpan.FromMilliseconds(500));
        }
        Assert.True(joined, "the admin never joined the admins group");

        // The role is removed: RemoveUserRoleCommandHandler sets this cutoff (the test principal has no start time, so it ends).
        site.Services.GetRequiredService<IActiveUserSessionTracker>()
            .EndSessionsStartedBefore(adminId, TimeProvider.System.GetUtcNow(), SessionEndReason.RolesChanged);
        await hub.Clients.Group(SignalRNotificationService.AdminsGroup).SendAsync("Probe", "after");

        Assert.False(await ReceivesAsync(frames, "after", TimeSpan.FromSeconds(3)));
        // The server closed the connection (the reader completes when the socket closes).
        while (await frames.WaitToReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))
            Assert.True(frames.TryRead(out var rest) && (rest is null || !rest.Contains("after", StringComparison.Ordinal)));
    }
}
