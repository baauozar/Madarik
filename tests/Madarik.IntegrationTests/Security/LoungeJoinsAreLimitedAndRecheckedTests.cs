using System.Reflection;
using System.Security.Claims;
using Madarik.Application.Common.Interfaces;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.Hubs;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Madarik.IntegrationTests.Security;

/// <summary>
/// F6: a hub call never meets the HTTP rate limiter, and each join ran several queries, so one WebSocket could make the
/// database work without limit. F24: access was checked once and the connection added to the group later, so a refund
/// between the two left a refunded student in the lounge.
/// </summary>
public sealed class LoungeJoinsAreLimitedAndRecheckedTests
{
    private const string UserId = "student-1";

    private static (CourseChatHub Hub, Groups Groups, InMemoryCourseChatConnections Connections, Access Access) Hub(params bool[] accessAnswers)
    {
        var access = Access.Create(accessAnswers);
        var connections = new InMemoryCourseChatConnections();
        var groups = new Groups();
        var throttle = new DistributedRequestThrottle(
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), TestClock.New(),
            NullLogger<DistributedRequestThrottle>.Instance);
        var hub = new CourseChatHub((IClassroomAccess)(object)access, throttle, connections, RecordingProxy<Mediator.ISender>.Create())
        {
            Context = new Caller(),
            Groups = groups
        };
        return (hub, groups, connections, access);
    }

    [Fact]
    public async Task Joins_AreLimitedPerUser_AndTheNextIsToldToSlowDown()
    {
        var (hub, _, _, access) = Hub(false);   // never enrolled: each join still costs its access query
        var courseId = Guid.NewGuid().ToString();

        for (var i = 0; i < CourseChatHub.MembershipSeats; i++)
            Assert.Equal(CourseChatHubErrors.NotEnrolled, (await Assert.ThrowsAsync<HubException>(() => hub.JoinCourseGroup(courseId))).Message);
        var queriesBefore = access.Calls;

        Assert.Equal(CourseChatHubErrors.SlowDown, (await Assert.ThrowsAsync<HubException>(() => hub.JoinCourseGroup(courseId))).Message);
        Assert.Equal(queriesBefore, access.Calls);   // refused before any query
    }

    [Fact]
    public async Task ARefundBetweenTheCheckAndTheGroupAdd_LeavesNoMemberBehind()
    {
        var (hub, groups, connections, _) = Hub(true, false);   // enrolled at the check, refunded by the time the group add is done
        var courseId = Guid.NewGuid();

        var refused = await Assert.ThrowsAsync<HubException>(() => hub.JoinCourseGroup(courseId.ToString()));

        Assert.Equal(CourseChatHubErrors.NotEnrolled, refused.Message);
        Assert.Empty(groups.Members);
        Assert.Empty(await connections.ConnectionsOfAsync(UserId, courseId));
    }

    /// <summary>Answers CanAccessClassroomAsync from a list (the last answer repeats) and counts the calls.</summary>
    public class Access : DispatchProxy
    {
        private bool[] _answers = [];
        public int Calls { get; private set; }

        public static Access Create(bool[] answers)
        {
            var proxy = (Access)(object)Create<IClassroomAccess, Access>();
            proxy._answers = answers;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name != nameof(IClassroomAccess.CanAccessClassroomAsync))
                throw new NotSupportedException(targetMethod.Name);
            var answer = _answers[Math.Min(Calls, _answers.Length - 1)];
            Calls++;
            return Task.FromResult(answer);
        }
    }

    public sealed class Groups : IGroupManager
    {
        public HashSet<(string Connection, string Group)> Members { get; } = [];

        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            Members.Add((connectionId, groupName));
            return Task.CompletedTask;
        }

        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            Members.Remove((connectionId, groupName));
            return Task.CompletedTask;
        }
    }

    private sealed class Caller : HubCallerContext
    {
        public override string ConnectionId => "connection-1";
        public override string? UserIdentifier => UserId;
        public override ClaimsPrincipal? User { get; } = new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, UserId)], "Test"));
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() { }
    }
}
