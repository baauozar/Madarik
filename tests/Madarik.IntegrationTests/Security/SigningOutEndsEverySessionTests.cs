using Madarik.Application.Common.Interfaces;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Controllers;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// F8/F12: signing out rotated only the security stamp. A copied cookie stayed valid until the next stamp check, and an
/// open hub WebSocket was never checked again. Sign-out now ends every session of the account and their connections.
/// </summary>
public sealed class SigningOutEndsEverySessionTests
{
    [Fact]
    public async Task SigningOut_EndsEverySession_AndTheirLiveConnections()
    {
        var clock = TestClock.New();
        var host = await IdentityTestHost.CreateAsync("Right-Pass-2026!", clock: clock);
        var stampBefore = host.User.SecurityStamp;
        var controller = host.Attach(new AccountController(RecordingProxy<IActivityLogger>.Create(), host.Users, host.SignIn,
            SignInAttemptsFor.New(clock), host.SessionEnder, TestKnownDevices.New(clock), TestEmailKeys.Instance, TestHumanCheck.SignInOff()));

        Assert.IsType<RedirectToActionResult>(await controller.Logout(CancellationToken.None));

        var cutoff = Assert.Single(host.Cutoffs.Ended);
        Assert.Equal((host.User.Id, SessionEndReason.SignedOutEverywhere), (cutoff.UserId, cutoff.Reason));
        Assert.Equal(clock.GetUtcNow(), cutoff.CutoffUtc);
        Assert.Equal([host.User.Id], host.LiveSessions.Ended);
        Assert.NotEqual(stampBefore, (await host.StoredAsync()).SecurityStamp);
    }
}
