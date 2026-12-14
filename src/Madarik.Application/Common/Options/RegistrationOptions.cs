using System.ComponentModel.DataAnnotations;

namespace Madarik.Application.Common.Options;

public sealed class RegistrationOptions
{
    public const string SectionName = "Registration";

    /// <summary>
    /// Site-wide cap on new accounts that have not confirmed their email, counted over the last hour. Each one queues a
    /// High-priority activation mail; the cap keeps a sign-up flood from filling the outbox. Sign-up is refused for
    /// everyone (new and existing emails alike, so the answer reveals nothing) until older accounts confirm or age out.
    /// </summary>
    [Range(1, 100_000)]
    public int MaxUnconfirmedAccountsPerHour { get; init; } = 50;

    /// <summary>
    /// Sign-up attempts (new and taken emails alike) per IPv4 address or IPv6 /64 network in the last hour, checked before
    /// the site-wide cap, so one network cannot use up the whole hourly budget on its own and pause sign-up for everyone.
    /// 20 by default: a school lab or campus behind one NAT address may sign up a whole class at once, which matters more
    /// for an academy than a tighter flood limit.
    /// </summary>
    [Range(1, 10_000)]
    public int MaxSignupsPerIpPerHour { get; init; } = 20;
}
