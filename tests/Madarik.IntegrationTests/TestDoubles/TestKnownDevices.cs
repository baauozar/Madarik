using Madarik.WebUI.Helpers;
using Microsoft.AspNetCore.DataProtection;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>The real known-device cookie with a key ring of its own, for controllers built by hand in a test.</summary>
public static class TestKnownDevices
{
    public static KnownDeviceCookie New(TimeProvider? clock = null)
        => new(liveDeployment: false, new EphemeralDataProtectionProvider(), clock ?? TimeProvider.System);
}
