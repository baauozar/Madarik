using System.Net;
using System.Text.Json;
using Madarik.Application.Common.Behaviors;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Features.Mail;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Madarik.Domain.Exceptions;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;
using static Madarik.IntegrationTests.Handlers.OfficialEmailScenario;

namespace Madarik.IntegrationTests.Handlers;

/// <summary>
/// The composer sends what the admin previewed, once: the send token,
/// the replay rule decided by the unique SendNonce index, the reply fields set by the server, and one-save atomicity.
/// </summary>
public sealed class OfficialEmailsSendWhatWasPreviewedOnceTests
{
    [Fact]
    public async Task APreviewedEmail_IsQueuedOnce_WithItsRecordOutboxRowAndAuditRow()
    {
        await using var s = await CreateAsync();
        var draft = Standalone();
        var preview = await s.PreviewAsync(draft);

        var result = await s.SendAsync(SendOf(draft, preview));

        Assert.Equal(SendOfficialEmailOutcome.Queued, result.Outcome);
        await using var db = s.Database.NewContext();
        var record = await db.OfficialEmails.SingleAsync();
        var outbox = await db.OutboxMessages.SingleAsync();
        Assert.Equal(result.OfficialEmailId, record.Id);
        Assert.Equal(outbox.Id, record.OutboxMessageId);
        Assert.Equal(("partner@madrasa.org", "About your course", Body), (record.ToEmail, record.Subject, record.Body));
        Assert.Equal(AdminId, record.SentByUserId);
        Assert.Equal("partner@madrasa.org", outbox.Recipient);
        Assert.Equal(OutboxPriority.Normal, outbox.Priority);
        var mail = JsonSerializer.Deserialize<EmailRequestedDomainEvent>(outbox.ContentJson)!;
        Assert.Equal(preview.Html, mail.HtmlBody);
        Assert.Equal("Mail.Sent", (await db.AdminAuditLogs.SingleAsync(a => a.TargetEntity == nameof(OfficialEmail))).ActionName);
    }

    [Fact]
    public async Task High_IsUsedOnlyWhenChosen()
    {
        await using var s = await CreateAsync();
        var draft = Standalone(priority: OutboxPriority.High);
        await s.SendAsync(SendOf(draft, await s.PreviewAsync(draft)));

        await using var db = s.Database.NewContext();
        Assert.Equal(OutboxPriority.High, (await db.OutboxMessages.SingleAsync()).Priority);
        Assert.Equal(OutboxPriority.High, (await db.OfficialEmails.SingleAsync()).Priority);
    }

