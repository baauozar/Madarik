// Shared set-up for the student message tests: SQLite (so the open-per-order index,
// transactions and the audit rows are real), the real throttle and keyed repeat hash, two students with paid orders.
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Messages;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Caching;
using Madarik.Infrastructure.Identity;
using Madarik.Infrastructure.Persistence;
using Madarik.Infrastructure.Services;
using Madarik.IntegrationTests.Infrastructure;
using Madarik.IntegrationTests.TestDoubles;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Madarik.IntegrationTests.Handlers;

internal sealed class StudentMessageWorld : IAsyncDisposable
{
    internal const string StudentA = "student-a";
    internal const string StudentB = "student-b";
    internal const string AdminId = "admin-id";

    private StudentMessageWorld(SqliteTestDatabase database, FakeTimeProvider clock, Guid courseId)
    {
        Database = database;
        Clock = clock;
        CourseId = courseId;
        Throttle = new DistributedRequestThrottle(
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions())), clock, NullLogger<DistributedRequestThrottle>.Instance);
    }

    public SqliteTestDatabase Database { get; }
    public FakeTimeProvider Clock { get; }
    public Guid CourseId { get; }
    public IRequestThrottle Throttle { get; set; }

    public static TestUser Student(string id) => new(id, AppRoles.Student) { Email = $"{id}@madrasa.org", DisplayName = "Sara" };
    public static TestUser Admin(string id = AdminId) => TestUser.Admin(id);

    public static async Task<StudentMessageWorld> CreateAsync()
    {
        var clock = TestClock.New();
        var database = await SqliteTestDatabase.CreateAsync(clock);
        await using var db = database.NewContext();
        // Orders, enrollments and instructor profiles reference AspNetUsers, a real foreign key on SQLite.
        foreach (var id in new[] { StudentA, StudentB, "instructor-id" })
            db.Users.Add(new ApplicationUser { Id = id, UserName = $"{id}@madrasa.org", Email = $"{id}@madrasa.org" });
        var category = new Category("Engineering", "الهندسة", "engineering");
        var instructor = new InstructorProfile("I", "م", "T", "ل", "B", "ن", "B", "ن", "/i.jpg", "instructor-id");
        var course = new Course("Course", "دورة", "course", "Valid description here.", "وصف صالح هنا.",
            100m, "/t.jpg", "https://player.vimeo.com/video/67957799", category.Id, instructor.Id, false, 0, 60, CourseStatus.Published);
        db.AddRange(category, instructor, course);
        await db.SaveChangesAsync();
        return new StudentMessageWorld(database, clock, course.Id);
    }

    /// <summary>A paid order with its enrollment at the given progress.</summary>
    public async Task<Guid> PaidOrderAsync(string student, int daysAgo = 2, int progress = 0)
    {
        await using var db = Database.NewContext();
        var order = new Order(student, CourseId, 100m, $"{student}@madrasa.org");
        order.MarkAsPaid($"DEMO-{Guid.NewGuid():N}", Clock.GetUtcNow().UtcDateTime.AddDays(-daysAgo));
        db.Add(order);
        // One enrollment per student and course (a unique index), however many orders the test makes.
        if (!await db.Enrollments.IgnoreQueryFilters().AnyAsync(e => e.StudentUserId == student && e.CourseId == CourseId))
        {
            var enrollment = new Enrollment(student, student, CourseId);
            enrollment.UpdateProgress(progress, Clock.GetUtcNow().UtcDateTime);
            db.Add(enrollment);
        }
        await db.SaveChangesAsync();
        return order.Id;
    }

    public async Task<Guid> RefundedOrderAsync(string student)
    {
        var id = await PaidOrderAsync(student);
        await using var db = Database.NewContext();
        (await db.Orders.SingleAsync(o => o.Id == id)).MarkFailedOrCancelled(Clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync();
        return id;
    }

    public static CreateStudentMessageCommand Message(Guid? orderId = null, string text = "Please refund my order, it was a mistake.",
        string subject = "Refund request", ContactMessageTopic topic = ContactMessageTopic.Refund)
        => new(topic, orderId, subject, text, IsArabic: false);

    public CreateStudentMessageCommandHandler CreateHandler(AppDbContext db, string student)
        => new(db, Student(student), Throttle, TestRepeatKeys.Instance, Clock);

    public async Task<CreateStudentMessageResult> SendAsync(string student, CreateStudentMessageCommand command)
    {
        await using var db = Database.NewContext();
        return await CreateHandler(db, student).Handle(command, default);
    }

    public async Task<ContactMessage> MessageAsync(Guid id)
    {
        await using var db = Database.NewContext();
        return await db.ContactMessages.AsNoTracking().SingleAsync(m => m.Id == id);
    }

    public RefundOrderCommandHandler RefundHandler(AppDbContext db, ICurrentUser user)
        => new(db, user, new ActivityLogger(db, user, new HttpContextAccessor()), new NoChat(),
            Options.Create(new AppOptions { PublicBaseUrl = "https://madarik.org" }), Clock, BlankUserDirectory.Instance,
            NullLogger<RefundOrderCommandHandler>.Instance, new RecordingCertificatePdfs());

    public async Task<bool> RefundFromMessageAsync(Guid messageId, byte[]? rowVersion, ICurrentUser? user = null)
    {
        await using var db = Database.NewContext();
        return await RefundHandler(db, user ?? Admin()).Handle(new RefundOrderCommand(null, "Asked by the student", false, messageId, rowVersion), default);
    }

    public ValueTask DisposeAsync() => Database.DisposeAsync();

    private sealed class NoChat : ICourseChatMembership
    {
        public Task RemoveUserFromCourseAsync(string userId, Guid courseId, CancellationToken ct = default) => Task.CompletedTask;
    }
}

/// <summary>
/// SQL Server gives a row a new version on every UPDATE; SQLite's test column keeps its first random value. This trigger
/// does what SQL Server does, so a test can show that a write refuses a form loaded before it.
/// </summary>
internal static class SqliteRowVersions
{
    public static async Task EmulateAsync(SqliteTestDatabase database, string table)
    {
        await using var db = database.NewContext();
        // A fixed table name from the test itself, never input.
        var sql = "CREATE TRIGGER \"" + table + "_NewRowVersion\" AFTER UPDATE ON \"" + table + "\" FOR EACH ROW " +
                  "WHEN NEW.\"RowVersion\" = OLD.\"RowVersion\" " +
                  "BEGIN UPDATE \"" + table + "\" SET \"RowVersion\" = randomblob(8) WHERE \"Id\" = NEW.\"Id\"; END;";
        await db.Database.ExecuteSqlRawAsync(sql);
    }
}
