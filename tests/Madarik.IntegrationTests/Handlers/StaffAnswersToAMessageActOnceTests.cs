using Madarik.Application.Common.Exceptions;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Courses.Commands.Admin;
using Madarik.Application.Features.Mail;
using Madarik.Domain.Common;
using Madarik.Domain.Enums;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Madarik.IntegrationTests.Handlers.StudentMessageWorld;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The admin's side of the details page with the order card, closing, the
/// refund from a message (order from the message, once, with the status and the audit link), the admin check in every
/// handler, and two admins answering one message.
/// </summary>
public sealed class StaffAnswersToAMessageActOnceTests
{
    private static async Task<Guid> MessageAboutAsync(StudentMessageWorld w, Guid? orderId, string student = StudentA)
        => (await w.SendAsync(student, Message(orderId))).MessageId!.Value;

    [Fact]
    public async Task AC19_5_ARefundFromAMessage_RefundsTheMessagesOrder_MarksItReplied_AndTheAuditNamesTheMessage()
    {
        await using var w = await CreateAsync();
        var orderId = await w.PaidOrderAsync(StudentA);
        var messageId = await MessageAboutAsync(w, orderId);

        Assert.True(await w.RefundFromMessageAsync(messageId, (await w.MessageAsync(messageId)).RowVersion));

        await using var db = w.Database.NewContext();
        Assert.Equal(OrderStatus.Refunded, (await db.Orders.SingleAsync(o => o.Id == orderId)).Status);
        var message = await db.ContactMessages.SingleAsync(m => m.Id == messageId);
        Assert.Equal(ContactMessageStatus.Replied, message.Status);
        Assert.True(message.IsRead);
        var audit = await db.AdminAuditLogs.SingleAsync(a => a.ActionName == "RefundOrder");
        Assert.Equal(orderId.ToString(), audit.TargetId);
        Assert.Contains($"Message: {messageId}", audit.Details, StringComparison.Ordinal);
        Assert.False(await db.Enrollments.AnyAsync(e => e.StudentUserId == StudentA));
    }

    [Fact]
    public async Task AC19_5_ADoublePostedRefund_ActsOnce()
    {
        await using var w = await CreateAsync();
        await SqliteRowVersions.EmulateAsync(w.Database, "ContactMessages");
        var orderId = await w.PaidOrderAsync(StudentA);
        var messageId = await MessageAboutAsync(w, orderId);
        var page = (await w.MessageAsync(messageId)).RowVersion;

        Assert.True(await w.RefundFromMessageAsync(messageId, page));
        // The second post carries the version of the same page: refused, nothing more refunded, mailed or audited.
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => w.RefundFromMessageAsync(messageId, page));
        // A fresh page sees the order refunded already: the warning, no change.
        Assert.False(await w.RefundFromMessageAsync(messageId, (await w.MessageAsync(messageId)).RowVersion));

