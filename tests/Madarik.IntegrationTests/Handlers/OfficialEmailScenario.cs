// Shared set-up for the official email composer tests: the preview and send handlers built the way
// the site builds them, on SQLite (so the unique SendNonce index, row versions and one-save atomicity are real), with the
// real token signer, the real throttle and the real activity logger.
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Mail;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.Email;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Security;
using Madarik.Infrastructure.Services;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Madarik.IntegrationTests.Handlers;

internal sealed class OfficialEmailScenario : IAsyncDisposable
{
    internal const string AdminId = "admin-id";
    internal const string AdminEmail = "admin@madrasa.org";
    internal const string StudentId = "student-a";
    /// <summary>The student's current account address; the message itself carries an older one.</summary>
    internal const string StudentEmail = "sara@madrasa.org";
    internal const string StudentOldEmail = "old-sara@madrasa.org";
    internal const string BodyMarker = "PRIVATE-BODY-7Q";
    internal const string Body = "# Hello\n- Your refund is ready " + BodyMarker + "\n[Policy](https://madarik.org/terms)";

    private readonly EphemeralDataProtectionProvider _keys = new();

    private OfficialEmailScenario(SqliteTestDatabase database, FakeTimeProvider clock)
    {
        Database = database;
        Clock = clock;
        Throttle = new DistributedRequestThrottle(
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), clock, NullLogger<DistributedRequestThrottle>.Instance);
    }

    public SqliteTestDatabase Database { get; }
    public FakeTimeProvider Clock { get; }
    public IRequestThrottle Throttle { get; set; }
    public Accounts Users { get; } = new();
    public RecordingLogger<SendOfficialEmailCommandHandler> Log { get; } = new();
    public CountingNotifications Live { get; } = new();
    public OfficialMailOptions MailOptions { get; } = new() { AllowReservedRecipientDomains = false };
    public static TestUser Admin { get; } = TestUser.Admin(AdminId);

    public MailSendTokenSigner Signer => new(_keys, Clock);

    public static async Task<OfficialEmailScenario> CreateAsync()
    {
        var clock = TestClock.New();
        return new OfficialEmailScenario(await SqliteTestDatabase.CreateAsync(clock), clock);
    }

    public async Task<Guid> StudentMessageAsync()
    {
        await using var db = Database.NewContext();
        var message = ContactMessage.FromStudent(StudentId, "Sara", StudentOldEmail, "Refund for my order", "Please refund this order.",
            ContactMessageTopic.Refund, null);
        db.ContactMessages.Add(message);
        await db.SaveChangesAsync();
        return message.Id;
    }

    public async Task<Guid> VisitorMessageAsync(string subject = "سؤال", string text = "مرحبا، عندي سؤال عن الدورات.")
    {
        await using var db = Database.NewContext();
        var message = new ContactMessage("Visitor", "", "visitor@madrasa.org", subject, text);
        db.ContactMessages.Add(message);
        await db.SaveChangesAsync();
        return message.Id;
    }

    public async Task<ContactMessage> MessageAsync(Guid id)
    {
        await using var db = Database.NewContext();
        return await db.ContactMessages.SingleAsync(m => m.Id == id);
    }

    public static PreviewOfficialEmailQuery Standalone(string to = "partner@madrasa.org", string subject = "About your course", string body = Body,
        OutboxPriority priority = OutboxPriority.Normal)
        => new(to, subject, body, MailLanguage.English, MailDirection.LeftToRight, priority, null);

    public static PreviewOfficialEmailQuery Reply(Guid messageId, string body = "Thank you, your refund is ready. " + BodyMarker)
        => new("attacker@evil.org", "Posted subject is ignored", body, MailLanguage.Arabic, MailDirection.RightToLeft, OutboxPriority.Normal, messageId);

    /// <summary>The send command for a preview: the same draft fields, the token, and the message's version.</summary>
    public static SendOfficialEmailCommand SendOf(PreviewOfficialEmailQuery draft, OfficialEmailPreview preview, bool isTest = false,
        byte[]? rowVersion = null, bool confirmed = true, string? token = null)
        => new(draft.To, draft.Subject, draft.Body, draft.Language, draft.Direction, draft.Priority, draft.ContactMessageId, isTest,
            token ?? (isTest ? preview.TestSendToken : preview.SendToken), rowVersion, confirmed);

    public PreviewOfficialEmailQueryHandler PreviewHandler(AppDbContext db, ICurrentUser? user = null)
        => new(db, user ?? Admin, Users, new MimeMailboxAddressCheck(), Signer,
            Options.Create(new AppOptions { PublicBaseUrl = "https://madarik.org" }), Options.Create(MailOptions));

    public SendOfficialEmailCommandHandler SendHandler(AppDbContext db, ICurrentUser? user = null)
    {
        var caller = user ?? Admin;
        return new(db, caller, Users, new MimeMailboxAddressCheck(), Signer, Throttle,
            new ActivityLogger(db, caller, new HttpContextAccessor()), Live,
            Options.Create(new AppOptions { PublicBaseUrl = "https://madarik.org" }), Options.Create(MailOptions), Clock, Log);
    }

    public async Task<OfficialEmailPreview> PreviewAsync(PreviewOfficialEmailQuery draft, ICurrentUser? user = null)
    {
        await using var db = Database.NewContext();
        return await PreviewHandler(db, user).Handle(draft, default);
    }

    public async Task<SendOfficialEmailResult> SendAsync(SendOfficialEmailCommand command, ICurrentUser? user = null)
    {
        await using var db = Database.NewContext();
        return await SendHandler(db, user).Handle(command, default);
    }

    /// <summary>Records of earlier sends, stamped "now" by the interceptor (the limits count them).</summary>
    public async Task SeedSendsAsync(int count, string adminId = AdminId, bool isTest = false)
    {
        await using var db = Database.NewContext();
        for (var i = 0; i < count; i++)
            db.OfficialEmails.Add(new OfficialEmail(adminId, $"r{i}@madrasa.org", "Earlier email", "Earlier body", MailLanguage.Arabic,
                MailDirection.RightToLeft, OutboxPriority.Normal, isTest, Guid.NewGuid(), null, null));
        await db.SaveChangesAsync();
    }

    public ValueTask DisposeAsync() => Database.DisposeAsync();

    /// <summary>Three accounts: two admins and a student who prefers English mail.</summary>
    internal sealed class Accounts : IUserDirectory
    {
        public Dictionary<string, string> Emails { get; } = new(StringComparer.Ordinal)
        {
            [AdminId] = AdminEmail,
            ["admin-b"] = "admin-b@madrasa.org",
            [StudentId] = StudentEmail
        };

        public Task<string?> GetEmailAsync(string userId, CancellationToken ct = default) => Task.FromResult(Emails.GetValueOrDefault(userId));
        public Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default)
            => Task.FromResult<(string?, string?)>(("Site Admin", "مدير الموقع"));
        public Task<bool?> PrefersArabicAsync(string email, CancellationToken ct = default)
            => Task.FromResult<bool?>(email == StudentEmail ? false : null);
        public Task<bool> IsAccountEmailAsync(string email, CancellationToken ct = default) => Task.FromResult(Emails.ContainsValue(email));
    }
}
