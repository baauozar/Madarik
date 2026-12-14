using Microsoft.Extensions.Time.Testing;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// The test clock: a fixed instant instead of the machine clock, so no test result depends on when it runs.
/// Seeded data is built from <see cref="NowUtc"/> and handlers take <see cref="New"/>, so they agree on "now".
/// </summary>
public static class TestClock
{
    public static readonly DateTimeOffset Start = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);

    public static DateTime NowUtc => Start.UtcDateTime;

    public static FakeTimeProvider New() => new(Start);
}
