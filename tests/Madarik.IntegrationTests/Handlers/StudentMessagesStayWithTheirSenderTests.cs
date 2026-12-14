using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Features.LeadsAndContact.Commands.CreateContactMessage;
using Madarik.Application.Features.Messages;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;
using static Madarik.IntegrationTests.Handlers.StudentMessageWorld;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// A signed-in student's message: the sender comes from the session, an
/// order must be their own and paid, foreign, refunded and missing orders get one identical answer, 5 per 24 hours,
/// one open message per order, and only the sender reads the thread and the replies.
/// </summary>
public sealed class StudentMessagesStayWithTheirSenderTests
{
    [Fact]
    public async Task AC19_1_AMessageAboutAnOwnPaidOrder_IsStoredNew_WithTheSenderFromTheSession()
    {
        await using var w = await CreateAsync();
        var orderId = await w.PaidOrderAsync(StudentA);

        var result = await w.SendAsync(StudentA, Message(orderId));

        Assert.Equal(CreateStudentMessageOutcome.Created, result.Outcome);
        var message = await w.MessageAsync(result.MessageId!.Value);
        Assert.Equal((StudentA, $"{StudentA}@madrasa.org", "Sara"), (message.SenderUserId, message.Email, message.FullName));
        Assert.Equal((orderId, ContactMessageStatus.New, ContactMessageTopic.Refund), (message.OrderId, message.Status, message.Topic));
        Assert.Equal(string.Empty, message.Phone);
    }

    [Fact]
    public async Task AC19_1_AForeignARefundedAndAMissingOrder_GetTheSameFieldError_AndNothingIsStored()
    {
        await using var w = await CreateAsync();
        var foreign = await w.PaidOrderAsync(StudentB);
        var refunded = await w.RefundedOrderAsync(StudentA);

        var errors = new List<string[]>();
        foreach (var orderId in new[] { foreign, refunded, Guid.NewGuid() })
        {
            var refused = await Assert.ThrowsAsync<ValidationException>(() => w.SendAsync(StudentA, Message(orderId)));
            errors.Add(refused.Errors[nameof(CreateStudentMessageCommand.OrderId)]);
        }

        Assert.All(errors, e => Assert.Equal(errors[0], e));
        await using var db = w.Database.NewContext();
        Assert.Equal(0, await db.ContactMessages.CountAsync());
    }

    [Fact]
    public async Task AC19_2_TheSixthMessageIn24Hours_IsRefused_AndTheNextDayIsAllowed()
    {
        await using var w = await CreateAsync();
        for (var i = 0; i < CreateStudentMessageCommandHandler.PerDay; i++)
            Assert.Equal(CreateStudentMessageOutcome.Created, (await w.SendAsync(StudentA, Message(text: $"Question number {i} about the course."))).Outcome);

        var sixth = await w.SendAsync(StudentA, Message(text: "One question too many for today."));

        Assert.Equal(CreateStudentMessageOutcome.DailyLimitReached, sixth.Outcome);
        Assert.Equal(TimeSpan.FromHours(24), sixth.RetryAfter);
        // Another student is not affected, and the place comes back when the oldest message leaves the window.
        Assert.Equal(CreateStudentMessageOutcome.Created, (await w.SendAsync(StudentB, Message())).Outcome);
        w.Clock.Advance(TimeSpan.FromHours(24) + TimeSpan.FromSeconds(1));
        Assert.Equal(CreateStudentMessageOutcome.Created, (await w.SendAsync(StudentA, Message(text: "One question too many for today."))).Outcome);
    }

    [Fact]
    public async Task AC19_2_AMessageTheAdminDeleted_StillCountsTowardTheLimit()
    {
        await using var w = await CreateAsync();
        for (var i = 0; i < CreateStudentMessageCommandHandler.PerDay; i++)
            await w.SendAsync(StudentA, Message(text: $"Question number {i} about the course."));
        await using (var db = w.Database.NewContext())
        {
            db.ContactMessages.Remove(await db.ContactMessages.FirstAsync());
            await db.SaveChangesAsync();
        }

        Assert.Equal(CreateStudentMessageOutcome.DailyLimitReached, (await w.SendAsync(StudentA, Message(text: "Another question."))).Outcome);
    }

