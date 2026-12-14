// Every command/query produces a Span with its name and result, and a business rule failure is "rejected", not a system error.
using System.Diagnostics;
using Madarik.Application.Common.Behaviors;
using Madarik.Application.Common.Diagnostics;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Madarik.IntegrationTests.Web;

public sealed class TelemetryTests
{
    public sealed record ProbeCommand(int Value) : IRequest<int>;

    private static (List<Activity> Activities, ActivityListener Listener) Listen()
    {
        var activities = new List<Activity>();
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MadarikDiagnostics.Name,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            // The listener is process-wide: other test classes run their own commands in parallel, so keep only the probe's spans.
            ActivityStopped = a =>
            {
                if (a.DisplayName.EndsWith(nameof(ProbeCommand), StringComparison.Ordinal))
                    lock (activities)
                        activities.Add(a);
            }
        };
        ActivitySource.AddActivityListener(listener);
        return (activities, listener);
    }

    [Fact]
    public async Task Pipeline_EmitsSpan_WithRequestNameAndSuccessOutcome()
    {
        var (activities, listener) = Listen();
        using (listener)
        {
            var behavior = new TelemetryPipelineBehavior<ProbeCommand, int>(NullLogger<TelemetryPipelineBehavior<ProbeCommand, int>>.Instance);
            var result = await behavior.Handle(new ProbeCommand(41), default, (m, _) => new ValueTask<int>(m.Value + 1));

            Assert.Equal(42, result);
            var span = Assert.Single(activities);
            Assert.Equal("command ProbeCommand", span.DisplayName);
            Assert.Equal("success", span.GetTagItem("madarik.request.outcome") as string);
            Assert.Equal(ActivityStatusCode.Unset, span.Status);
        }
    }

    [Fact]
    public async Task Pipeline_BusinessRule_IsRejectedNotError()
    {
        var (activities, listener) = Listen();
        using (listener)
        {
            var behavior = new TelemetryPipelineBehavior<ProbeCommand, int>(NullLogger<TelemetryPipelineBehavior<ProbeCommand, int>>.Instance);
            await Assert.ThrowsAsync<BusinessRuleException>(async () =>
                await behavior.Handle(new ProbeCommand(1), default, (_, _) => throw new BusinessRuleException("no", "لا")));

            var span = Assert.Single(activities);
            Assert.Equal("rejected", span.GetTagItem("madarik.request.outcome") as string);
            Assert.Equal(ActivityStatusCode.Unset, span.Status);
        }
    }

    [Fact]
    public async Task Pipeline_UnexpectedException_MarksSpanAsError()
    {
        var (activities, listener) = Listen();
        using (listener)
        {
            var behavior = new TelemetryPipelineBehavior<ProbeCommand, int>(NullLogger<TelemetryPipelineBehavior<ProbeCommand, int>>.Instance);
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await behavior.Handle(new ProbeCommand(1), default, (_, _) => throw new InvalidOperationException("boom")));

            var span = Assert.Single(activities);
            Assert.Equal("error", span.GetTagItem("madarik.request.outcome") as string);
            Assert.Equal(ActivityStatusCode.Error, span.Status);
        }
    }
}
