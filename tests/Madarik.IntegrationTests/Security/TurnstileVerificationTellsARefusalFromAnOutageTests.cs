using System.Net;
using System.Text;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Infrastructure.HumanCheck;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// TurnstileVerifier against a stubbed siteverify (no network): only a timeout, a connection failure, an HTTP 5xx or
/// Cloudflare's internal-error count as an outage; a wrong, reused or foreign token, a wrong secret and an unreadable
/// answer are refusals, so the fail-open outage policy can never let them through.
/// </summary>
public sealed class TurnstileVerificationTellsARefusalFromAnOutageTests : IDisposable
{
    private readonly List<HttpClient> clients = [];

    public void Dispose()
    {
        foreach (var client in clients)
            client.Dispose();
    }

    private const string RealLookingSecret = "0x4AAAAAAA-not-a-real-secret-key";
    private const string Token = "token-solved-by-a-browser";

    [Fact]
    public async Task ASolvedTokenForThisFormAndThisSite_Passes()
    {
        var (verifier, stub, health) = Arrange(Json(true, host: "madarik.example", action: "register"));

        Assert.Equal(HumanCheckOutcome.Passed, await verifier.VerifyAsync(Token, "register"));
        Assert.Equal(HumanCheckHealthState.Reachable, health.Current.State);
        Assert.Single(stub.Requests);
    }

    [Fact]
    public async Task TheCall_PostsTheSecretTheTokenAndAnIdempotencyKey_AndNotTheVisitorsAddress()
    {
        var (verifier, stub, _) = Arrange(Json(true, host: "madarik.example", action: "register"));

        await verifier.VerifyAsync(Token, "register");

        var request = Assert.Single(stub.Requests);
        Assert.Equal(TurnstileVerifier.SiteVerifyUrl, request.Uri);
        var fields = request.Body.Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
        Assert.Equal(RealLookingSecret, fields["secret"]);
        Assert.Equal(Token, fields["response"]);
        Assert.True(Guid.TryParse(fields["idempotency_key"], out _));
        Assert.False(fields.ContainsKey("remoteip"));
    }

    [Theory]
    [InlineData("timeout-or-duplicate")]
    [InlineData("invalid-input-response")]
    [InlineData("bad-request")]
    public async Task SuccessFalse_IsRefused(string errorCode)
    {
        var (verifier, _, health) = Arrange(Json(false, errors: errorCode));

        Assert.Equal(HumanCheckOutcome.Refused, await verifier.VerifyAsync(Token, "register"));
        Assert.Equal(HumanCheckHealthState.Reachable, health.Current.State);
    }

    [Fact]
    public async Task ATokenSolvedOnAnotherHost_IsRefused()
    {
        var (verifier, _, _) = Arrange(Json(true, host: "evil.example", action: "register"));

        Assert.Equal(HumanCheckOutcome.Refused, await verifier.VerifyAsync(Token, "register"));
    }

    [Fact]
    public async Task ATokenSolvedOnAnotherForm_IsRefused()
    {
        var (verifier, _, _) = Arrange(Json(true, host: "madarik.example", action: "contact"));

        Assert.Equal(HumanCheckOutcome.Refused, await verifier.VerifyAsync(Token, "register"));
    }

    [Fact]
    public async Task CloudflaresTestKeys_SkipTheHostAndActionChecks()
    {
        var (verifier, _, _) = Arrange(Json(true, host: "example.com", action: ""), secret: TestHumanCheck.TestSecretKey);

        Assert.Equal(HumanCheckOutcome.Passed, await verifier.VerifyAsync(Token, "register"));
    }

