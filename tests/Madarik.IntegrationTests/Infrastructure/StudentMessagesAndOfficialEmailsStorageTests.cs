using System.Security.Claims;
using Madarik.Application.Features.Admin;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Persistence.Encryption;
using Madarik.Infrastructure.Services;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Madarik.IntegrationTests.Infrastructure;

/// <summary>
/// The storage rules of student messages and official emails, on SQLite
/// so the unique filtered index, the database defaults, the encrypted body and ExecuteUpdate/ExecuteDelete are real.
/// </summary>
public sealed class StudentMessagesAndOfficialEmailsStorageTests
{
    private const string Student = "student-a";

    private static async Task<Guid> PaidOrderAsync(AppDbContext db)
    {
        foreach (var id in new[] { "instructor-id", Student })
            db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@academy.test", Email = $"{id}@academy.test" });
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            100m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        var order = new Order(Student, course.Id, 100m, $"{Student}@academy.test");
        order.MarkAsPaid("DEMO-1", TestClock.NowUtc);
        db.AddRange(category, instructor, course, order);
        await db.SaveChangesAsync();
        return order.Id;
    }

    private static ContactMessage AboutOrder(Guid orderId)
        => ContactMessage.FromStudent(Student, "Sara", "student-a@academy.test", "Refund", "Please refund this order.", ContactMessageTopic.Refund, orderId);

    private static OfficialEmail Email(Guid? nonce = null, bool isTest = false, Guid? outboxId = null, Guid? messageId = null)
        => new("admin-id", " Student-A@Academy.test ", "About your order", "# Hello\nYour **refund** is done.",
            MailLanguage.English, MailDirection.LeftToRight, OutboxPriority.Normal, isTest, nonce ?? Guid.NewGuid(), messageId, outboxId);

