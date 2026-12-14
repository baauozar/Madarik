using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.HumanCheck;
using Madarik.IntegrationTests.TestDoubles;
using Madarik.WebUI.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// The outage policy. A missing token and a refusal are refused in
/// both modes; only an outage follows Security:Turnstile:OnOutage, and an allowed outage writes one activity row per
/// 5 minutes, so an outage cannot flood the activity log.
/// </summary>
public sealed class HumanCheckOutagePolicyTests
{
    [Theory]
    [InlineData(HumanCheckOutagePolicy.Allow)]
    [InlineData(HumanCheckOutagePolicy.Refuse)]
    public async Task AMissingToken_IsRefused_InBothModes(HumanCheckOutagePolicy mode)
    {
        var (gate, verifier, _, _) = Arrange(mode, HumanCheckOutcome.Unavailable);

        Assert.Equal(HumanCheckOutcome.Refused, await gate.CheckAsync(Post(token: null), HumanCheckActions.Register, CancellationToken.None));
        Assert.Null(Assert.Single(verifier.Calls).Token);
    }

    [Theory]
    [InlineData(HumanCheckOutagePolicy.Allow)]
    [InlineData(HumanCheckOutagePolicy.Refuse)]
    public async Task ARefusedToken_IsRefused_InBothModes(HumanCheckOutagePolicy mode)
    {
        var (gate, _, audit, _) = Arrange(mode, HumanCheckOutcome.Refused);

        Assert.Equal(HumanCheckOutcome.Refused, await gate.CheckAsync(Post("a-token"), HumanCheckActions.Contact, CancellationToken.None));
        Assert.Empty(audit.Rows);
    }

    [Fact]
    public async Task TwoTokensInOnePost_ReadAsNoToken()
    {
        var (gate, verifier, _, _) = Arrange(HumanCheckOutagePolicy.Allow, HumanCheckOutcome.Passed);
        var http = new DefaultHttpContext();
        http.Request.ContentType = "application/x-www-form-urlencoded";
        http.Request.Form = new FormCollection(new Dictionary<string, StringValues> { [HumanCheckGate.TokenField] = new(["one", "two"]) });

        Assert.Equal(HumanCheckOutcome.Refused, await gate.CheckAsync(http, HumanCheckActions.Register, CancellationToken.None));
        Assert.Null(Assert.Single(verifier.Calls).Token);
    }

    [Fact]
    public async Task AnOutage_UnderAllow_LetsThePostThrough_WithOneActivityRowPerFiveMinutes()
    {
        var (gate, _, audit, clock) = Arrange(HumanCheckOutagePolicy.Allow, HumanCheckOutcome.Unavailable);

        for (var i = 0; i < 3; i++)
            Assert.Equal(HumanCheckOutcome.Passed, await gate.CheckAsync(Post("token-" + i), HumanCheckActions.Register, CancellationToken.None));
        Assert.Equal([HumanCheckGate.OutageActivity], audit.Actions);

        clock.Advance(HumanCheckGate.OutageActivityEvery + TimeSpan.FromSeconds(1));
        Assert.Equal(HumanCheckOutcome.Passed, await gate.CheckAsync(Post("token-late"), HumanCheckActions.Register, CancellationToken.None));
        Assert.Equal([HumanCheckGate.OutageActivity, HumanCheckGate.OutageActivity], audit.Actions);
    }

    /// <summary>
    /// Cloudflare and the throttle store down together: the once-per-5-minutes seat cannot be taken, so no row is written
    /// (a fail-open seat would have written one row per post and flooded the activity log). The posts still go through.
    /// </summary>
    [Fact]
    public async Task OutageActivity_WritesNoRowWhileThrottleStoreIsDown()
    {
        var clock = TestClock.New();
        var audit = new RecordingAudit();
        var throttle = new DistributedRequestThrottle(new UnreachableCache(), clock, NullLogger<DistributedRequestThrottle>.Instance);
        var gate = TestHumanCheck.Gate(new FakeHumanCheckVerifier { Answer = HumanCheckOutcome.Unavailable }, throttle, activity: audit);

        for (var i = 0; i < 3; i++)
            Assert.Equal(HumanCheckOutcome.Passed, await gate.CheckAsync(Post("token-" + i), HumanCheckActions.Register, CancellationToken.None));

        Assert.Empty(audit.Rows);
    }

    [Fact]
    public async Task AnOutage_UnderRefuse_IsRefusedAsUnavailable_AndWritesNoRow()
    {
        var (gate, _, audit, _) = Arrange(HumanCheckOutagePolicy.Refuse, HumanCheckOutcome.Unavailable);

        Assert.Equal(HumanCheckOutcome.Unavailable, await gate.CheckAsync(Post("a-token"), HumanCheckActions.AccountRecovery, CancellationToken.None));
        Assert.Empty(audit.Rows);
    }

    [Fact]
    public async Task AWrongActionAnswer_IsRefused_EvenUnderAllow()
    {
        // The verifier refuses a token solved for another form; the gate passes the form's own action to it.
        var (gate, verifier, _, _) = Arrange(HumanCheckOutagePolicy.Allow, HumanCheckOutcome.Refused);

        Assert.Equal(HumanCheckOutcome.Refused, await gate.CheckAsync(Post("contact-token"), HumanCheckActions.Register, CancellationToken.None));
        Assert.Equal(HumanCheckActions.Register, Assert.Single(verifier.Calls).Action);
    }

    [Fact]
    public async Task WhenTheCheckIsOff_EveryPostPasses_WithoutACall()
    {
        var clock = TestClock.New();
        var verifier = new FakeHumanCheckVerifier { Answer = HumanCheckOutcome.Refused };
        var gate = TestHumanCheck.Gate(verifier, TestHumanCheck.Throttle(clock), on: false);

        Assert.Equal(HumanCheckOutcome.Passed, await gate.CheckAsync(Post(token: null), HumanCheckActions.Register, CancellationToken.None));
        Assert.Empty(verifier.Calls);
    }

    private static (HumanCheckGate Gate, FakeHumanCheckVerifier Verifier, RecordingAudit Audit, Microsoft.Extensions.Time.Testing.FakeTimeProvider Clock) Arrange(
        HumanCheckOutagePolicy mode, HumanCheckOutcome answer)
    {
        var clock = TestClock.New();
        var verifier = new FakeHumanCheckVerifier { Answer = answer };
        var audit = new RecordingAudit();
        return (TestHumanCheck.Gate(verifier, TestHumanCheck.Throttle(clock), onOutage: mode, activity: audit), verifier, audit, clock);
    }

    private static DefaultHttpContext Post(string? token)
    {
        var http = new DefaultHttpContext();
        http.Request.Method = "POST";
        http.Request.ContentType = "application/x-www-form-urlencoded";
        http.Request.Form = new FormCollection(token is null
            ? []
            : new Dictionary<string, StringValues> { [HumanCheckGate.TokenField] = token });
        return http;
    }
}