    [Fact]
    public async Task ATokenPostedASecondTime_IsRefusedWithoutACall()
    {
        var (verifier, stub, _) = Arrange(Json(true, host: "madarik.example", action: "register"));

        Assert.Equal(HumanCheckOutcome.Passed, await verifier.VerifyAsync(Token, "register"));
        Assert.Equal(HumanCheckOutcome.Refused, await verifier.VerifyAsync(Token, "register"));
        Assert.Single(stub.Requests);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task NoToken_IsRefusedWithoutACall(string? token)
    {
        var (verifier, stub, _) = Arrange(Json(true, host: "madarik.example", action: "register"));

        Assert.Equal(HumanCheckOutcome.Refused, await verifier.VerifyAsync(token, "register"));
        Assert.Empty(stub.Requests);
    }

    [Fact]
    public async Task ATokenLongerThan2048Characters_IsRefusedWithoutACall()
    {
        var (verifier, stub, _) = Arrange(Json(true, host: "madarik.example", action: "register"));

        Assert.Equal(HumanCheckOutcome.Refused, await verifier.VerifyAsync(new string('t', TurnstileVerifier.MaxTokenLength + 1), "register"));
        Assert.Empty(stub.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task AServerError_IsAnOutage_AndTurnsTheHealthCheckDegraded(HttpStatusCode status)
    {
        var (verifier, _, health) = Arrange(_ => new HttpResponseMessage(status));

        Assert.Equal(HumanCheckOutcome.Unavailable, await verifier.VerifyAsync(Token, "register"));
        Assert.Equal(HealthStatus.Degraded, (await HealthOf(health)).Status);
    }

    [Fact]
    public async Task CloudflaresInternalError_IsAnOutage()
    {
        var (verifier, _, health) = Arrange(Json(false, errors: "internal-error"));

        Assert.Equal(HumanCheckOutcome.Unavailable, await verifier.VerifyAsync(Token, "register"));
        Assert.Equal(HumanCheckHealthState.Unreachable, health.Current.State);
    }

    [Fact]
    public async Task NoNetwork_IsAnOutage()
    {
        var (verifier, _, _) = Arrange(_ => throw new HttpRequestException("no route to host", null, HttpStatusCode.ServiceUnavailable));

        Assert.Equal(HumanCheckOutcome.Unavailable, await verifier.VerifyAsync(Token, "register"));
    }

    [Fact]
    public async Task ATimeout_IsAnOutage()
    {
        var stub = new StubHandler(_ => throw new InvalidOperationException("never answered"), hang: true);
        var (verifier, health) = Verifier(stub, RealLookingSecret, timeout: TimeSpan.FromMilliseconds(50));

        Assert.Equal(HumanCheckOutcome.Unavailable, await verifier.VerifyAsync(Token, "register"));
        Assert.Equal(HumanCheckHealthState.Unreachable, health.Current.State);
    }

    [Fact]
    public async Task AnOrdinaryAnswerAfterAnOutage_MakesTheHealthCheckHealthyAgain()
    {
        var calls = 0;
        var (verifier, _, health) = Arrange(_ => ++calls == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : Json(false, errors: "timeout-or-duplicate")(null!));

        await verifier.VerifyAsync(Token, "register");
        Assert.Equal(HealthStatus.Degraded, (await HealthOf(health)).Status);

        await verifier.VerifyAsync(Token + "-2", "register");
        Assert.Equal(HealthStatus.Healthy, (await HealthOf(health)).Status);
    }

    [Theory]
    [InlineData("invalid-input-secret")]
    [InlineData("missing-input-secret")]
    public async Task AWrongSecretKey_IsARefusal_NotAnOutage(string errorCode)
    {
        var (verifier, _, health) = Arrange(Json(false, errors: errorCode));

        Assert.Equal(HumanCheckOutcome.Refused, await verifier.VerifyAsync(Token, "register"));
        Assert.Equal(HumanCheckHealthState.SecretRefused, health.Current.State);
        Assert.Equal(HealthStatus.Degraded, (await HealthOf(health)).Status);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "{}")]
    [InlineData(HttpStatusCode.OK, "not json at all")]
    [InlineData(HttpStatusCode.OK, "null")]
    public async Task AnAnswerThatIsNeitherAPassNorAnOutage_IsRefused(HttpStatusCode status, string body)
    {
        var (verifier, _, _) = Arrange(_ => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

        Assert.Equal(HumanCheckOutcome.Refused, await verifier.VerifyAsync(Token, "register"));
    }

    [Fact]
    public async Task NeitherTheTokenNorTheSecret_IsEverLogged()
    {
        var logger = new RecordingLogger<TurnstileVerifier>();
        var answers = new Queue<Func<HttpRequestMessage, HttpResponseMessage>>(
        [
            Json(false, errors: "invalid-input-secret"),
            Json(true, host: "evil.example", action: "register"),
            _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
        ]);
        var stub = new StubHandler(r => answers.Dequeue()(r));
        var (verifier, _) = Verifier(stub, RealLookingSecret, logger: logger);

        for (var i = 0; i < 3; i++)
            await verifier.VerifyAsync(Token + i, "register");

        Assert.NotEmpty(logger.Entries);
        Assert.All(logger.Entries, e =>
        {
            Assert.DoesNotContain(Token, e.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(RealLookingSecret, e.Message, StringComparison.Ordinal);
        });
    }

    private static Task<HealthCheckResult> HealthOf(HumanCheckHealth health)
        => new HumanCheckHealthCheck(health, Options.Create(new TurnstileOptions { SiteKey = "site", SecretKey = RealLookingSecret }))
            .CheckHealthAsync(new HealthCheckContext());

    private static Func<HttpRequestMessage, HttpResponseMessage> Json(bool success, string? host = null, string? action = null, string? errors = null)
    {
        var body = $$"""{"success":{{(success ? "true" : "false")}},"error-codes":[{{(errors is null ? "" : $"\"{errors}\"")}}],"hostname":"{{host}}","action":"{{action}}"}""";
        return _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private (TurnstileVerifier Verifier, StubHandler Stub, HumanCheckHealth Health) Arrange(
        Func<HttpRequestMessage, HttpResponseMessage> answer, string secret = RealLookingSecret)
    {
        var stub = new StubHandler(answer);
        var (verifier, health) = Verifier(stub, secret);
        return (verifier, stub, health);
    }

    private (TurnstileVerifier Verifier, HumanCheckHealth Health) Verifier(
        StubHandler stub, string secret, TimeSpan? timeout = null, RecordingLogger<TurnstileVerifier>? logger = null)
    {
        var clock = TestClock.New();
        var health = new HumanCheckHealth();
        var http = new HttpClient(stub) { Timeout = timeout ?? TurnstileVerifier.Timeout };
        clients.Add(http);
        var verifier = new TurnstileVerifier(
            http,
            Options.Create(new TurnstileOptions { SiteKey = "site-key", SecretKey = secret, Enabled = true }),
            Options.Create(new AppOptions { PublicBaseUrl = "https://madarik.example" }),
            TestHumanCheck.Throttle(clock),
            TestRepeatKeys.Instance,
            health,
            clock,
            logger ?? new RecordingLogger<TurnstileVerifier>());
        return (verifier, health);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> answer, bool hang = false) : HttpMessageHandler
    {
        public List<(Uri? Uri, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            if (hang)
                await Task.Delay(Timeout.Infinite, cancellationToken);
            return answer(request);
        }
    }
}