        await using var db = w.Database.NewContext();
        Assert.Equal(1, await db.AdminAuditLogs.CountAsync(a => a.ActionName == "RefundOrder"));
        Assert.Equal(1, await db.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task AC19_5_AnOrderRefundedMeanwhile_ShowsTheWarning_AndLeavesTheMessageNew()
    {
        await using var w = await CreateAsync();
        var orderId = await w.PaidOrderAsync(StudentA);
        var messageId = await MessageAboutAsync(w, orderId);
        await using (var db = w.Database.NewContext())
            Assert.True(await w.RefundHandler(db, Admin()).Handle(new RefundOrderCommand(orderId, null, false, null, null), default));

        Assert.False(await w.RefundFromMessageAsync(messageId, (await w.MessageAsync(messageId)).RowVersion));

        var message = await w.MessageAsync(messageId);
        Assert.Equal(ContactMessageStatus.New, message.Status);
        await using var check = w.Database.NewContext();
        Assert.Equal(1, await check.AdminAuditLogs.CountAsync(a => a.ActionName == "RefundOrder"));
    }

    [Fact]
    public async Task AC19_5_AMessageWithoutAnOrder_RefundsNothing_AndAMissingMessageIsNotFound()
    {
        await using var w = await CreateAsync();
        var paid = await w.PaidOrderAsync(StudentA);
        var messageId = await MessageAboutAsync(w, null);

        Assert.False(await w.RefundFromMessageAsync(messageId, (await w.MessageAsync(messageId)).RowVersion));
        await Assert.ThrowsAsync<NotFoundException>(() => w.RefundFromMessageAsync(Guid.NewGuid(), null));

        await using var db = w.Database.NewContext();
        Assert.Equal(OrderStatus.Paid, (await db.Orders.SingleAsync(o => o.Id == paid)).Status);
    }

    [Theory]
    [InlineData("student")]
    [InlineData("instructor")]
    public async Task AC19_5_OnlyAnAdminMayRefund_AnyoneElseIsToldNotFound(string role)
    {
        await using var w = await CreateAsync();
        var orderId = await w.PaidOrderAsync(StudentA);
        var messageId = await MessageAboutAsync(w, orderId);
        var caller = role == "student" ? Student(StudentA) : TestUser.Instructor("instructor-id");

        var page = (await w.MessageAsync(messageId)).RowVersion;
        await Assert.ThrowsAsync<NotFoundException>(() => w.RefundFromMessageAsync(messageId, page, caller));
        await using (var db = w.Database.NewContext())
            await Assert.ThrowsAsync<NotFoundException>(() =>
                w.RefundHandler(db, caller).Handle(new RefundOrderCommand(orderId, null, false, null, null), default).AsTask());

        await using var check = w.Database.NewContext();
        Assert.Equal(OrderStatus.Paid, (await check.Orders.SingleAsync()).Status);
        Assert.Equal(ContactMessageStatus.New, (await check.ContactMessages.SingleAsync()).Status);
    }

    [Fact]
    public void AC19_5_TheRefundForm_SendsEitherAnOrderOrAMessage_NeverBoth()
    {
        var validator = new RefundOrderCommandValidator();
        Assert.True(validator.Validate(new RefundOrderCommand(null, null, false, Guid.NewGuid(), [1])).IsValid);
        Assert.True(validator.Validate(new RefundOrderCommand(Guid.NewGuid(), null, false, null, null)).IsValid);
        Assert.False(validator.Validate(new RefundOrderCommand(Guid.NewGuid(), null, false, Guid.NewGuid(), [1])).IsValid);
        Assert.False(validator.Validate(new RefundOrderCommand(null, null, false, null, null)).IsValid);
    }

    [Fact]
    public async Task AC19_3_TheDetailsPage_ShowsTheOrderCard_WithAgeCompletionAndThePolicyWarning()
    {
        await using var w = await CreateAsync();
        var orderId = await w.PaidOrderAsync(StudentA, daysAgo: 15, progress: 10);
        var messageId = await MessageAboutAsync(w, orderId);

        await using var db = w.Database.NewContext();
        var details = await new GetAdminMessageDetailsQueryHandler(db, Admin(), w.Clock).Handle(new GetAdminMessageDetailsQuery(messageId), default);

        var card = Assert.IsType<AdminMessageOrderCardDto>(details.Order);
        Assert.Equal((orderId, 15, 10, true, true), (card.OrderId, card.AgeDays, card.CompletionPercent, card.IsOutsidePolicy, card.CanRefund));
        Assert.Equal(RefundPolicy.IsOutsidePolicy(15, 10), card.IsOutsidePolicy);
        Assert.True(details.IsFromStudent);
        Assert.True(details.CanReply);
    }

    [Theory]
    [InlineData("student")]
    [InlineData("instructor")]
    public async Task AC19_3_TheMessagePagesAndClose_AreNotFoundForAnyoneButAnAdmin(string role)
    {
        await using var w = await CreateAsync();
        var messageId = await MessageAboutAsync(w, null);
        var caller = role == "student" ? Student(StudentA) : TestUser.Instructor("instructor-id");

        await using var db = w.Database.NewContext();
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new GetAdminMessagesPageQueryHandler(db, caller).Handle(new GetAdminMessagesPageQuery(), default).AsTask());
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new GetAdminMessageDetailsQueryHandler(db, caller, w.Clock).Handle(new GetAdminMessageDetailsQuery(messageId), default).AsTask());
        await Assert.ThrowsAsync<NotFoundException>(() =>
            new CloseContactMessageCommandHandler(db, caller, w.Clock).Handle(new CloseContactMessageCommand(messageId, null), default).AsTask());
        Assert.Equal(ContactMessageStatus.New, (await w.MessageAsync(messageId)).Status);
    }

    /// <summary>SEC-04: marking a message read and deleting it check the admin in the handler too.</summary>
    [Theory]
    [InlineData("student")]
    [InlineData("instructor")]
    public async Task NonAdmin_MarkReadOrDeleteMessage_IsNotFound(string role)
    {
        await using var w = await CreateAsync();
        var messageId = await MessageAboutAsync(w, null);
        var caller = role == "student" ? Student(StudentA) : TestUser.Instructor("instructor-id");

        await using (var db = w.Database.NewContext())
        {
            await Assert.ThrowsAsync<NotFoundException>(() =>
                new MarkContactMessageReadCommandHandler(db, caller).Handle(new MarkContactMessageReadCommand(messageId), default).AsTask());
            await Assert.ThrowsAsync<NotFoundException>(() =>
                new DeleteContactMessageCommandHandler(db, caller).Handle(new DeleteContactMessageCommand(messageId), default).AsTask());
        }

        var message = await w.MessageAsync(messageId);
        Assert.False(message.IsRead);
        Assert.False(message.IsDeleted);

        // An admin still can.
        await using (var db = w.Database.NewContext())
        {
            Assert.True(await new MarkContactMessageReadCommandHandler(db, Admin()).Handle(new MarkContactMessageReadCommand(messageId), default));
            Assert.True(await new DeleteContactMessageCommandHandler(db, Admin()).Handle(new DeleteContactMessageCommand(messageId), default));
        }
    }

    [Fact]
    public async Task AC19_3_TheListFiltersByStatus()
    {
        await using var w = await CreateAsync();
        var open = await MessageAboutAsync(w, null);
        var closed = (await w.SendAsync(StudentB, Message(text: "A second question about the course."))).MessageId!.Value;
        await using (var db = w.Database.NewContext())
            await new CloseContactMessageCommandHandler(db, Admin(), w.Clock).Handle(new CloseContactMessageCommand(closed, (await w.MessageAsync(closed)).RowVersion), default);

        await using var read = w.Database.NewContext();
        var handler = new GetAdminMessagesPageQueryHandler(read, Admin());
        Assert.Equal([open], (await handler.Handle(new GetAdminMessagesPageQuery(Status: ContactMessageStatus.New), default)).Items.Select(i => i.Id));
        var closedItem = Assert.Single((await handler.Handle(new GetAdminMessagesPageQuery(Status: ContactMessageStatus.Closed), default)).Items);
        Assert.Equal((closed, true), (closedItem.Id, closedItem.IsFromStudent));
    }

    [Fact]
    public async Task AC19_4_ClosingFromAStalePage_IsRefused_AndClosingTwiceChangesNothing()
    {
        await using var w = await CreateAsync();
        await SqliteRowVersions.EmulateAsync(w.Database, "ContactMessages");
        var messageId = await MessageAboutAsync(w, null);
        var page = (await w.MessageAsync(messageId)).RowVersion;

        await using (var db = w.Database.NewContext())
            Assert.True(await new CloseContactMessageCommandHandler(db, Admin(), w.Clock).Handle(new CloseContactMessageCommand(messageId, page), default));
        await using (var db = w.Database.NewContext())
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
                new CloseContactMessageCommandHandler(db, Admin("admin-b"), w.Clock).Handle(new CloseContactMessageCommand(messageId, page), default).AsTask());
        await using (var db = w.Database.NewContext())
            Assert.False(await new CloseContactMessageCommandHandler(db, Admin(), w.Clock)
                .Handle(new CloseContactMessageCommand(messageId, (await w.MessageAsync(messageId)).RowVersion), default));

        var message = await w.MessageAsync(messageId);
        Assert.Equal((ContactMessageStatus.Closed, TestClock.NowUtc), (message.Status, message.ClosedAtUtc!.Value));
    }

    /// <summary>
    /// The gap of 2026-12-14: two admins with the page of a message that is already Replied both
    /// answered, because the second answer changed nothing on the row and so its version stayed. The answer now always
    /// writes the row, so the second admin's page is stale.
    /// </summary>
    [Fact]
    public async Task AC19_4_TwoAdminsReplyingToAMessageAlreadyReplied_TheSecondFromTheSamePage_IsRefused()
    {
        await using var s = await OfficialEmailScenario.CreateAsync();
        await SqliteRowVersions.EmulateAsync(s.Database, "ContactMessages");
        var messageId = await s.StudentMessageAsync();
        var first = OfficialEmailScenario.Reply(messageId, "First answer.");
        Assert.Equal(SendOfficialEmailOutcome.Queued,
            (await s.SendAsync(OfficialEmailScenario.SendOf(first, await s.PreviewAsync(first), rowVersion: (await s.MessageAsync(messageId)).RowVersion))).Outcome);

        // Both admins open the Replied message now and each writes a further answer.
        var page = (await s.MessageAsync(messageId)).RowVersion;
        var adminB = TestUser.Admin("admin-b");
        var answerA = OfficialEmailScenario.Reply(messageId, "Further answer from the first admin.");
        var answerB = OfficialEmailScenario.Reply(messageId, "Further answer from the second admin.");
        var previewA = await s.PreviewAsync(answerA);
        var previewB = await s.PreviewAsync(answerB, adminB);

        Assert.Equal(SendOfficialEmailOutcome.Queued, (await s.SendAsync(OfficialEmailScenario.SendOf(answerA, previewA, rowVersion: page))).Outcome);
        // The handler reports the stale page as an outcome (the controller shows the message's current state), not an exception.
        Assert.Equal(SendOfficialEmailOutcome.MessageChanged,
            (await s.SendAsync(OfficialEmailScenario.SendOf(answerB, previewB, rowVersion: page), adminB)).Outcome);

        await using var db = s.Database.NewContext();
        Assert.Equal(2, await db.OfficialEmails.CountAsync(e => e.ContactMessageId == messageId));
        Assert.Equal(2, await db.OutboxMessages.CountAsync());
    }
}