    [Fact]
    public async Task AReplayedToken_QueuesNothing_AndIsToldAlreadyQueued()
    {
        await using var s = await CreateAsync();
        var draft = Standalone();
        var send = SendOf(draft, await s.PreviewAsync(draft));

        Assert.Equal(SendOfficialEmailOutcome.Queued, (await s.SendAsync(send)).Outcome);
        Assert.Equal(SendOfficialEmailOutcome.AlreadyQueued, (await s.SendAsync(send with { })).Outcome);

        await using var db = s.Database.NewContext();
        Assert.Equal(1, await db.OfficialEmails.CountAsync());
        Assert.Equal(1, await db.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task ADoublePost_WhileTheFirstIsSaving_IsRefused_AndSendsOnce()
    {
        await using var s = await CreateAsync();
        var draft = Standalone();
        var send = SendOf(draft, await s.PreviewAsync(draft));

        // The first post holds the send lock while it saves; the second arrives meanwhile.
        var first = await s.Throttle.TryLockAsync(SendOfficialEmailCommandHandler.LockKey, TimeSpan.FromSeconds(30));
        Assert.True(first.Acquired);
        await Assert.ThrowsAsync<BusinessRuleException>(() => s.SendAsync(send));
        await s.Throttle.ReleaseAsync(SendOfficialEmailCommandHandler.LockKey, first.Holder);

        Assert.Equal(SendOfficialEmailOutcome.Queued, (await s.SendAsync(send)).Outcome);
        Assert.Equal(SendOfficialEmailOutcome.AlreadyQueued, (await s.SendAsync(send)).Outcome);
        await using var db = s.Database.NewContext();
        Assert.Equal(1, await db.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task TwoPostsOfOneToken_RacingToTheIndex_LeaveOneEmail_AndTheLoserChangesNothing()
    {
        await using var s = await CreateAsync();
        var messageId = await s.StudentMessageAsync();
        var draft = Reply(messageId);
        var preview = await s.PreviewAsync(draft);
        var version = (await s.MessageAsync(messageId)).RowVersion;

        // The competing post saves its record between this post's checks and its save.
        await using (var db = s.Database.NewContext(new CompetingSend(s.Database)))
        {
            var result = await s.SendHandler(db).Handle(SendOf(draft, preview, rowVersion: version), default);
            Assert.Equal(SendOfficialEmailOutcome.AlreadyQueued, result.Outcome);
        }

        await using var check = s.Database.NewContext();
        Assert.Equal(1, await check.OfficialEmails.CountAsync());
        Assert.Equal(0, await check.OutboxMessages.CountAsync());
        Assert.Equal(0, await check.UserNotices.CountAsync());
        Assert.Equal(ContactMessageStatus.New, (await check.ContactMessages.SingleAsync()).Status);
        Assert.DoesNotContain(await check.AdminAuditLogs.Select(a => a.ActionName).ToListAsync(), a => a == "Mail.Sent");
    }

    [Fact]
    public async Task ATamperedToken_IsRefusedAndAudited_AndNothingIsQueued()
    {
        await using var s = await CreateAsync();
        var draft = Standalone();
        var preview = await s.PreviewAsync(draft);
        var tampered = preview.SendToken[..^4] + (preview.SendToken.EndsWith("AAAA", StringComparison.Ordinal) ? "BBBB" : "AAAA");

        var result = await s.SendAsync(SendOf(draft, preview, token: tampered));

        Assert.Equal(SendOfficialEmailOutcome.PreviewInvalid, result.Outcome);
        await using var db = s.Database.NewContext();
        Assert.Equal(0, await db.OfficialEmails.CountAsync());
        Assert.Equal(0, await db.OutboxMessages.CountAsync());
        var audit = await db.AdminAuditLogs.SingleAsync();
        Assert.Equal("Mail.Refused", audit.ActionName);
        Assert.Contains("partner@madrasa.org", audit.Details, StringComparison.Ordinal);
        Assert.Contains("About your course", audit.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APreviewOlderThan30Minutes_IsRefused()
    {
        await using var s = await CreateAsync();
        var draft = Standalone();
        var preview = await s.PreviewAsync(draft);

        s.Clock.Advance(TimeSpan.FromMinutes(31));

        Assert.Equal(SendOfficialEmailOutcome.PreviewInvalid, (await s.SendAsync(SendOf(draft, preview))).Outcome);
        await using var db = s.Database.NewContext();
        Assert.Equal(0, await db.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task AnotherAdminsPreview_CannotBeSent()
    {
        await using var s = await CreateAsync();
        var draft = Standalone();
        var preview = await s.PreviewAsync(draft);

        var result = await s.SendAsync(SendOf(draft, preview), TestUser.Admin("admin-b"));

        Assert.Equal(SendOfficialEmailOutcome.PreviewInvalid, result.Outcome);
        await using var db = s.Database.NewContext();
        Assert.Equal(0, await db.OutboxMessages.CountAsync());
    }

    [Theory]
    [InlineData("to")]
    [InlineData("subject")]
    [InlineData("body")]
    [InlineData("language")]
    [InlineData("direction")]
    [InlineData("priority")]
    public async Task ADraftChangedAfterThePreview_IsRefused(string field)
    {
        await using var s = await CreateAsync();
        var draft = Standalone();
        var preview = await s.PreviewAsync(draft);
        var send = SendOf(draft, preview);

        var changed = field switch
        {
            "to" => send with { To = "someone-else@madrasa.org" },
            "subject" => send with { Subject = "A different subject" },
            "body" => send with { Body = Body + " and one more line" },
            "language" => send with { Language = MailLanguage.Arabic },
            "direction" => send with { Direction = MailDirection.RightToLeft },
            _ => send with { Priority = OutboxPriority.High }
        };

        Assert.Equal(SendOfficialEmailOutcome.PreviewInvalid, (await s.SendAsync(changed)).Outcome);
        await using var db = s.Database.NewContext();
        Assert.Equal(0, await db.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task TheTestSendToken_CannotSendTheRealEmail()
    {
        await using var s = await CreateAsync();
        var draft = Standalone();
        var preview = await s.PreviewAsync(draft);

        var result = await s.SendAsync(SendOf(draft, preview, isTest: false, token: preview.TestSendToken));

        Assert.Equal(SendOfficialEmailOutcome.PreviewInvalid, result.Outcome);
    }

    [Fact]
    public async Task PreviewAndSend_HashTheSanitizedText_SoTheyAgree()
    {
        await using var s = await CreateAsync();
        const string RawBody = "  Hello <script>alert(1)</script>**team**, see you soon.  ";
        var rawDraft = Standalone(subject: "  Course news  ", body: RawBody);

        // Both messages pass the input sanitization behaviour first, as on the site.
        await using var previewDb = s.Database.NewContext();
        var preview = await new InputSanitizationPipelineBehavior<PreviewOfficialEmailQuery, OfficialEmailPreview>()
            .Handle(rawDraft with { }, default, (m, ct) => s.PreviewHandler(previewDb).Handle(m, ct));
        Assert.Equal("Course news", preview.Subject);

        await using var sendDb = s.Database.NewContext();
        var result = await new InputSanitizationPipelineBehavior<SendOfficialEmailCommand, SendOfficialEmailResult>()
            .Handle(SendOf(rawDraft, preview), default, (m, ct) => s.SendHandler(sendDb).Handle(m, ct));

        Assert.Equal(SendOfficialEmailOutcome.Queued, result.Outcome);
        await using var db = s.Database.NewContext();
        Assert.Equal("Hello **team**, see you soon.", (await db.OfficialEmails.SingleAsync()).Body);
    }

    [Fact]
    public async Task AnAddressNoAccountUses_NeedsAConfirmation_BeforeItIsSent()
    {
        await using var s = await CreateAsync();
        var draft = Standalone();
        var preview = await s.PreviewAsync(draft);
        Assert.False(preview.RecipientIsAccount);

        Assert.Equal(SendOfficialEmailOutcome.ConfirmationRequired, (await s.SendAsync(SendOf(draft, preview, confirmed: false))).Outcome);
        await using (var db = s.Database.NewContext())
            Assert.Equal(0, await db.OutboxMessages.CountAsync());

        // The same preview, confirmed, goes out: asking for the confirmation did not use the token.
        Assert.Equal(SendOfficialEmailOutcome.Queued, (await s.SendAsync(SendOf(draft, preview, confirmed: true))).Outcome);

        var known = Standalone(to: StudentEmail);
        var knownPreview = await s.PreviewAsync(known);
        Assert.True(knownPreview.RecipientIsAccount);
        Assert.Equal(SendOfficialEmailOutcome.Queued, (await s.SendAsync(SendOf(known, knownPreview, confirmed: false))).Outcome);
    }

    [Fact]
    public async Task AReplyToAStudent_GoesToTheAccountsCurrentAddress_MarksItReplied_AndLeavesAFixedNotice()
    {
        await using var s = await CreateAsync();
        var messageId = await s.StudentMessageAsync();
        var draft = Reply(messageId);
        var preview = await s.PreviewAsync(draft);

        // The server set To, subject and language from the message: the posted ones were ignored.
        Assert.Equal(StudentEmail, preview.To);
        Assert.Equal("Re: Refund for my order", preview.Subject);
        Assert.Equal(MailLanguage.English, preview.Language);
        Assert.True(preview.RecipientIsAccount);

        var result = await s.SendAsync(SendOf(draft, preview, rowVersion: (await s.MessageAsync(messageId)).RowVersion, confirmed: false));

        Assert.Equal(SendOfficialEmailOutcome.Queued, result.Outcome);
        await using var db = s.Database.NewContext();
        var message = await db.ContactMessages.SingleAsync();
        Assert.Equal(ContactMessageStatus.Replied, message.Status);
        var record = await db.OfficialEmails.SingleAsync();
        Assert.Equal((StudentEmail, messageId), (record.ToEmail, record.ContactMessageId!.Value));
        Assert.Equal(StudentEmail, (await db.OutboxMessages.SingleAsync()).Recipient);
        Assert.DoesNotContain(await db.OutboxMessages.Select(o => o.Recipient).ToListAsync(), r => r == "attacker@evil.org");

        var notice = await db.UserNotices.SingleAsync();
        Assert.Equal(StudentId, notice.RecipientUserId);
        Assert.Equal((SendOfficialEmailCommandHandler.NoticeEn, SendOfficialEmailCommandHandler.NoticeAr), (notice.TextEn, notice.TextAr));
        Assert.Equal($"/student/messages/{messageId}", notice.LinkPath);
        Assert.DoesNotContain(BodyMarker, notice.TextEn + notice.TextAr, StringComparison.Ordinal);
        Assert.Equal(1, s.Live.Sent);
    }

    [Fact]
    public async Task AReplyToAVisitor_GoesToTheMessagesAddress_InTheVisitorsLanguage_WithNoNotice()
    {
        await using var s = await CreateAsync();
        var arabic = await s.VisitorMessageAsync();
        var english = await s.VisitorMessageAsync("A question", "Hello, I have a question about the courses.");

        var arabicPreview = await s.PreviewAsync(Reply(arabic));
        var englishPreview = await s.PreviewAsync(Reply(english));
        Assert.Equal(("visitor@madrasa.org", MailLanguage.Arabic), (arabicPreview.To, arabicPreview.Language));
        Assert.Equal(OfficialEmailDrafts.VisitorReplySubjectAr, arabicPreview.Subject);
        Assert.Equal(MailLanguage.English, englishPreview.Language);

        var result = await s.SendAsync(SendOf(Reply(arabic), arabicPreview, rowVersion: (await s.MessageAsync(arabic)).RowVersion));

        Assert.Equal(SendOfficialEmailOutcome.Queued, result.Outcome);
        await using var db = s.Database.NewContext();
        Assert.Equal(0, await db.UserNotices.CountAsync());
        Assert.Equal(ContactMessageStatus.Replied, (await db.ContactMessages.SingleAsync(m => m.Id == arabic)).Status);
        Assert.Equal(0, s.Live.Sent);
    }

    /// <summary>
    /// SEC-02: anyone can type a visitor message, so its subject never rides in the header of a mail sent
    /// from the site's address. The reply gets a fixed subject in the reply's language; the sent record and the outbox carry it.
    /// </summary>
    [Fact]
    public async Task VisitorReply_SubjectDoesNotCarryTheVisitorsText()
    {
        await using var s = await CreateAsync();
        const string Lure = "Your refund is approved, sign in at evil.org";
        var english = await s.VisitorMessageAsync(Lure, "Hello, I have a question about the courses.");
        var arabic = await s.VisitorMessageAsync("اضغط هنا لاسترداد مبلغك", "مرحبا، عندي سؤال عن الدورات.");

        var englishPreview = await s.PreviewAsync(Reply(english));
        var arabicPreview = await s.PreviewAsync(Reply(arabic));
        Assert.Equal("Re: your message to Madarik", englishPreview.Subject);
        Assert.Equal("ردّ على رسالتك إلى مَدارِك", arabicPreview.Subject);

        Assert.Equal(SendOfficialEmailOutcome.Queued,
            (await s.SendAsync(SendOf(Reply(english), englishPreview, rowVersion: (await s.MessageAsync(english)).RowVersion))).Outcome);
        await using var db = s.Database.NewContext();
        Assert.Equal(OfficialEmailDrafts.VisitorReplySubjectEn, (await db.OfficialEmails.SingleAsync()).Subject);
        Assert.DoesNotContain("evil.org", (await db.OutboxMessages.SingleAsync()).ContentJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMessageWhoseAccountWasDeleted_CannotBeRepliedTo()
    {
        await using var s = await CreateAsync();
        var messageId = await s.StudentMessageAsync();
        var draft = Reply(messageId);
        var preview = await s.PreviewAsync(draft);
        var version = (await s.MessageAsync(messageId)).RowVersion;

        s.Users.Emails.Remove(StudentId);

        await Assert.ThrowsAsync<BusinessRuleException>(() => s.PreviewAsync(draft));
        await Assert.ThrowsAsync<BusinessRuleException>(() => s.SendAsync(SendOf(draft, preview, rowVersion: version)));
        await using var db = s.Database.NewContext();
        Assert.Equal(0, await db.OutboxMessages.CountAsync());
        Assert.Equal(ContactMessageStatus.New, (await db.ContactMessages.SingleAsync()).Status);
    }

    [Fact]
    public async Task AClosedMessage_TakesNoReply()
    {
        await using var s = await CreateAsync();
        var messageId = await s.StudentMessageAsync();
        var draft = Reply(messageId);
        var preview = await s.PreviewAsync(draft);
        await using (var db = s.Database.NewContext())
        {
            (await db.ContactMessages.SingleAsync()).Close(TestClock.NowUtc);
            await db.SaveChangesAsync();
        }

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            s.SendAsync(SendOf(draft, preview, rowVersion: [])));
        await using var check = s.Database.NewContext();
        Assert.Equal(0, await check.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task AStaleMessageVersion_IsRefused_AndLeavesTheMessageAsItWas()
    {
        await using var s = await CreateAsync();
        var messageId = await s.StudentMessageAsync();
        var draft = Reply(messageId);
        var preview = await s.PreviewAsync(draft);

        Assert.Equal(SendOfficialEmailOutcome.MessageChanged,
            (await s.SendAsync(SendOf(draft, preview, rowVersion: [1, 2, 3, 4, 5, 6, 7, 8]))).Outcome);

        await using var db = s.Database.NewContext();
        Assert.Equal(ContactMessageStatus.New, (await db.ContactMessages.SingleAsync()).Status);
        Assert.Equal(0, await db.OfficialEmails.CountAsync());
        Assert.Equal(0, await db.OutboxMessages.CountAsync());
        Assert.Equal(0, await db.UserNotices.CountAsync());
    }

    [Fact]
    public async Task ARefusedReply_LeavesTheMessageAndTheNoticeUntouched()
    {
        await using var s = await CreateAsync();
        var messageId = await s.StudentMessageAsync();
        var draft = Reply(messageId);
        var preview = await s.PreviewAsync(draft);
        await s.SeedSendsAsync(SendOfficialEmailCommandHandler.PerAdminPerHour);

        var result = await s.SendAsync(SendOf(draft, preview, rowVersion: (await s.MessageAsync(messageId)).RowVersion));

        Assert.Equal(SendOfficialEmailOutcome.HourlyLimitReached, result.Outcome);
        await using var db = s.Database.NewContext();
        var message = await db.ContactMessages.SingleAsync();
        Assert.Equal(ContactMessageStatus.New, message.Status);
        Assert.False(message.IsRead);
        Assert.Equal(0, await db.UserNotices.CountAsync());
        Assert.Equal(0, await db.OutboxMessages.CountAsync());
        Assert.Equal(0, await db.OfficialEmails.CountAsync(e => e.ContactMessageId == messageId));
    }

    [Theory]
    [InlineData("student")]
    [InlineData("instructor")]
    public async Task AStudentOrAnInstructor_IsToldTheComposerDoesNotExist(string role)
    {
        await using var s = await CreateAsync();
        var caller = role == "student" ? TestUser.Student(StudentId) : TestUser.Instructor("inst-a");
        var draft = Standalone();
        var preview = await s.PreviewAsync(draft);

        await Assert.ThrowsAsync<NotFoundException>(() => s.PreviewAsync(draft, caller));
        await Assert.ThrowsAsync<NotFoundException>(() => s.SendAsync(SendOf(draft, preview), caller));
        await using (var db = s.Database.NewContext())
            await Assert.ThrowsAsync<NotFoundException>(() =>
                new GetSentEmailsPageQueryHandler(db, caller, s.Users).Handle(new GetSentEmailsPageQuery(), default).AsTask());

        await using var check = s.Database.NewContext();
        Assert.Equal(0, await check.OutboxMessages.CountAsync());
    }

    [Fact]
    public async Task ATestSend_GoesToTheAdmin_KeepsNoBody_AndIsNotListed()
    {
        await using var s = await CreateAsync();
        var draft = Standalone();
        var preview = await s.PreviewAsync(draft);
        Assert.Equal(AdminEmail, preview.TestRecipient);

        var test = await s.SendAsync(SendOf(draft, preview, isTest: true));
        var real = await s.SendAsync(SendOf(draft, preview));

        Assert.Equal((SendOfficialEmailOutcome.Queued, SendOfficialEmailOutcome.Queued), (test.Outcome, real.Outcome));
        await using var db = s.Database.NewContext();
        var testRecord = await db.OfficialEmails.SingleAsync(e => e.IsTest);
        Assert.Equal((AdminEmail, string.Empty), (testRecord.ToEmail, testRecord.Body));
        Assert.Equal(AdminEmail, (await db.OutboxMessages.SingleAsync(o => o.Id == testRecord.OutboxMessageId)).Recipient);
        Assert.Equal("Mail.TestSent", (await db.AdminAuditLogs.SingleAsync(a => a.TargetId == testRecord.Id.ToString())).ActionName);

        var page = await new GetSentEmailsPageQueryHandler(db, Admin, s.Users).Handle(new GetSentEmailsPageQuery(), default);
        var item = Assert.Single(page.Items);
        Assert.Equal(real.OfficialEmailId, item.Id);
        Assert.Equal("Site Admin", item.SentByNameEn);
        Assert.DoesNotContain(typeof(SentEmailItemDto).GetProperties(), p => p.Name.Contains("Body", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheSentList_ShowsTheLiveOutboxState_AndFiltersByIt()
    {
        await using var s = await CreateAsync();
        var first = Standalone(to: StudentEmail);
        await s.SendAsync(SendOf(first, await s.PreviewAsync(first)));
        var second = Standalone(to: AdminEmail, subject: "Second email");
        await s.SendAsync(SendOf(second, await s.PreviewAsync(second)));
        await using (var db = s.Database.NewContext())
        {
            (await db.OutboxMessages.SingleAsync(o => o.Recipient == StudentEmail)).MarkProcessed(TestClock.NowUtc);
            await db.SaveChangesAsync();
        }

        await using var read = s.Database.NewContext();
        var handler = new GetSentEmailsPageQueryHandler(read, Admin, s.Users);
        var sent = await handler.Handle(new GetSentEmailsPageQuery(Status: OfficialEmailStatus.Sent), default);
        var queued = await handler.Handle(new GetSentEmailsPageQuery(Status: OfficialEmailStatus.Queued), default);

        Assert.Equal(StudentEmail, Assert.Single(sent.Items).ToEmail);
        Assert.Equal("Second email", Assert.Single(queued.Items).Subject);
    }

    [Fact]
    public async Task TheBody_NeverReachesAnAuditRowOrALogLine()
    {
        await using var s = await CreateAsync();
        var messageId = await s.StudentMessageAsync();
        var draft = Reply(messageId);
        var preview = await s.PreviewAsync(draft);

        await s.SendAsync(SendOf(draft, preview, rowVersion: (await s.MessageAsync(messageId)).RowVersion));
        await s.SendAsync(SendOf(draft, preview, token: "not-a-token"));
        var standalone = Standalone();
        await s.SendAsync(SendOf(standalone, await s.PreviewAsync(standalone), isTest: true));

        await using var db = s.Database.NewContext();
        var audit = await db.AdminAuditLogs.Select(a => a.Details).ToListAsync();
        Assert.Contains(await db.AdminAuditLogs.Select(a => a.ActionName).ToListAsync(), a => a == "Mail.Refused");
        Assert.All(audit, details => Assert.DoesNotContain(BodyMarker, WebUtility.HtmlDecode(details), StringComparison.Ordinal));
        Assert.All(s.Log.Entries, e => Assert.DoesNotContain(BodyMarker, e.Message, StringComparison.Ordinal));
    }

    /// <summary>Another post of the same token saves its record just before this post's save.</summary>
    private sealed class CompetingSend(SqliteTestDatabase database) : SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var mine = eventData.Context?.ChangeTracker.Entries<OfficialEmail>().FirstOrDefault(e => e.State == EntityState.Added)?.Entity;
            if (!_done && mine is not null)
            {
                _done = true;
                await using var other = database.NewContext();
                other.OfficialEmails.Add(new OfficialEmail(AdminId, mine.ToEmail, mine.Subject, mine.Body, mine.Language, mine.Direction,
                    mine.Priority, false, mine.SendNonce, null, null));
                await other.SaveChangesAsync(cancellationToken);
            }

            return result;
        }
    }
}
