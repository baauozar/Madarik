using Madarik.Application.Common.Options;
using Microsoft.Extensions.Options;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>Registration options for handler tests: the default cap (50 unconfirmed accounts per hour) or a chosen one.</summary>
public static class Signups
{
    public static IOptions<RegistrationOptions> Open { get; } = Options.Create(new RegistrationOptions());

    public static IOptions<RegistrationOptions> CappedAt(int perHour)
        => Options.Create(new RegistrationOptions { MaxUnconfirmedAccountsPerHour = perHour });

    public static IOptions<RegistrationOptions> NetworkCappedAt(int perHour)
        => Options.Create(new RegistrationOptions { MaxSignupsPerIpPerHour = perHour });
}
