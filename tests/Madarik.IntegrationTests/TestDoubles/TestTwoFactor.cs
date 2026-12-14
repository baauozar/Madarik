using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Identity;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>A <see cref="TwoFactorService"/> on an <see cref="IdentityTestHost"/>, for tests that do not look at its sessions.</summary>
public static class TestTwoFactor
{
    public static TwoFactorService Service(IdentityTestHost host)
        => new(
            host.Users,
            host.SignIn,
            RecordingProxy<IActivityLogger>.Create(),
            TestSessions.Tracker(TimeProvider.System),
            new NoLiveSessions(),
            new TwoFactorStatusCache(TimeProvider.System),
            TimeProvider.System,
            SignInAttemptsFor.New(TimeProvider.System));
}