    [Fact]
    public async Task MessagesStoredBeforeTheChange_ReadAsAnOpenMessageAboutOther()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO \"ContactMessages\" (\"Id\", \"FullName\", \"Phone\", \"Email\", \"Subject\", \"Message\", \"IsRead\", \"IsDeleted\", \"CreatedAtUtc\") " +
                "VALUES ({0}, 'Old', '', 'old@example.com', 'S', 'Body', 1, 0, {1})", Guid.NewGuid(), TestClock.NowUtc);

        await using var check = database.NewContext();
        var message = await check.ContactMessages.SingleAsync();
        Assert.Equal(ContactMessageTopic.Other, message.Topic);
        Assert.Equal(ContactMessageStatus.New, message.Status);
        Assert.Null(message.SenderUserId);
        Assert.Null(message.OrderId);
        Assert.Null(message.ClosedAtUtc);
        Assert.True(message.IsRead);
    }

    [Fact]
    public async Task AVisitorsMessage_HasNoSenderNoOrder_AndStartsNew()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.ContactMessages.Add(new ContactMessage("Visitor", "", "v@example.com", "Hi", "A question from a visitor."));
            await db.SaveChangesAsync();
        }

        await using var check = database.NewContext();
        var message = await check.ContactMessages.SingleAsync();
        Assert.Equal((ContactMessageTopic.Other, ContactMessageStatus.New), (message.Topic, message.Status));
        Assert.Null(message.SenderUserId);
        Assert.Null(message.OrderId);
    }

    [Fact]
    public async Task ASecondOpenMessageAboutTheSameOrder_IsRefusedByTheDatabase()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid orderId;
        await using (var db = database.NewContext())
        {
            orderId = await PaidOrderAsync(db);
            db.ContactMessages.Add(AboutOrder(orderId));
            await db.SaveChangesAsync();
        }

        // Two posts at once: the second insert loses on UX_ContactMessages_OpenPerOrder.
        await using (var db = database.NewContext())
        {
            db.ContactMessages.Add(AboutOrder(orderId));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        // A Replied message is still open.
        await using (var db = database.NewContext())
        {
            (await db.ContactMessages.SingleAsync()).MarkReplied();
            await db.SaveChangesAsync();
        }
        await using (var db = database.NewContext())
        {
            db.ContactMessages.Add(AboutOrder(orderId));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        await using var check = database.NewContext();
        Assert.Equal(1, await check.ContactMessages.CountAsync());
    }

    [Fact]
    public async Task OnceTheMessageIsClosedOrDeleted_ANewMessageAboutTheOrderIsAccepted()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        Guid orderId;
        await using (var db = database.NewContext())
        {
            orderId = await PaidOrderAsync(db);
            db.ContactMessages.Add(AboutOrder(orderId));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
        {
            (await db.ContactMessages.SingleAsync()).Close(TestClock.NowUtc);
            db.ContactMessages.Add(AboutOrder(orderId));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
        {
            db.ContactMessages.Remove(await db.ContactMessages.SingleAsync(m => m.Status == ContactMessageStatus.New));
            db.ContactMessages.Add(AboutOrder(orderId));
            await db.SaveChangesAsync();
        }

        await using var check = database.NewContext();
        Assert.Equal(3, await check.ContactMessages.IgnoreQueryFilters().CountAsync(m => m.OrderId == orderId));
    }

    [Fact]
    public async Task MessagesWithoutAnOrder_AreNotLimitedByTheOrderIndex()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            for (var i = 0; i < 3; i++)
                db.ContactMessages.Add(ContactMessage.FromStudent(Student, "Sara", "s@academy.test", "Q", "A course question here.", ContactMessageTopic.CourseQuestion, null));
            await db.SaveChangesAsync();
        }

        await using var check = database.NewContext();
        Assert.Equal(3, await check.ContactMessages.CountAsync());
    }

    [Fact]
    public async Task AnOfficialEmailsBody_IsStoredEncrypted_AndReadBackAsWritten()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.OfficialEmails.Add(Email());
            await db.SaveChangesAsync();
        }

        await using var check = database.NewContext();
        var stored = await check.Database.SqlQueryRaw<string>("SELECT \"Body\" AS \"Value\" FROM \"OfficialEmails\"").SingleAsync();
        Assert.StartsWith(ProtectedPersonalData.Prefix, stored);
        Assert.DoesNotContain("refund", stored);

        var email = await check.OfficialEmails.SingleAsync();
        Assert.Equal("# Hello\nYour **refund** is done.", email.Body);
        Assert.Equal("student-a@academy.test", email.ToEmail);
        Assert.Equal(OfficialEmailStatus.Queued, email.Status);
    }

    [Fact]
    public async Task ATestSend_KeepsNoBody_AndIsNeverAReply()
    {
        var test = Email(isTest: true, messageId: Guid.NewGuid());

        Assert.Equal(string.Empty, test.Body);
        Assert.Null(test.ContactMessageId);
        Assert.True(test.IsTest);

        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.OfficialEmails.Add(test);
            await db.SaveChangesAsync();
        }
        await using var check = database.NewContext();
        Assert.Equal(string.Empty, (await check.OfficialEmails.SingleAsync()).Body);
    }

    [Fact]
    public async Task TheSameSendTokenNonce_IsStoredOnlyOnce()
    {
        var nonce = Guid.NewGuid();
        await using var database = await SqliteTestDatabase.CreateAsync();
        await using (var db = database.NewContext())
        {
            db.OfficialEmails.Add(Email(nonce));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
        {
            db.OfficialEmails.Add(Email(nonce));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }

        await using var check = database.NewContext();
        Assert.Equal(1, await check.OfficialEmails.CountAsync());
    }

    private static HttpContextAccessor SignedInAdmin() => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, "admin-id"),
                new Claim(ClaimTypes.Email, "admin@academy.test")
            ], "test"))
        }
    };

    [Fact]
    public async Task SavingAnOfficialEmail_WritesNoAutomaticAuditRow_SoTheBodyNeverReachesTheAuditLog()
    {
        await using var database = await SqliteTestDatabase.CreateAsync(http: SignedInAdmin());
        await using (var db = database.NewContext())
        {
            var email = Email();
            db.OfficialEmails.Add(email);
            // A tracked type in the same save shows the interceptor is writing audit rows here.
            db.ContactMessages.Add(new ContactMessage("Visitor", "", "v@example.com", "Hi", "A question from a visitor."));
            await db.SaveChangesAsync();

            db.OfficialEmails.Remove(email);
            await db.SaveChangesAsync();
        }

        await using var check = database.NewContext();
        var audit = await check.AdminAuditLogs.Select(a => new { a.TargetEntity, a.Details }).ToListAsync();
        Assert.Contains(audit, a => a.TargetEntity == nameof(ContactMessage));
        Assert.DoesNotContain(audit, a => a.TargetEntity == nameof(OfficialEmail));
        Assert.DoesNotContain(audit, a => a.Details.Contains("refund", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Housekeeping_CopiesTheOutboxOutcomeOntoTheRecord_BeforeTheOutboxRowIsPurged()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var delivered = new OutboxMessage("EmailRequestedDomainEvent", "{}", recipient: "a@example.com");
        var dead = new OutboxMessage("EmailRequestedDomainEvent", "{}", recipient: "b@example.com");
        var retrying = new OutboxMessage("EmailRequestedDomainEvent", "{}", recipient: "c@example.com");
        delivered.MarkProcessed(TestClock.NowUtc);
        for (var i = 0; i < 5; i++)
            dead.RecordFailure("refused", TestClock.NowUtc);
        retrying.RecordFailure("busy", TestClock.NowUtc);

        await using (var db = database.NewContext())
        {
            db.OutboxMessages.AddRange(delivered, dead, retrying);
            db.OfficialEmails.AddRange(Email(outboxId: delivered.Id), Email(outboxId: dead.Id), Email(outboxId: retrying.Id), Email(outboxId: Guid.NewGuid()));
            await db.SaveChangesAsync();
        }

        await using (var db = database.NewContext())
        {
            Assert.Equal(2, await DatabaseHousekeepingBackgroundService.SettleOfficialEmailStatusAsync(db, default));
            Assert.Equal(0, await DatabaseHousekeepingBackgroundService.SettleOfficialEmailStatusAsync(db, default));
        }

        await using var check = database.NewContext();
        var states = await check.OfficialEmails.ToDictionaryAsync(m => m.OutboxMessageId!.Value, m => m.Status);
        Assert.Equal(OfficialEmailStatus.Sent, states[delivered.Id]);
        Assert.Equal(OfficialEmailStatus.Failed, states[dead.Id]);
        Assert.Equal(OfficialEmailStatus.Queued, states[retrying.Id]);
        Assert.Equal(3, states.Values.Count(s => s != OfficialEmailStatus.Failed));
    }

    /// <summary>A record settled Failed returns to Sent once its replayed dead letter is delivered, before the outbox row goes.</summary>
    [Fact]
    public async Task Housekeeping_AFailedRecordWhoseOutboxRowIsReplayedAndSent_BecomesSent()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var dead = new OutboxMessage("EmailRequestedDomainEvent", "{}", recipient: "b@example.com");
        for (var i = 0; i < 5; i++)
            dead.RecordFailure("refused", TestClock.NowUtc);
        await using (var db = database.NewContext())
        {
            db.OutboxMessages.Add(dead);
            db.OfficialEmails.Add(Email(outboxId: dead.Id));
            await db.SaveChangesAsync();
            Assert.Equal(1, await DatabaseHousekeepingBackgroundService.SettleOfficialEmailStatusAsync(db, default));
        }

        // "Retry stuck mail", then the outbox delivers it.
        await using (var db = database.NewContext())
        {
            var admin = TestUser.Admin("admin-id");
            Assert.Equal(1, await new ReplayOutboxDeadLettersCommandHandler(db, new ActivityLogger(db, admin, new HttpContextAccessor()))
                .Handle(new ReplayOutboxDeadLettersCommand(), default));
            Assert.Equal(0, await DatabaseHousekeepingBackgroundService.SettleOfficialEmailStatusAsync(db, default));
            Assert.Equal(OfficialEmailStatus.Failed, (await db.OfficialEmails.AsNoTracking().SingleAsync()).Status);

            (await db.OutboxMessages.SingleAsync()).MarkProcessed(TestClock.NowUtc);
            await db.SaveChangesAsync();
            Assert.Equal(1, await DatabaseHousekeepingBackgroundService.SettleOfficialEmailStatusAsync(db, default));
            Assert.Equal(0, await DatabaseHousekeepingBackgroundService.SettleOfficialEmailStatusAsync(db, default));
        }

        await using var check = database.NewContext();
        Assert.Equal(OfficialEmailStatus.Sent, (await check.OfficialEmails.SingleAsync()).Status);
    }

    [Fact]
    public async Task Housekeeping_DeletesOfficialEmailRecordsAfterAYear_ErasedOnesToo()
    {
        await using var database = await SqliteTestDatabase.CreateAsync();
        var old = Email();
        var erased = Email();
        var recent = Email();
        await using (var db = database.NewContext())
        {
            db.OfficialEmails.AddRange(old, erased, recent);
            await db.SaveChangesAsync();
            erased.ErasePersonalData("tombstone");
            erased.MarkDeleted();
            await db.SaveChangesAsync();
            var yearAgo = TestClock.NowUtc.AddDays(-OfficialEmail.RetentionDays).AddMinutes(-1);
            await db.OfficialEmails.IgnoreQueryFilters().Where(m => m.Id != recent.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.CreatedAtUtc, yearAgo));
        }

        await using (var db = database.NewContext())
            Assert.Equal(2, await DatabaseHousekeepingBackgroundService.PurgeOldOfficialEmailsAsync(
                db, TestClock.NowUtc.AddDays(-OfficialEmail.RetentionDays), default));

        await using var check = database.NewContext();
        Assert.Equal(recent.Id, (await check.OfficialEmails.IgnoreQueryFilters().SingleAsync()).Id);
    }

    [Fact]
    public void ErasingAnOfficialEmail_RemovesTheAddressTheSubjectAndTheBody()
    {
        var email = Email();
        email.ErasePersonalData("tombstone");

        Assert.Equal(Madarik.Domain.Common.ErasedPerson.Email, email.ToEmail);
        Assert.Equal(string.Empty, email.Subject);
        Assert.Equal(string.Empty, email.Body);
    }

    [Fact]
    public void AMessageGoesNewThenRepliedThenClosed_AndAClosedMessageTakesNoReply()
    {
        var message = AboutOrder(Guid.NewGuid());
        Assert.Equal(ContactMessageStatus.New, message.Status);

        message.MarkReplied();
        message.MarkReplied();
        Assert.Equal(ContactMessageStatus.Replied, message.Status);

        message.Close(TestClock.NowUtc);
        message.Close(TestClock.NowUtc.AddHours(1));
        Assert.Equal(ContactMessageStatus.Closed, message.Status);
        Assert.Equal(TestClock.NowUtc, message.ClosedAtUtc);

        Assert.Throws<BusinessRuleException>(message.MarkReplied);
        Assert.Equal(ContactMessageStatus.Closed, message.Status);
    }

    [Fact]
    public void ErasingAStudentsMessage_ReplacesTheSenderWithTheTombstone()
    {
        var message = AboutOrder(Guid.NewGuid());
        message.ErasePersonalData("tombstone");

        Assert.Equal("tombstone", message.SenderUserId);
        Assert.Equal(string.Empty, message.Message);
        Assert.True(message.IsDeleted);
    }
}