    [Fact]
    public async Task AC19_2_ASecondOpenMessageAboutOneOrder_IsRefused_UntilTheFirstIsClosed()
    {
        await using var w = await CreateAsync();
        var orderId = await w.PaidOrderAsync(StudentA);
        var first = await w.SendAsync(StudentA, Message(orderId));

        var refused = await Assert.ThrowsAsync<ValidationException>(() =>
            w.SendAsync(StudentA, Message(orderId, text: "Writing again about the same order.")));
        Assert.Contains(nameof(CreateStudentMessageCommand.OrderId), refused.Errors.Keys);

        await using (var db = w.Database.NewContext())
        {
            (await db.ContactMessages.SingleAsync()).Close(TestClock.NowUtc);
            await db.SaveChangesAsync();
        }
        var second = await w.SendAsync(StudentA, Message(orderId, text: "Writing again about the same order."));
        Assert.Equal(CreateStudentMessageOutcome.Created, second.Outcome);
        Assert.NotEqual(first.MessageId, second.MessageId);
    }

    [Fact]
    public async Task AC19_2_TwoPostsAboutOneOrderAtOnce_LeaveOneMessage_TheIndexDecides()
    {
        await using var w = await CreateAsync();
        var orderId = await w.PaidOrderAsync(StudentA);

        // The other post saves its message between this post's checks and its save.
        await using (var db = w.Database.NewContext(new CompetingMessage(w, orderId)))
        {
            var refused = await Assert.ThrowsAsync<ValidationException>(() =>
                w.CreateHandler(db, StudentA).Handle(Message(orderId), default).AsTask());
            Assert.Contains(nameof(CreateStudentMessageCommand.OrderId), refused.Errors.Keys);
        }

        await using var check = w.Database.NewContext();
        Assert.Equal(1, await check.ContactMessages.CountAsync(m => m.OrderId == orderId));
    }

    [Fact]
    public async Task ADoubleClick_SavesTheMessageOnce()
    {
        await using var w = await CreateAsync();

        Assert.Equal(CreateStudentMessageOutcome.Created, (await w.SendAsync(StudentA, Message())).Outcome);
        Assert.Equal(CreateStudentMessageOutcome.Repeated, (await w.SendAsync(StudentA, Message())).Outcome);

        await using var db = w.Database.NewContext();
        Assert.Equal(1, await db.ContactMessages.CountAsync());
    }

    [Fact]
    public async Task WhileAnotherPostHoldsTheLock_TheMessageIsRefused_NotCountedBlind()
    {
        await using var w = await CreateAsync();
        var held = await w.Throttle.TryLockAsync(CreateStudentMessageCommandHandler.LockKey(StudentA), TimeSpan.FromSeconds(30));
        Assert.True(held.Acquired);

        await Assert.ThrowsAsync<BusinessRuleException>(() => w.SendAsync(StudentA, Message()));

        await w.Throttle.ReleaseAsync(CreateStudentMessageCommandHandler.LockKey(StudentA), held.Holder);
        // The refusal released the repeat key, so the same post now goes through.
        Assert.Equal(CreateStudentMessageOutcome.Created, (await w.SendAsync(StudentA, Message())).Outcome);
    }

    [Fact]
    public async Task WhenTheThrottleStoreIsDown_TheMessageIsRefused()
    {
        await using var w = await CreateAsync();
        w.Throttle = new LockRefused();

        await Assert.ThrowsAsync<BusinessRuleException>(() => w.SendAsync(StudentA, Message()));

        await using var db = w.Database.NewContext();
        Assert.Equal(0, await db.ContactMessages.CountAsync());
    }

