using System.Collections.Concurrent;
using Madarik.Application.Common.Interfaces;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// Stands in for Cloudflare: a missing token is refused, any other token gets <see cref="Answer"/>. Records each call
/// (token and expected action), so a test can tell that no call was made.
/// </summary>
public sealed class FakeHumanCheckVerifier : IHumanCheckVerifier
{
    private readonly ConcurrentQueue<(string? Token, string Action)> _calls = new();

    public HumanCheckOutcome Answer { get; set; } = HumanCheckOutcome.Passed;

    public IReadOnlyList<(string? Token, string Action)> Calls => [.. _calls];

    public Task<HumanCheckOutcome> VerifyAsync(string? token, string expectedAction, CancellationToken ct = default)
    {
        _calls.Enqueue((token, expectedAction));
        return Task.FromResult(string.IsNullOrEmpty(token) ? HumanCheckOutcome.Refused : Answer);
    }
}
