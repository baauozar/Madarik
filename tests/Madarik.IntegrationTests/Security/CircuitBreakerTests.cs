using Madarik.Infrastructure.Resilience;
using Xunit;

namespace Madarik.IntegrationTests.Security;

public sealed class CircuitBreakerTests
{
    [Fact]
    public async Task Cancellations_DoNotOpenTheCircuit()
    {
        var breaker = new ExternalServiceCircuitBreaker(failureThreshold: 2, breakDurationSeconds: 60);
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<OperationCanceledException>(() => breaker.ExecuteAsync(_ => throw new OperationCanceledException()));

        Assert.False(breaker.IsCircuitOpen);
    }

    [Fact]
    public async Task RealFailures_OpenIt_AndCallsAreRefusedWithCircuitOpenException()
    {
        var breaker = new ExternalServiceCircuitBreaker(failureThreshold: 2, breakDurationSeconds: 60);
        for (var i = 0; i < 2; i++)
            await Assert.ThrowsAsync<IOException>(() => breaker.ExecuteAsync(_ => throw new IOException("smtp down")));

        Assert.True(breaker.IsCircuitOpen);
        var called = false;
        await Assert.ThrowsAsync<CircuitOpenException>(() => breaker.ExecuteAsync(_ => { called = true; return Task.CompletedTask; }));
        Assert.False(called);
    }
}