    [Theory]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(2000, true)]
    [InlineData(2001, false)]
    public void AC19_2_ASignedInMessage_Is10To2000Characters(int length, bool valid)
        => Assert.Equal(valid, new CreateStudentMessageCommandValidator().Validate(Message(text: new string('a', length))).IsValid);

    [Fact]
    public void AC19_2_AVisitorsMessage_KeepsThe4000Limit()
    {
        var validator = new CreateContactMessageCommandValidator();
        Assert.True(validator.Validate(new CreateContactMessageCommand("Visitor", "", "v@madrasa.org", "Hello", new string('a', 4000))).IsValid);
        Assert.False(validator.Validate(new CreateContactMessageCommand("Visitor", "", "v@madrasa.org", "Hello", new string('a', 4001))).IsValid);
    }

    [Fact]
    public async Task AC19_1_TheFormsOrderList_HoldsOnlyTheSendersOwnPaidOrders()
    {
        await using var w = await CreateAsync();
        // At most one Paid order per student and course, so the cancelled one comes first.
        await w.RefundedOrderAsync(StudentA);
        var own = await w.PaidOrderAsync(StudentA);
        await w.PaidOrderAsync(StudentB);
        await w.SendAsync(StudentA, Message(own));

        await using var db = w.Database.NewContext();
        var orders = await new GetMyOpenRefundableOrdersQueryHandler(db, Student(StudentA)).Handle(new GetMyOpenRefundableOrdersQuery(), default);

        var only = Assert.Single(orders);
        Assert.Equal(own, only.OrderId);
        Assert.True(only.HasOpenMessage);
    }

    [Fact]
    public async Task AC19_6_MyMessages_ListsOnlyTheSendersOwn()
    {
        await using var w = await CreateAsync();
        await w.SendAsync(StudentA, Message(subject: "Mine"));
        await w.SendAsync(StudentB, Message(subject: "Someone else's"));
        await using (var db = w.Database.NewContext())
        {
            db.ContactMessages.Add(new ContactMessage("Visitor", "", $"{StudentA}@madrasa.org", "Typed my address", "A visitor typed it."));
            await db.SaveChangesAsync();
        }

        await using var read = w.Database.NewContext();
        var page = await new GetMyMessagesQueryHandler(read, Student(StudentA)).Handle(new GetMyMessagesQuery(), default);

        Assert.Equal(["Mine"], page.Items.Select(i => i.Subject));
    }

    [Fact]
    public async Task AC19_6_AnotherStudentsThread_IsNotFound()
    {
        await using var w = await CreateAsync();
        var theirs = await w.SendAsync(StudentB, Message());

        await using var db = w.Database.NewContext();
        var handler = new GetMyMessageThreadQueryHandler(db, Student(StudentA));
        await Assert.ThrowsAsync<NotFoundException>(() => handler.Handle(new GetMyMessageThreadQuery(theirs.MessageId!.Value), default).AsTask());
        await Assert.ThrowsAsync<NotFoundException>(() => handler.Handle(new GetMyMessageThreadQuery(Guid.NewGuid()), default).AsTask());
    }

    [Fact]
    public async Task AC19_6_TheThread_ShowsTheRepliesThroughTheMailRenderer_SoTypedHtmlIsText()
    {
        await using var w = await CreateAsync();
        var mine = (await w.SendAsync(StudentA, Message())).MessageId!.Value;
        await using (var db = w.Database.NewContext())
        {
            db.OfficialEmails.AddRange(
                new OfficialEmail(AdminId, $"{StudentA}@madrasa.org", "Re: Refund request", "**Done.** <script>alert(1)</script>",
                    MailLanguage.English, MailDirection.LeftToRight, OutboxPriority.Normal, false, Guid.NewGuid(), mine, null),
                new OfficialEmail(AdminId, AdminId + "@madrasa.org", "Re: Refund request", "A test copy",
                    MailLanguage.English, MailDirection.LeftToRight, OutboxPriority.Normal, true, Guid.NewGuid(), mine, null));
            await db.SaveChangesAsync();
        }

        await using var read = w.Database.NewContext();
        var thread = await new GetMyMessageThreadQueryHandler(read, Student(StudentA)).Handle(new GetMyMessageThreadQuery(mine), default);

        var reply = Assert.Single(thread.Replies);
        Assert.Contains("<strong>Done.</strong>", reply.BodyHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", reply.BodyHtml, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;", reply.BodyHtml, StringComparison.Ordinal);
    }

    private sealed class CompetingMessage(StudentMessageWorld world, Guid orderId) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done && eventData.Context?.ChangeTracker.Entries<ContactMessage>().Any(e => e.State == EntityState.Added) == true)
            {
                _done = true;
                await using var other = world.Database.NewContext();
                other.ContactMessages.Add(ContactMessage.FromStudent(StudentA, "Sara", $"{StudentA}@madrasa.org", "Refund request",
                    "The first of two posts at once.", ContactMessageTopic.Refund, orderId));
                await other.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
    }

    /// <summary>A store that cannot be reached: every lock is refused (a read-then-write rule fails closed).</summary>
    private sealed class LockRefused : IRequestThrottle
    {
        public Task<ThrottleResult> TryAcquireAsync(string key, TimeSpan window, CancellationToken ct = default)
            => Task.FromResult(new ThrottleResult(true, TimeSpan.Zero));
        public Task<ThrottleResult> TryLockAsync(string key, TimeSpan window, CancellationToken ct = default)
            => Task.FromResult(new ThrottleResult(false, TimeSpan.Zero));
        public Task ReleaseAsync(string key, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> IsHeldAsync(string key, CancellationToken ct = default) => Task.FromResult(false);
    }
}
